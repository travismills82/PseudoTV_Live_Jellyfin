using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Plugin.PseudoTV.Configuration;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Storage;
using MediaBrowser.Controller.Library;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Services;

public sealed class LineupCoordinator(LineupStore store, LibraryIndex library, TimeProvider clock,
    ILibraryManager jellyfinLibrary, IUserManager users)
    : IPseudoTvLineup, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<LineupState> _initial = new(store.Read);
    private LineupState? _published;
    private LibrarySnapshot? _scheduledLibrary;

    public LineupState State => Volatile.Read(ref _published) ?? _initial.Value;

    public NativeTvOptions Options => State.Configuration.Broadcast;

    public IReadOnlyDictionary<Guid, ChannelDefinition> GetChannels() => State.Configuration.ActiveChannels();

    public ChannelSchedule? GetSchedule(Guid channelId)
    {
        var state = State;
        return state.Configuration.ActiveChannels().ContainsKey(channelId)
            ? state.Schedules.GetValueOrDefault(channelId)
            : null;
    }

    public async Task<LibrarySnapshot> GetLibrary(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return library.Refresh(false, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LineupState> Refresh(
        long? expectedRevision,
        Func<LineupConfiguration, LibrarySnapshot, LineupConfiguration>? update,
        bool forceLibrary,
        bool regenerate,
        CancellationToken cancellationToken,
        Guid? kodiMigrationOwner = null,
        bool rollbackKodiMigration = false)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var previous = State;
            if (expectedRevision.HasValue && expectedRevision.Value != previous.Configuration.Revision)
            {
                throw new LineupConflictException();
            }

            var snapshot = library.Refresh(forceLibrary, cancellationToken);
            var now = clock.GetUtcNow();
            var configuration = previous.Configuration;
            if (rollbackKodiMigration)
            {
                if (previous.KodiRollback is not { } rollback || rollback.AppliedBy != kodiMigrationOwner)
                {
                    throw new LineupConflictException("The last Kodi import cannot be rolled back at this revision by this administrator.");
                }

                configuration = rollback.Configuration;
            }
            else if (update is not null)
            {
                configuration = update(previous.Configuration, snapshot);
            }
            else if (configuration.RefreshAutomaticChannels && !snapshot.Truncated)
            {
                configuration = GenerateAutomatic(configuration, snapshot, now, cancellationToken, configuration.AutomaticAdditionsPerRefresh);
            }

            var fingerprint = previous.ScheduledLibraryFingerprint;
            if (!snapshot.Truncated && (!ReferenceEquals(_scheduledLibrary, snapshot) || fingerprint is null))
            {
                fingerprint = await Fingerprint(snapshot.Items, cancellationToken).ConfigureAwait(false);
            }

            var libraryChanged = !string.Equals(previous.ScheduledLibraryFingerprint, fingerprint, StringComparison.Ordinal);
            if (ReferenceEquals(configuration, previous.Configuration) && !forceLibrary && !regenerate && !libraryChanged
                && previous.LastScheduleRefresh is DateTimeOffset last && now >= last && now - last < TimeSpan.FromMinutes(1))
            {
                return previous;
            }

            IReadOnlyList<MediaItem>? changedItems = null;
            if (!regenerate && libraryChanged && configuration.RefreshFutureProgrammingOnLibraryChange)
            {
                if (_scheduledLibrary is null)
                {
                    // Changes while the server was stopped are known by fingerprint only.
                    regenerate = true;
                }
                else
                {
                    changedItems = Changes(_scheduledLibrary.Items, snapshot.Items);
                }
            }

            var kodiRollback = previous.KodiRollback;
            if (!ReferenceEquals(configuration, previous.Configuration))
            {
                configuration = configuration with { Revision = checked(previous.Configuration.Revision + 1) };
                configuration.Validate();
                kodiRollback = !rollbackKodiMigration && kodiMigrationOwner is Guid author
                    ? new KodiMigrationRollback(configuration.Revision, author, previous.Configuration) : null;
            }

            var schedules = Scheduler.ExtendAll(configuration.ActiveChannels().Values, configuration.Defaults,
                EligibleAffiliations(configuration, snapshot, cancellationToken), previous.Schedules, configuration.Schedule, now,
                regenerate, cancellationToken, changedItems);

            var next = previous with
            {
                Configuration = configuration,
                Schedules = schedules,
                LastScheduleRefresh = now,
                ScheduledLibraryFingerprint = fingerprint,
                KodiRollback = kodiRollback
            };
            await store.Save(next, cancellationToken).ConfigureAwait(false);
            if (!snapshot.Truncated)
            {
                _scheduledLibrary = snapshot;
            }

            Volatile.Write(ref _published, next);
            return next;
        }
        finally
        {
            _gate.Release();
        }
    }

    public LineupConfiguration GenerateAutomatic(LineupConfiguration configuration, LibrarySnapshot snapshot,
        DateTimeOffset now, CancellationToken cancellationToken, int? maximumAdditions = null)
    {
        var options = GetAutomaticOptions(configuration, snapshot, maximumAdditions);
        if (options.MaximumChannels <= configuration.Channels.Count(channel => channel.AutoKey is not null))
        {
            return configuration;
        }

        var items = EligibleAffiliations(configuration, snapshot, cancellationToken);
        options = WithDirectoryNames(configuration.Broadcast, options, items, now, cancellationToken);
        var channels = AutoTune.Generate(items, options, configuration.Channels, now, configuration.Defaults);
        return channels.Length == configuration.Channels.Length ? configuration : configuration with { Channels = channels };
    }

    public AutoTuneProposal PreviewAutomatic(LineupConfiguration configuration, LibrarySnapshot snapshot, DateTimeOffset now,
        CancellationToken cancellationToken, IReadOnlyList<MediaItem>? eligibleItems = null)
    {
        var options = GetAutomaticOptions(configuration, snapshot);
        if (options.MaximumChannels < 1)
        {
            return new AutoTuneProposal(configuration.Channels, [new("Lineup", "Skip", Reason:
                configuration.Broadcast.Enabled && options.IncludedLibraries.Length == 0
                    ? "None of the selected Autotune libraries are shared for Live TV."
                    : "The channel limit has been reached.")], false);
        }

        var items = eligibleItems ?? EligibleAffiliations(configuration, snapshot, cancellationToken);
        options = WithDirectoryNames(configuration.Broadcast, options, items, now, cancellationToken);
        return AutoTune.Preview(items, options, configuration.Channels, now, configuration.Defaults);
    }

    private AutoTuneOptions WithDirectoryNames(NativeTvOptions broadcast, AutoTuneOptions options,
        IReadOnlyList<MediaItem> items, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!options.IncludedCategories.Contains(AutoTuneCategory.Directories))
        {
            return options;
        }

        var selected = new MediaFilter
        {
            RequiredLibraryIds = options.IncludedLibraries,
            ExcludeLibraryIds = options.ExcludedLibraries,
            ExcludeGenres = options.ExcludedGenres,
            Kinds = options.IncludedKinds
        }.Select(items, now);
        if (broadcast.Enabled)
        {
            var audience = SharedTvAccess.GetAudience(users);
            if (!SharedTvAccess.AudienceCoversLibraries(broadcast, audience))
            {
                var shared = broadcast.SharedLibraryIds.ToHashSet();
                selected = selected.Where(item => SharedTvAccess.FindShared(jellyfinLibrary, item.Id, shared, audience) is not null);
            }
        }

        return options with
        {
            DirectoryNames = library.DirectoryNames(selected.SelectMany(item =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return item.AncestorIds;
            }), cancellationToken)
        };
    }

    internal IReadOnlyList<MediaItem> EligibleAffiliations(LineupConfiguration configuration, LibrarySnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var options = configuration.Broadcast;
        if (!options.Enabled)
        {
            return snapshot.Items;
        }

        var audience = SharedTvAccess.GetAudience(users);
        if (SharedTvAccess.AudienceCoversLibraries(options, audience))
        {
            return snapshot.Items;
        }

        var shared = options.SharedLibraryIds.ToHashSet();
        var items = new MediaItem[snapshot.Items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = snapshot.Items[i];
            items[i] = item.Affiliations.Length == 0 || !shared.Contains(item.LibraryId)
                || SharedTvAccess.FindShared(jellyfinLibrary, item.Id, shared, audience) is not null
                ? item
                : item with { Affiliations = [] };
        }

        return items;
    }

    private static AutoTuneOptions GetAutomaticOptions(LineupConfiguration configuration, LibrarySnapshot snapshot,
        int? maximumAdditions = null)
    {
        if (snapshot.Truncated)
        {
            throw new ArgumentException("The media index reached its item limit. Narrow the source libraries before autotuning.");
        }

        var automatic = configuration.Channels.Count(channel => channel.AutoKey is not null);
        var maximum = Math.Min(configuration.AutoTune.MaximumChannels,
            ConfigurationValidation.MaximumTotalChannels - (configuration.Channels.Length - automatic));
        if (maximumAdditions is int limit)
        {
            maximum = Math.Min(maximum, automatic + limit);
        }

        var included = configuration.AutoTune.IncludedLibraries;
        if (configuration.Broadcast.Enabled)
        {
            var shared = configuration.Broadcast.SharedLibraryIds;
            included = included.Length == 0 ? shared : included.Intersect(shared).ToArray();
            if (included.Length == 0)
            {
                maximum = 0;
            }
        }

        return configuration.AutoTune with
        {
            SourceNames = snapshot.Sources.ToDictionary(source => source.Id, source => source.Name),
            IncludedLibraries = included,
            MaximumChannels = maximum
        };
    }

    private static async Task<string> Fingerprint(MediaItem[] items, CancellationToken cancellationToken)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write, leaveOpen: true);
        await JsonSerializer.SerializeAsync(stream, items, cancellationToken: cancellationToken).ConfigureAwait(false);
        stream.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash!);
    }

    private static IReadOnlyList<MediaItem> Changes(MediaItem[] before, MediaItem[] after)
    {
        var previous = before.ToDictionary(item => item.Id);
        var changes = new List<MediaItem>();
        foreach (var item in after)
        {
            if (!previous.Remove(item.Id, out var prior))
            {
                changes.Add(item);
            }
            else if (!ReferenceEquals(prior, item))
            {
                changes.Add(prior);
                changes.Add(item);
            }
        }

        changes.AddRange(previous.Values);
        return changes;
    }

    public void Dispose() => _gate.Dispose();
}

public sealed class LineupConflictException : InvalidOperationException
{
    public LineupConflictException(string message = "The lineup changed. Reload it before saving.")
        : base(message)
    {
    }
}

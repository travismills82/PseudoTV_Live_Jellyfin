using Jellyfin.Plugin.PseudoTV.Configuration;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Storage;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Services;

public sealed class LineupCoordinator(LineupStore store, LibraryIndex library, TimeProvider clock)
    : IPseudoTvLineup, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<LineupState> _initial = new(store.Read);
    private LineupState? _published;

    public LineupState State => Volatile.Read(ref _published) ?? _initial.Value;

    public NativeTvOptions Options => State.Configuration.Broadcast;

    public IReadOnlyList<ChannelDefinition> GetChannels() => State.Configuration.Channels;

    public ChannelSchedule? GetSchedule(Guid channelId) => State.Schedules.GetValueOrDefault(channelId);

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
        CancellationToken cancellationToken)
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
            var configuration = update?.Invoke(previous.Configuration, snapshot) ?? previous.Configuration;
            if (update is null && configuration.RefreshAutomaticChannels)
            {
                var generated = GenerateAutomatic(configuration, snapshot, now);
                if (generated.Channels.Length != configuration.Channels.Length)
                {
                    configuration = generated;
                }
            }

            if (!ReferenceEquals(configuration, previous.Configuration))
            {
                configuration = configuration with { Revision = checked(previous.Configuration.Revision + 1) };
                configuration.Validate();
            }

            var schedules = Scheduler.ExtendAll(configuration.Channels.Where(channel => channel.Enabled), configuration.Defaults,
                snapshot.Items, previous.Schedules, configuration.Schedule, now, regenerate, cancellationToken);

            var next = previous with
            {
                Configuration = configuration,
                Schedules = schedules,
                LastScheduleRefresh = now
            };
            await store.Save(next, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _published, next);
            return next;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static LineupConfiguration GenerateAutomatic(LineupConfiguration configuration, LibrarySnapshot snapshot, DateTimeOffset now)
    {
        var options = GetAutomaticOptions(configuration, snapshot);
        return options.MaximumChannels < 1 ? configuration :
            configuration with { Channels = AutoTune.Generate(snapshot.Items, options, configuration.Channels, now) };
    }

    public static AutoTuneProposal PreviewAutomatic(LineupConfiguration configuration, LibrarySnapshot snapshot, DateTimeOffset now)
    {
        var options = GetAutomaticOptions(configuration, snapshot);
        return options.MaximumChannels < 1
            ? new AutoTuneProposal(configuration.Channels, [new("Lineup", "Skip", Reason: "The channel limit has been reached.")], false)
            : AutoTune.Preview(snapshot.Items, options, configuration.Channels, now);
    }

    private static AutoTuneOptions GetAutomaticOptions(LineupConfiguration configuration, LibrarySnapshot snapshot)
    {
        if (snapshot.Truncated)
        {
            throw new ArgumentException("The media index reached its item limit. Narrow the source libraries before autotuning.");
        }

        return configuration.AutoTune with
        {
            SourceNames = snapshot.Sources.ToDictionary(source => source.Id, source => source.Name),
            MaximumChannels = Math.Min(configuration.AutoTune.MaximumChannels,
                ConfigurationValidation.MaximumChannels - configuration.Channels.Count(channel => channel.AutoKey is null))
        };
    }

    public void Dispose() => _gate.Dispose();
}

public sealed class LineupConflictException : InvalidOperationException
{
    public LineupConflictException()
        : base("The lineup changed. Reload it before saving.")
    {
    }
}

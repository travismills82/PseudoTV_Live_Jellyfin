using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.PseudoTV.Configuration;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Storage;

public sealed record KodiMigrationRollback(long AppliedRevision, Guid AppliedBy, LineupConfiguration Configuration);

public sealed record LineupState
{
    public int SchemaVersion { get; init; } = 1;
    public LineupConfiguration Configuration { get; init; } = new();
    public Dictionary<Guid, ChannelSchedule> Schedules { get; init; } = [];
    public DateTimeOffset? LastScheduleRefresh { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ScheduledLibraryFingerprint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KodiMigrationRollback? KodiRollback { get; init; }
}

public sealed class LineupStore(IApplicationPaths paths, ILogger<LineupStore> logger)
{
    private const long MaximumDocumentSize = 256L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 32,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string _directory = Path.Combine(paths.DataPath, "pseudotv");
    private bool _primaryValid;

    private string Primary => Path.Combine(_directory, "lineup.json");

    private string Backup => Path.Combine(_directory, "lineup.backup.json");

    public long StorageBytes => Size(Primary) + Size(Backup);

    public LineupState Read()
    {
        var primary = ReadFile(Primary);
        _primaryValid = primary is not null;
        if (primary is not null)
        {
            return primary;
        }

        var backup = ReadFile(Backup);
        if (backup is not null)
        {
            logger.LogWarning("Recovered PseudoTV state from the previous complete revision");
            return backup;
        }

        if (File.Exists(Primary) || File.Exists(Backup))
        {
            throw new InvalidDataException("Neither PseudoTV state revision could be read.");
        }

        return new LineupState();
    }

    public async Task Save(LineupState state, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        var pending = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".pending");
        var backupPending = pending + ".backup";
        try
        {
            await using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                             FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(output, state, JsonOptions, cancellationToken).ConfigureAwait(false);
                if (output.Length > MaximumDocumentSize)
                {
                    throw new InvalidDataException("PseudoTV state exceeds its storage limit.");
                }

                output.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_primaryValid)
            {
                await using (var input = new FileStream(Primary, FileMode.Open, FileAccess.Read, FileShare.Read,
                                 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await using (var output = new FileStream(backupPending, FileMode.CreateNew, FileAccess.Write,
                                 FileShare.None, 65536, FileOptions.Asynchronous))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    output.Flush(flushToDisk: true);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(backupPending, Backup, overwrite: true);
            }

            File.Move(pending, Primary, overwrite: true);
            _primaryValid = true;
        }
        finally
        {
            File.Delete(pending);
            File.Delete(backupPending);
        }
    }

    private static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private LineupState? ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var input = File.OpenRead(path);
            if (input.Length == 0 || input.Length > MaximumDocumentSize)
            {
                throw new InvalidDataException("Invalid state size.");
            }

            var state = JsonSerializer.Deserialize<LineupState>(input, JsonOptions);
            if (state is null || state.SchemaVersion != 1 || state.Configuration is null || state.Schedules is null)
            {
                throw new InvalidDataException("Unsupported PseudoTV state schema.");
            }

            state.Configuration.Validate();
            if (state.KodiRollback is { } rollback)
            {
                if (rollback.Configuration is null || rollback.AppliedBy == Guid.Empty ||
                    rollback.AppliedRevision != state.Configuration.Revision ||
                    rollback.Configuration.Revision != rollback.AppliedRevision - 1)
                {
                    throw new InvalidDataException("Invalid Kodi migration rollback state.");
                }

                rollback.Configuration.Validate();
            }

            if (state.Schedules.Count > ConfigurationValidation.MaximumTotalChannels ||
                state.Schedules.Any(pair => !IsValidSchedule(pair.Key, pair.Value)) ||
                state.Schedules.Values.Sum(schedule => schedule.Programmes.Length) > ConfigurationValidation.MaximumLineupEntries)
            {
                throw new InvalidDataException("Invalid stored PseudoTV schedule.");
            }

            return state;
        }
        catch (Exception exception) when (exception is IOException or JsonException or ArgumentException or InvalidDataException)
        {
            logger.LogError("Cannot read a PseudoTV state revision ({ErrorType})", exception.GetType().Name);
            return null;
        }
    }

    private static bool IsValidSchedule(Guid id, ChannelSchedule? schedule)
    {
        if (schedule is null || schedule.ChannelId != id || schedule.Programmes is null ||
            schedule.PriorSequences is null || schedule.PriorMediaAirs is null || schedule.PriorFillerAirs is null
            || schedule.Programmes.Length > 100_000)
        {
            return false;
        }

        var end = DateTimeOffset.MinValue;
        foreach (var programme in schedule.Programmes)
        {
            if (programme is null || programme.Start < end || programme.End <= programme.Start
                || programme.Start.Offset != TimeSpan.Zero || programme.End.Offset != TimeSpan.Zero
                || programme.MediaOffset < TimeSpan.Zero)
            {
                return false;
            }

            end = programme.End;
        }

        return true;
    }
}

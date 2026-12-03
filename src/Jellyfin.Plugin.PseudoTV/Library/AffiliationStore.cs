using System.Text.Json;
using System.Text.Json.Serialization;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

public sealed record AffiliationAuditEntry(
    Guid ItemId,
    Guid? SeriesId,
    Guid? SeasonId,
    Dictionary<string, string> ProviderIds,
    Dictionary<string, string> SeriesProviderIds,
    MediaAffiliation[] Affiliations,
    AffiliationConflict[] Conflicts)
{
    public DateTimeOffset? LastRefresh { get; init; }
}

public sealed record AffiliationAudit(DateTimeOffset? LastRefresh, IReadOnlyDictionary<Guid, AffiliationAuditEntry> Items,
    bool Truncated = false)
{
    public static AffiliationAudit Empty { get; } = new(null, new Dictionary<Guid, AffiliationAuditEntry>());
}

public sealed class AffiliationConflictException() : InvalidOperationException("Affiliation settings changed. Reload before saving.");

/// <summary>Private administrative overrides and an audit of the most recent classification.</summary>
public sealed class AffiliationStore : IDisposable
{
    private const int MaximumSettingsBytes = 4 * 1024 * 1024;
    private const int MaximumAuditBytes = 96 * 1024 * 1024;
    internal const int MaximumAuditItems = 150_000;
    private const int MaximumOverrides = 4096;
    private const int MaximumAliases = 1024;
    private const int MaximumValuesPerOverride = 32;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        MaxDepth = 16,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly TimeProvider _clock;
    private readonly ILogger<AffiliationStore> _logger;
    private readonly string _directory;
    private readonly string _settingsPath;
    private readonly string _auditPath;
    private readonly SemaphoreSlim _writes = new(1, 1);
    private readonly Lazy<AffiliationSettings> _initialSettings;
    private readonly Lazy<AffiliationAudit> _initialAudit;
    private AffiliationSettings? _settings;
    private AffiliationAudit? _audit;
    private AffiliationAudit? _savedAudit;
    private bool _validSettings;

    public AffiliationStore(IApplicationPaths paths, TimeProvider clock, ILogger<AffiliationStore> logger)
    {
        _directory = Path.Combine(paths.DataPath, "pseudotv");
        _settingsPath = Path.Combine(_directory, "affiliation-settings.json");
        _auditPath = Path.Combine(_directory, "affiliation-audit.json");
        _clock = clock;
        _logger = logger;
        _initialSettings = new(ReadSettings);
        _initialAudit = new(() => Read<AffiliationAudit>(_auditPath, MaximumAuditBytes, ValidateAudit) ?? AffiliationAudit.Empty);
    }

    public AffiliationSettings State => Volatile.Read(ref _settings) ?? _initialSettings.Value;

    public AffiliationAudit Audit => Volatile.Read(ref _audit) ?? _initialAudit.Value;

    public async Task<AffiliationSettings> UpdateAsync(AffiliationSettings request, CancellationToken cancellationToken)
    {
        ValidateSettings(request);
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var previous = State;
            if (request.Revision != previous.Revision)
            {
                throw new AffiliationConflictException();
            }

            var previousOverrides = previous.Overrides.ToDictionary(entry => entry.ItemId);
            var now = _clock.GetUtcNow();
            var saved = request with
            {
                Revision = checked(previous.Revision + 1),
                Aliases = request.Aliases.Select(alias => new MediaAffiliationAlias
                {
                    Kind = alias.Kind,
                    Name = alias.Name.Trim(),
                    CanonicalName = alias.CanonicalName.Trim(),
                    EntityId = alias.EntityId?.Trim()
                }).ToArray(),
                Overrides = request.Overrides.Select(entry => SaveOverride(entry, previousOverrides.GetValueOrDefault(entry.ItemId), now)).ToArray()
            };
            await WriteAsync(_settingsPath, saved, MaximumSettingsBytes, _validSettings, cancellationToken).ConfigureAwait(false);
            _validSettings = true;
            Volatile.Write(ref _settings, saved);
            return saved;
        }
        finally
        {
            _writes.Release();
        }
    }

    internal void Observe(AffiliationAudit audit) => Volatile.Write(ref _audit, audit);

    public async Task FlushAuditAsync(CancellationToken cancellationToken)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var audit = Volatile.Read(ref _audit);
            if (audit is null || ReferenceEquals(audit, _savedAudit))
            {
                return;
            }

            await WriteAsync(_auditPath, audit, MaximumAuditBytes, backup: false, cancellationToken).ConfigureAwait(false);
            _savedAudit = audit;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // A cache write failure must not interrupt an already published schedule.
            _logger.LogWarning("Unable to persist the PseudoTV affiliation audit ({ErrorType})", exception.GetType().Name);
        }
        finally
        {
            _writes.Release();
        }
    }

    public void Dispose() => _writes.Dispose();

    private static AffiliationOverride SaveOverride(AffiliationOverride entry, AffiliationOverride? previous, DateTimeOffset now)
    {
        if (ReferenceEquals(entry, previous))
        {
            return entry;
        }

        return entry with
        {
            UpdatedAt = now,
            Values = entry.Values.Select(value => previous?.Values.Any(old => ReferenceEquals(value, old)) == true ? value : value with
            {
                Name = value.Name.Trim(),
                EntityId = value.EntityId?.Trim(),
                CountryCode = value.CountryCode?.ToUpperInvariant(),
                Service = "Administrator",
                SourceId = entry.ItemId.ToString("N"),
                Confidence = MediaAffiliationConfidence.Verified,
                ObservedAt = now
            }).ToArray()
        };
    }

    private AffiliationSettings ReadSettings()
    {
        var primary = Read<AffiliationSettings>(_settingsPath, MaximumSettingsBytes, ValidateSettings);
        _validSettings = primary is not null;
        if (primary is not null)
        {
            return primary;
        }

        var backup = Read<AffiliationSettings>(_settingsPath + ".backup", MaximumSettingsBytes, ValidateSettings);
        if (backup is not null)
        {
            return backup;
        }

        if (File.Exists(_settingsPath) || File.Exists(_settingsPath + ".backup"))
        {
            throw new InvalidDataException("PseudoTV affiliation settings and their previous revision could not be read.");
        }

        return new AffiliationSettings();
    }

    private T? Read<T>(string path, int maximumBytes, Action<T> validate) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var input = File.OpenRead(path);
            if (input.Length <= 0 || input.Length > maximumBytes
                || JsonSerializer.Deserialize<T>(input, JsonOptions) is not { } result)
            {
                throw new InvalidDataException("Invalid affiliation state.");
            }

            validate(result);
            return result;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or ArgumentException)
        {
            _logger.LogWarning("Unable to read PseudoTV affiliation data ({ErrorType})", exception.GetType().Name);
            return null;
        }
    }

    private async Task WriteAsync<T>(string path, T value, int maximumBytes, bool backup, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        var pending = path + ".pending";
        var backupPending = path + ".backup.pending";
        try
        {
            File.Delete(pending);
            File.Delete(backupPending);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var output = new FileStream(pending, options))
            {
                await JsonSerializer.SerializeAsync(output, value, JsonOptions, cancellationToken).ConfigureAwait(false);
                if (output.Length > maximumBytes)
                {
                    throw new InvalidDataException("Affiliation data exceeds its storage limit.");
                }

                output.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (backup)
            {
                File.Copy(path, backupPending);
                File.Move(backupPending, path + ".backup", overwrite: true);
            }

            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
            File.Delete(backupPending);
        }
    }

    private static void ValidateSettings(AffiliationSettings value)
    {
        if (value.SchemaVersion != 1 || value.Revision < 0 || value.Aliases is null || value.Overrides is null
            || value.Aliases.Length > MaximumAliases || value.Overrides.Length > MaximumOverrides
            || value.Aliases.Any(alias => alias is null || !Enum.IsDefined(alias.Kind)
                || !AffiliationNames.IsValid(alias.Name) || !AffiliationNames.IsValid(alias.CanonicalName) || !IsOptionalName(alias.EntityId))
            || value.Overrides.Any(entry => entry is null || entry.ItemId == Guid.Empty
                || entry.Roles is null || entry.Roles.Length == 0
                || entry.Roles.Any(role => !Enum.IsDefined(role)) || entry.Roles.Distinct().Count() != entry.Roles.Length
                || entry.Values is null || entry.Values.Length > MaximumValuesPerOverride
                || entry.Values.Any(affiliation => affiliation is null || !entry.Roles.Contains(affiliation.Kind)
                    || !AffiliationNames.IsValid(affiliation.Name) || !IsOptionalName(affiliation.EntityId)
                    || !Enum.IsDefined(affiliation.Scope)
                    || (affiliation.Scope == MediaAffiliationScope.Country || affiliation.Kind == MediaAffiliationKind.CurrentAvailability)
                        && (affiliation.Scope != MediaAffiliationScope.Country || !MediaAffiliations.IsCountryCode(affiliation.CountryCode))
                    || affiliation.CountryCode is { } country && (country.Length != 2 || !country.All(char.IsAsciiLetter)))))
        {
            throw new ArgumentException("Invalid affiliation aliases or item overrides.");
        }

        if (value.Overrides.Select(entry => entry.ItemId).Distinct().Count() != value.Overrides.Length
            || value.Aliases.Select(alias => (alias.Kind, Name: MediaAffiliations.Normalize(alias.Name))).Distinct().Count() != value.Aliases.Length)
        {
            throw new ArgumentException("Affiliation aliases and item overrides must be unique.");
        }
    }

    private static void ValidateAudit(AffiliationAudit audit)
    {
        if (audit.Items is null || audit.Items.Count > MaximumAuditItems
            || audit.Items.Any(pair => pair.Value is not { ProviderIds: not null, SeriesProviderIds: not null,
                    Affiliations: not null, Conflicts: not null } entry || pair.Key == Guid.Empty || pair.Key != entry.ItemId
                || entry.Affiliations.Any(affiliation => affiliation is null)
                || entry.Conflicts.Any(conflict => conflict?.Evidence is null || conflict.Evidence.Any(affiliation => affiliation is null))))
        {
            throw new InvalidDataException("Unsupported affiliation audit.");
        }
    }

    private static bool IsOptionalName(string? value) => value is null || AffiliationNames.IsValid(value);
}

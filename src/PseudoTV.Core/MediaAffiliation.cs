using System.Text;

namespace PseudoTV.Core;

public enum MediaAffiliationKind
{
    OriginalNetwork,
    OriginalStreamingService,
    ProductionStudio,
    Distributor,
    OriginalMovieNetwork,
    CurrentAvailability,
    HistoricalNetwork
}

public enum MediaAffiliationScope
{
    Unknown,
    Worldwide,
    Country
}

public enum MediaAffiliationGranularity
{
    Unknown,
    Movie,
    Series,
    Season,
    Episode
}

public enum MediaAffiliationConfidence
{
    Unverified,
    Inferred,
    Verified
}

public sealed record MediaAffiliation
{
    public MediaAffiliationKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? EntityId { get; init; }
    public string? CountryCode { get; init; }
    public string Service { get; init; } = string.Empty;
    public string? SourceId { get; init; }
    public string? SourceName { get; init; }
    public MediaAffiliationScope Scope { get; init; }
    public MediaAffiliationGranularity Granularity { get; init; }
    public MediaAffiliationConfidence Confidence { get; init; }
    public bool IsStreamingOutlet { get; init; }
    public DateTimeOffset? ObservedAt { get; init; }
}

public sealed record MediaAffiliationAlias
{
    public MediaAffiliationKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string CanonicalName { get; init; } = string.Empty;
    public string? EntityId { get; init; }
}

public sealed record MediaAffiliationThreshold
{
    public MediaAffiliationKind Kind { get; init; }
    public int? MinimumItems { get; init; }
    public int? MinimumMinutes { get; init; }
}

public sealed record MediaAffiliationFilter
{
    public MediaAffiliationKind Kind { get; init; }
    public string Identity { get; init; } = string.Empty;
    public string[] SourceIdentities { get; init; } = [];
    public string? CountryCode { get; init; }
    public bool RequireNoCountry { get; init; }
    public bool RequireStreamingOutlet { get; init; }
    public int? MaximumAgeDays { get; init; }
}

public static class MediaAffiliations
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public static string NameIdentity(string name) => "name:" + Normalize(name);

    public static string Identity(MediaAffiliation affiliation) =>
        string.IsNullOrWhiteSpace(affiliation.EntityId) ? NameIdentity(affiliation.Name) : "id:" + Normalize(affiliation.EntityId);

    public static bool IsCountryCode(string? value) => value is { Length: 2 } && value.All(char.IsAsciiLetter);

    public static bool IsVerified(MediaAffiliation affiliation) =>
        affiliation.Confidence == MediaAffiliationConfidence.Verified &&
        Enum.IsDefined(affiliation.Kind) && Enum.IsDefined(affiliation.Scope) && Enum.IsDefined(affiliation.Granularity) &&
        ValidLabel(affiliation.Name, ConfigurationValidation.MaximumLabelLength) &&
        ValidLabel(affiliation.Service, ConfigurationValidation.MaximumLabelLength) &&
        (affiliation.EntityId is null || ValidLabel(affiliation.EntityId, ConfigurationValidation.MaximumLabelLength)) &&
        (affiliation.CountryCode is null || IsCountryCode(affiliation.CountryCode)) &&
        (affiliation.Scope != MediaAffiliationScope.Country || IsCountryCode(affiliation.CountryCode)) &&
        (affiliation.Kind != MediaAffiliationKind.CurrentAvailability ||
            (affiliation.Scope == MediaAffiliationScope.Country && affiliation.ObservedAt.HasValue));

    internal static bool FitsMediaKind(MediaKind kind, MediaAffiliation affiliation) => kind switch
    {
        MediaKind.Movie => affiliation.Granularity is MediaAffiliationGranularity.Unknown or MediaAffiliationGranularity.Movie,
        MediaKind.Episode => affiliation.Granularity is not MediaAffiliationGranularity.Movie,
        _ => false
    };

    // Aliases affect channel labels and selection only. They do not upgrade the confidence or change the source record.
    public static MediaAffiliation ApplyAlias(MediaAffiliation affiliation, IReadOnlyList<MediaAffiliationAlias> aliases)
    {
        if (aliases.Count == 0)
        {
            return affiliation;
        }

        var name = Normalize(affiliation.Name);
        var alias = aliases.FirstOrDefault(entry => entry.Kind == affiliation.Kind && Names.Equals(Normalize(entry.Name), name))
            ?? aliases.FirstOrDefault(entry => entry.Kind == affiliation.Kind && Names.Equals(Normalize(entry.CanonicalName), name));
        return alias is null ? affiliation : affiliation with
        {
            Name = alias.CanonicalName,
            EntityId = alias.EntityId,
            SourceName = affiliation.SourceName ?? affiliation.Name
        };
    }

    public static string Normalize(string name) => name.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();

    internal static Func<MediaAffiliation, bool> Compile(MediaAffiliationFilter filter, DateTimeOffset now)
    {
        var identities = new HashSet<string>(filter.SourceIdentities, Names) { filter.Identity };
        var age = filter.MaximumAgeDays ?? (filter.Kind == MediaAffiliationKind.CurrentAvailability ? 30 : (int?)null);
        var cutoff = age is int days ? now.AddDays(-days) : (DateTimeOffset?)null;
        return affiliation => filter.Kind == affiliation.Kind && IsVerified(affiliation) &&
            (!filter.RequireNoCountry || affiliation.CountryCode is null) &&
            (!filter.RequireStreamingOutlet || affiliation.IsStreamingOutlet) &&
            (filter.CountryCode is null || Names.Equals(affiliation.CountryCode, filter.CountryCode)) &&
            (cutoff is null || (affiliation.ObservedAt >= cutoff && affiliation.ObservedAt <= now)) &&
            (identities.Contains(Identity(affiliation)) || identities.Contains(NameIdentity(affiliation.Name)));
    }

    internal static bool ValidLabel(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength && !value.Any(char.IsControl);
}

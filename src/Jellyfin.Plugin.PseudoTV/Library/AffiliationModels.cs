using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

public sealed record AffiliationSettings
{
    public int SchemaVersion { get; init; } = 1;
    public long Revision { get; init; }
    public bool EnableTvMaze { get; init; }
    public bool EnableWikidata { get; init; }
    public bool EnableTheTvdb { get; init; }
    public bool EnableImdb { get; init; }
    public MediaAffiliationAlias[] Aliases { get; init; } = [];
    public AffiliationOverride[] Overrides { get; init; } = [];

    internal bool HasEnabledProvider => EnableTvMaze || EnableWikidata || EnableTheTvdb || EnableImdb;
}

public sealed record AffiliationOverride(Guid ItemId, MediaAffiliationKind[] Roles, MediaAffiliation[] Values)
{
    public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed record AffiliationConflict(MediaAffiliationKind Kind, MediaAffiliation[] Evidence);

internal static class AffiliationNames
{
    internal static bool IsValid(string? value) => value is { Length: <= 128 }
        && !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
}

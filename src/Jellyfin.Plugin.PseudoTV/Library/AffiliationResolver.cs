using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal sealed record AffiliationLevel(
    Guid ItemId,
    MediaAffiliationGranularity Granularity,
    MediaAffiliation[] Tags,
    MediaAffiliation[] Studios)
{
    internal static AffiliationLevel Create(Guid id, MediaAffiliationGranularity granularity, IEnumerable<string> tags,
        IEnumerable<string> studios)
    {
        var sourceId = id.ToString("N");
        var typed = new List<MediaAffiliation>();
        foreach (var tag in tags)
        {
            var separator = tag.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var kind = tag[..separator].Trim().ToUpperInvariant() switch
            {
                "ORIGINAL NETWORK" => MediaAffiliationKind.OriginalNetwork,
                "ORIGINAL STREAMING SERVICE" => MediaAffiliationKind.OriginalStreamingService,
                "PRODUCTION STUDIO" => MediaAffiliationKind.ProductionStudio,
                "DISTRIBUTOR" => MediaAffiliationKind.Distributor,
                "MOVIE NETWORK" or "ORIGINAL MOVIE NETWORK" => MediaAffiliationKind.OriginalMovieNetwork,
                "HISTORICAL NETWORK" => MediaAffiliationKind.HistoricalNetwork,
                _ => (MediaAffiliationKind?)null
            };
            var name = tag[(separator + 1)..].Trim();
            if (kind is not { } role || !AffiliationNames.IsValid(name))
            {
                continue;
            }

            typed.Add(new MediaAffiliation
            {
                Kind = role,
                Name = name,
                Service = "Jellyfin role tag",
                SourceId = sourceId,
                Granularity = granularity,
                Confidence = MediaAffiliationConfidence.Verified
            });
        }

        // Jellyfin's TMDB series provider merges broadcast networks and production companies in this
        // field. Keep its evidence available as a studio candidate with unknown attribution.
        var studioClaims = studios.Where(AffiliationNames.IsValid).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new MediaAffiliation
            {
                Kind = MediaAffiliationKind.ProductionStudio,
                Name = name.Trim(),
                Service = "Jellyfin Studios",
                SourceId = sourceId,
                Granularity = granularity,
                Confidence = granularity == MediaAffiliationGranularity.Movie
                    ? MediaAffiliationConfidence.Verified : MediaAffiliationConfidence.Unverified
            }).ToArray();
        return new AffiliationLevel(id, granularity, typed.ToArray(), studioClaims);
    }
}

/// <summary>Resolves each role independently. Local role evidence never comes from a bare studio name.</summary>
internal sealed class AffiliationResolver
{
    private static readonly MediaAffiliationKind[] Roles = Enum.GetValues<MediaAffiliationKind>();
    private readonly Dictionary<Guid, AffiliationOverride> _overrides;
    private readonly Dictionary<(MediaAffiliationKind, string), MediaAffiliationAlias> _aliases;
    private readonly Dictionary<(MediaAffiliationKind, string), MediaAffiliationAlias> _canonicalAliases;

    internal AffiliationResolver(AffiliationSettings settings)
    {
        _overrides = settings.Overrides.ToDictionary(entry => entry.ItemId);
        _aliases = settings.Aliases.ToDictionary(alias => (alias.Kind, MediaAffiliations.Normalize(alias.Name)));
        _canonicalAliases = settings.Aliases.GroupBy(alias => (alias.Kind, MediaAffiliations.Normalize(alias.CanonicalName)))
            .Where(group => group.Select(alias => alias.EntityId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
            .ToDictionary(group => group.Key, group => group.First());
    }

    internal (MediaAffiliation[] Affiliations, AffiliationConflict[] Conflicts) Resolve(
        IReadOnlyList<AffiliationLevel> levels, IReadOnlyList<MediaAffiliation> provider)
    {
        var affiliations = new List<MediaAffiliation>();
        var conflicts = new List<AffiliationConflict>();
        foreach (var role in Roles)
        {
            var selected = FindOverride(levels, role) ?? FindSourcedEvidence(levels, provider, role);

            if (selected is null && role == MediaAffiliationKind.ProductionStudio)
            {
                selected = levels.FirstOrDefault(level => level.Studios.Length > 0)?.Studios;
            }

            if (selected is null || selected.Length == 0)
            {
                continue;
            }

            var canonical = selected.Select(Canonicalize)
                .DistinctBy(MediaAffiliations.Identity, StringComparer.OrdinalIgnoreCase)
                .OrderBy(MediaAffiliations.Identity, StringComparer.Ordinal)
                .ToArray();
            if (canonical.Length > 1 && role is MediaAffiliationKind.OriginalNetwork
                or MediaAffiliationKind.OriginalStreamingService or MediaAffiliationKind.OriginalMovieNetwork)
            {
                conflicts.Add(new AffiliationConflict(role, canonical));
            }
            else
            {
                affiliations.AddRange(canonical);
            }
        }

        return (affiliations.ToArray(), conflicts.ToArray());
    }

    private MediaAffiliation[]? FindOverride(IReadOnlyList<AffiliationLevel> levels, MediaAffiliationKind role)
    {
        foreach (var level in levels)
        {
            if (!_overrides.TryGetValue(level.ItemId, out var entry) || !entry.Roles.Contains(role))
            {
                continue;
            }

            return entry.Values.Where(value => value.Kind == role).Select(value => value with
            {
                Service = "Administrator",
                SourceId = level.ItemId.ToString("N"),
                Granularity = level.Granularity,
                Confidence = MediaAffiliationConfidence.Verified,
                ObservedAt = value.ObservedAt ?? entry.UpdatedAt
            }).ToArray();
        }

        return null;
    }

    private static MediaAffiliation[]? FindTags(IReadOnlyList<AffiliationLevel> levels, MediaAffiliationKind role)
    {
        var level = levels.FirstOrDefault(level => level.Tags.Any(tag => tag.Kind == role));
        return level?.Tags.Where(tag => tag.Kind == role).ToArray();
    }

    private static MediaAffiliation[]? FindSourcedEvidence(IReadOnlyList<AffiliationLevel> levels,
        IReadOnlyList<MediaAffiliation> provider, MediaAffiliationKind role)
    {
        var tags = FindTags(levels, role);
        var providerClaims = provider.Where(value => value.Kind == role
            && (tags is null || value.Granularity > tags[0].Granularity)).ToArray();
        return providerClaims.Length == 0 ? tags : providerClaims;
    }

    private MediaAffiliation Canonicalize(MediaAffiliation value)
    {
        var name = MediaAffiliations.Normalize(value.Name);
        var builtin = BuiltInName(value, name);
        var alias = FindAlias(value.Kind, name) ?? (builtin is null ? null : FindAlias(value.Kind, MediaAffiliations.Normalize(builtin)));
        if (alias is not null)
        {
            return value with { Name = alias.CanonicalName, EntityId = alias.EntityId, SourceName = value.SourceName ?? value.Name };
        }

        return builtin is null ? value : value with { Name = builtin, SourceName = value.SourceName ?? value.Name };
    }

    private MediaAffiliationAlias? FindAlias(MediaAffiliationKind role, string name) =>
        _aliases.GetValueOrDefault((role, name)) ?? _canonicalAliases.GetValueOrDefault((role, name));

    // Exact spelling variants only. The label does not change the role, provider identity or territory.
    private static string? BuiltInName(MediaAffiliation value, string name) => value.Kind switch
    {
        MediaAffiliationKind.OriginalStreamingService or MediaAffiliationKind.CurrentAvailability or MediaAffiliationKind.Distributor
            when value.Kind != MediaAffiliationKind.Distributor || value.IsStreamingOutlet => name switch
        {
            "NETFLIX, INC." => "Netflix",
            "AMAZON PRIME VIDEO" => "Prime Video",
            "APPLE TV PLUS" => "Apple TV+",
            _ => null
        },
        MediaAffiliationKind.OriginalNetwork or MediaAffiliationKind.OriginalMovieNetwork or MediaAffiliationKind.HistoricalNetwork
            when value.CountryCode is null || string.Equals(value.CountryCode, "US", StringComparison.OrdinalIgnoreCase) => name switch
        {
            "HOME BOX OFFICE" => "HBO",
            "NATIONAL BROADCASTING COMPANY" => "NBC",
            "AMERICAN BROADCASTING COMPANY" => "ABC",
            "COLUMBIA BROADCASTING SYSTEM" => "CBS",
            _ => null
        },
        _ => null
    };
}

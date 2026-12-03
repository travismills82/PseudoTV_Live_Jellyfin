using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal sealed class AffiliationProjection(AffiliationSettings settings, TvMazeNetworkProvider tvMaze,
    WikidataDistributorProvider wikidata)
{
    private readonly AffiliationResolver _resolver = new(settings);
    private readonly Dictionary<Guid, AffiliationLevel> _levels = [];
    private readonly Dictionary<Guid, Dictionary<string, string>> _ids = [];
    private readonly Dictionary<(Guid, int?), MediaAffiliation[]> _providerEvidence = [];
    private readonly Dictionary<WikidataMovieId, MediaAffiliation[]> _distributors = [];

    internal AffiliationSettings Settings { get; } = settings;

    internal Dictionary<Guid, AffiliationConflict[]> Conflicts { get; } = [];

    internal MediaItem Apply(MediaItem media, BaseItem item, Season? season, Series? series)
    {
        var levels = new List<AffiliationLevel>(3) { Level(item) };
        if (season is not null)
        {
            levels.Add(Level(season));
        }

        if (series is not null)
        {
            levels.Add(Level(series));
        }

        var providerIds = ProviderIds(item);
        var seriesProviderIds = series is null ? [] : ProviderIds(series);
        MediaAffiliation[] provider = series is not null && Settings.EnableTvMaze
            ? GetTvEvidence(series.Id, season?.IndexNumber ?? media.SeasonNumber, seriesProviderIds)
            : item is Movie && Settings.EnableWikidata ? GetDistributorEvidence(providerIds) : [];
        var (affiliations, conflicts) = _resolver.Resolve(levels, provider);
        if (conflicts.Length > 0)
        {
            Conflicts[media.Id] = conflicts;
        }

        return media with
        {
            ProviderIds = providerIds,
            SeriesProviderIds = seriesProviderIds,
            Affiliations = affiliations
        };
    }

    private AffiliationLevel Level(BaseItem item)
    {
        if (item is not (Series or Season))
        {
            var role = item is Movie ? MediaAffiliationGranularity.Movie :
                item is Episode ? MediaAffiliationGranularity.Episode : MediaAffiliationGranularity.Unknown;
            return AffiliationLevel.Create(item.Id, role, item.Tags, item.Studios);
        }

        if (!_levels.TryGetValue(item.Id, out var level))
        {
            var granularity = item is Series ? MediaAffiliationGranularity.Series : MediaAffiliationGranularity.Season;
            level = AffiliationLevel.Create(item.Id, granularity, item.Tags, item.Studios);
            _levels.Add(item.Id, level);
        }

        return level;
    }

    private Dictionary<string, string> ProviderIds(BaseItem item)
    {
        if (_ids.TryGetValue(item.Id, out var ids))
        {
            return ids;
        }

        ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in item.ProviderIds.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (value is { Length: > 0 and <= 32 } && !value.Any(char.IsControl)
                && key.ToUpperInvariant() is "IMDB" or "TMDB" or "TVDB" or "TVMAZE")
            {
                ids[key.ToUpperInvariant()] = value.Trim();
            }
        }

        if (item is Series)
        {
            _ids.Add(item.Id, ids);
        }

        return ids;
    }

    private MediaAffiliation[] GetTvEvidence(Guid seriesId, int? season, IReadOnlyDictionary<string, string> providerIds)
    {
        var key = (seriesId, season);
        if (!_providerEvidence.TryGetValue(key, out var claim))
        {
            var ids = TvMazeSeriesIds.From(providerIds);
            if (ids is not null && tvMaze.GetCached(ids, season) is { } evidence)
            {
                var type = evidence.IsStreaming ? "webchannel" : "network";
                claim = [new MediaAffiliation
                {
                    Kind = evidence.IsStreaming ? MediaAffiliationKind.OriginalStreamingService : MediaAffiliationKind.OriginalNetwork,
                    Name = evidence.Name,
                    EntityId = FormattableString.Invariant($"tvmaze:{type}:{evidence.EntityId}"),
                    Service = "TVmaze",
                    SourceId = evidence.AttributionUrl,
                    CountryCode = evidence.CountryCode,
                    Scope = evidence.CountryCode is null ? MediaAffiliationScope.Unknown : MediaAffiliationScope.Country,
                    Granularity = evidence.Scope == TvMazeNetworkScope.Season
                        ? MediaAffiliationGranularity.Season : MediaAffiliationGranularity.Series,
                    Confidence = MediaAffiliationConfidence.Verified,
                    ObservedAt = evidence.ObservedAt
                }];
            }

            claim ??= [];
            _providerEvidence.Add(key, claim);
        }

        return claim;
    }

    private MediaAffiliation[] GetDistributorEvidence(IReadOnlyDictionary<string, string> providerIds)
    {
        if (WikidataMovieId.From(providerIds) is not { } id)
        {
            return [];
        }

        if (!_distributors.TryGetValue(id, out var distributors))
        {
            distributors = wikidata.GetCached(id).Select(entry => new MediaAffiliation
            {
                Kind = MediaAffiliationKind.Distributor,
                Name = entry.Name,
                EntityId = "wikidata:" + entry.EntityId,
                Service = "Wikidata",
                SourceId = entry.AttributionUrl,
                Granularity = MediaAffiliationGranularity.Movie,
                Confidence = MediaAffiliationConfidence.Verified,
                ObservedAt = entry.ObservedAt,
                IsStreamingOutlet = entry.IsStreamingOutlet
            }).ToArray();
            _distributors.Add(id, distributors);
        }

        return distributors;
    }
}

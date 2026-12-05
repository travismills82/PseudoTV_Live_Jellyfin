namespace PseudoTV.Core;

/// <summary>Shares source-library lookups across all scopes in one schedule update.</summary>
internal sealed class SchedulingLibrary(IReadOnlyList<MediaItem> items)
{
    private const int MaximumSharedSourceItems = 250_000;
    private const int MaximumSharedSources = 64;
    private readonly Dictionary<(Guid Library, PlaybackOrder Order), MediaItem[]> _orderedSources = [];
    private int _sharedSourceItems;
    private readonly Lazy<ILookup<Guid, MediaItem>> _byLibrary = new(() => items.ToLookup(item => item.LibraryId));
    private readonly Lazy<ILookup<Guid, MediaItem>> _byFolder =
        new(() => items.SelectMany(item => item.AncestorIds.Select(id => (Id: id, Item: item)))
            .ToLookup(entry => entry.Id, entry => entry.Item));
    private readonly Lazy<ILookup<(MediaAffiliationKind Kind, string Identity), MediaItem>> _byAffiliation =
        new(() => AffiliationKeys(items).ToLookup(entry => entry.Key, entry => entry.Item));

    public IEnumerable<MediaItem> Select(MediaFilter filter, DateTimeOffset now)
    {
        if (filter.Affiliations.Length > 0)
        {
            var index = _byAffiliation.Value;
            var candidates = filter.Affiliations.SelectMany(affiliation =>
                affiliation.SourceIdentities.Prepend(affiliation.Identity)
                    .SelectMany(identity => index[(affiliation.Kind, identity.ToUpperInvariant())]));
            return filter.Select(candidates.DistinctBy(item => item.Id), now);
        }

        // A folder lookup can narrow the candidates only if folders make up the entire source union.
        if (filter.FolderIds.Length > 0 && filter.ItemIds.Length == 0 && filter.LibraryIds.Length == 0 &&
            filter.CollectionIds.Length == 0 && filter.PlaylistIds.Length == 0 &&
            filter.SeriesIds.Length == 0 && filter.SeasonIds.Length == 0)
        {
            var index = _byFolder.Value;
            return filter.Select(filter.FolderIds.SelectMany(id => index[id]).DistinctBy(item => item.Id), now);
        }

        // Required libraries always intersect the source union.
        if (filter.RequiredLibraryIds.Length > 0)
        {
            return filter.Select(Libraries(filter.RequiredLibraryIds), now);
        }

        if (filter.LibraryIds.Length > 0 && filter.ItemIds.Length == 0 && filter.FolderIds.Length == 0 &&
            filter.CollectionIds.Length == 0 && filter.PlaylistIds.Length == 0 &&
            filter.SeriesIds.Length == 0 && filter.SeasonIds.Length == 0)
        {
            return filter.Select(Libraries(filter.LibraryIds), now);
        }

        return filter.Select(items, now);
    }

    public MediaItem[] Order(MediaFilter sources, ChannelRules rules, HashSet<Guid> reserved, DateTimeOffset now)
    {
        var order = rules.Order ?? PlaybackOrder.Shuffle;
        if (rules.Filter is null && reserved.Count == 0 && sources.IsPlainLibrarySource)
        {
            // Random and shuffle begin with the same canonical ID order. Their per-channel state is separate.
            var key = (sources.LibraryIds[0], order == PlaybackOrder.Random ? PlaybackOrder.Shuffle : order);
            if (_orderedSources.TryGetValue(key, out var ordered))
            {
                return ordered;
            }

            ordered = PlaybackPool.OrderItems(Select(sources, now), order);
            if (_orderedSources.Count < MaximumSharedSources && ordered.Length <= MaximumSharedSourceItems - _sharedSourceItems)
            {
                _orderedSources.Add(key, ordered);
                _sharedSourceItems += ordered.Length;
            }

            return ordered;
        }

        var items = Select(sources, now).Where(item => !reserved.Contains(item.Id));
        return PlaybackPool.OrderItems(rules.Filter?.Select(items, now) ?? items, order);
    }

    private IEnumerable<MediaItem> Libraries(Guid[] ids)
    {
        var index = _byLibrary.Value;
        return ids.Distinct().SelectMany(id => index[id]);
    }

    private static IEnumerable<((MediaAffiliationKind Kind, string Identity) Key, MediaItem Item)> AffiliationKeys(
        IReadOnlyList<MediaItem> items)
    {
        foreach (var item in items)
        {
            foreach (var affiliation in item.Affiliations)
            {
                if (!MediaAffiliations.IsVerified(affiliation) || !MediaAffiliations.FitsMediaKind(item.Kind, affiliation))
                {
                    continue;
                }

                var identity = MediaAffiliations.Identity(affiliation).ToUpperInvariant();
                var name = MediaAffiliations.NameIdentity(affiliation.Name).ToUpperInvariant();
                yield return ((affiliation.Kind, identity), item);
                if (!string.Equals(identity, name, StringComparison.Ordinal))
                {
                    yield return ((affiliation.Kind, name), item);
                }
            }
        }
    }
}

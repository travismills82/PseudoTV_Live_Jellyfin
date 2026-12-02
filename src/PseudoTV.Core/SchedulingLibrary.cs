namespace PseudoTV.Core;

/// <summary>Shares source-library lookups across all scopes in one schedule update.</summary>
internal sealed class SchedulingLibrary(IReadOnlyList<MediaItem> items)
{
    private const int MaximumSharedSourceItems = 250_000;
    private const int MaximumSharedSources = 64;
    private readonly Dictionary<(Guid Library, PlaybackOrder Order), MediaItem[]> _orderedSources = [];
    private int _sharedSourceItems;
    private readonly Lazy<ILookup<Guid, MediaItem>> _byLibrary = new(() => items.ToLookup(item => item.LibraryId));

    public IEnumerable<MediaItem> Select(MediaFilter filter, DateTimeOffset now)
    {
        // Required libraries always intersect the source union. Plain library sources can narrow
        // the candidates only when the filter has no other selectors in that union.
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
}

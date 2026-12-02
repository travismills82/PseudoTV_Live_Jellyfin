namespace PseudoTV.Core;

/// <summary>Shares source-library lookups across all scopes in one schedule update.</summary>
internal sealed class SchedulingLibrary(IReadOnlyList<MediaItem> items)
{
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

    private IEnumerable<MediaItem> Libraries(Guid[] ids)
    {
        var index = _byLibrary.Value;
        return ids.Distinct().SelectMany(id => index[id]);
    }
}

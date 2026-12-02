namespace PseudoTV.Core;

internal sealed class PlaybackPool
{
    private readonly Guid _channelId;
    private readonly Guid _scopeId;
    private readonly MediaItem[] _items;
    private readonly PlaybackOrder _order;
    private readonly bool _repeat;
    private readonly TimeSpan _minimumRepeat;
    private long _shuffledCycle = -1;
    private MediaItem[]? _shuffled;

    public PlaybackPool(Guid channelId, Guid scopeId, MediaItem[] orderedItems, ChannelRules rules)
    {
        _channelId = channelId;
        _scopeId = scopeId;
        _order = rules.Order ?? PlaybackOrder.Shuffle;
        _repeat = rules.Repeat ?? true;
        _minimumRepeat = TimeSpan.FromMinutes(rules.MinimumRepeatMinutes ?? 0);
        _items = orderedItems;

        if (_repeat && rules.GenreWeight is { Multiplier: > 1 } weight)
        {
            // Rule 705 appends extra positions for matching genres. Air history still uses real item IDs.
            var extras = _items.Where(item => item.Genres.Any(genre => genre.Contains(weight.Keyword, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(item => Enumerable.Repeat(item, weight.Multiplier - 1));
            _items = [.. _items, .. extras];
        }
    }

    internal static MediaItem[] OrderItems(IEnumerable<MediaItem> items, PlaybackOrder order)
    {
        var ranked = items.DistinctBy(item => item.Id);
        return order switch
        {
            PlaybackOrder.EpisodeOrder => Episodes(ranked).ToArray(),
            PlaybackOrder.InterleavedSeries => Interleave(ranked),
            PlaybackOrder.PremiereDate => ranked.OrderBy(item => item.PremiereDate ?? DateTimeOffset.MaxValue)
                .ThenBy(item => item.Year).ThenBy(item => item.Id).ToArray(),
            PlaybackOrder.RecentlyAdded => ranked.OrderByDescending(item => item.DateAdded).ThenBy(item => item.Id).ToArray(),
            PlaybackOrder.Sequential => ranked.OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id).ToArray(),
            _ => ranked.OrderBy(item => item.Id).ToArray()
        };
    }

    public MediaItem? Select(long sequence, DateTimeOffset now, Dictionary<Guid, DateTimeOffset> aired)
    {
        if (_items.Length == 0 || (!_repeat && sequence >= _items.Length))
        {
            return null;
        }

        var position = (int)(sequence % _items.Length);
        if (_order == PlaybackOrder.Random && _repeat)
        {
            position = (int)(StableIdentity.Seed(_channelId, _scopeId, sequence, 0) % (ulong)_items.Length);
        }

        var items = _order == PlaybackOrder.Shuffle || (_order == PlaybackOrder.Random && !_repeat)
            ? Shuffle(sequence / _items.Length)
            : _items;
        if (!_repeat || _minimumRepeat == TimeSpan.Zero)
        {
            return items[position];
        }

        for (var index = 0; index < items.Length; index++)
        {
            var item = items[(position + index) % items.Length];
            if (!aired.TryGetValue(item.Id, out var last) || now - last >= _minimumRepeat)
            {
                return item;
            }
        }

        return null;
    }

    private MediaItem[] Shuffle(long cycle)
    {
        if (_shuffled is not null && _shuffledCycle == cycle)
        {
            return _shuffled;
        }

        var items = (MediaItem[])_items.Clone();
        var state = StableIdentity.Seed(_channelId, _scopeId, cycle, 1);
        for (var index = items.Length - 1; index > 0; index--)
        {
            var other = (int)(Next(ref state) % (ulong)(index + 1));
            (items[index], items[other]) = (items[other], items[index]);
        }

        _shuffled = items;
        _shuffledCycle = cycle;
        return items;
    }

    private static ulong Next(ref ulong state)
    {
        // SplitMix64 keeps the permutation independent of System.Random implementation changes.
        state += 0x9e3779b97f4a7c15UL;
        var mixed = (state ^ (state >> 30)) * 0xbf58476d1ce4e5b9UL;
        mixed = (mixed ^ (mixed >> 27)) * 0x94d049bb133111ebUL;
        return mixed ^ (mixed >> 31);
    }

    private static IOrderedEnumerable<MediaItem> Episodes(IEnumerable<MediaItem> items) =>
        items.OrderBy(item => item.SeriesTitle ?? item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SeriesId).ThenBy(item => item.SeasonNumber)
            .ThenBy(item => item.EpisodeNumber).ThenBy(item => item.PremiereDate).ThenBy(item => item.Id);

    private static MediaItem[] Interleave(IEnumerable<MediaItem> items) =>
        Episodes(items).GroupBy(item => item.SeriesId ?? item.Id)
            .SelectMany(group => group.Select((item, index) => (Item: item, Index: index)))
            .OrderBy(pair => pair.Index).Select(pair => pair.Item).ToArray();
}

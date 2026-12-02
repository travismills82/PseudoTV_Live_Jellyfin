namespace PseudoTV.Core;

internal sealed class PlaybackPool
{
    private readonly Guid _channelId;
    private readonly Guid _scopeId;
    private readonly MediaItem[] _items;
    private readonly PlaybackOrder _order;
    private readonly bool _repeat;
    private readonly TimeSpan _minimumRepeat;
    private readonly int _seriesRunLimit;
    private readonly DateTimeOffset _builtAt;
    private readonly DateTimeOffset? _recentCutoff;
    private long _shuffledCycle = -1;
    private MediaItem[]? _shuffled;

    public PlaybackPool(Guid channelId, Guid scopeId, MediaItem[] orderedItems, ChannelRules rules, DateTimeOffset now)
    {
        _channelId = channelId;
        _scopeId = scopeId;
        _order = rules.Order ?? PlaybackOrder.Shuffle;
        _repeat = rules.Repeat ?? true;
        _minimumRepeat = TimeSpan.FromMinutes(rules.MinimumRepeatMinutes ?? 0);
        _seriesRunLimit = rules.SeriesRunLimit ?? 0;
        _builtAt = now;
        _recentCutoff = rules.RecentFirstDays is int days && days > 0 ? now.AddDays(-days) : null;
        _items = _order is PlaybackOrder.Shuffle or PlaybackOrder.Random ? orderedItems : ApplyOrderedRules(orderedItems);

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

        _shuffled = ApplyOrderedRules(items);
        _shuffledCycle = cycle;
        return _shuffled;
    }

    private MediaItem[] ApplyOrderedRules(MediaItem[] items)
    {
        if (_seriesRunLimit > 0 && items.Length > _seriesRunLimit)
        {
            var ordered = new List<MediaItem>(items.Length);
            var deferred = new List<MediaItem>();
            MediaItem? previous = null;
            var runLength = 0;
            foreach (var item in items)
            {
                var sameSeries = item.Kind == MediaKind.Episode && previous?.Kind == MediaKind.Episode &&
                    item.SeriesId == previous.SeriesId && (item.SeriesId.HasValue ||
                        (!string.IsNullOrWhiteSpace(item.SeriesTitle) &&
                            string.Equals(item.SeriesTitle, previous.SeriesTitle, StringComparison.OrdinalIgnoreCase)));
                runLength = sameSeries ? runLength + 1 : 1;
                (runLength > _seriesRunLimit ? deferred : ordered).Add(item);
                previous = item;
            }

            if (deferred.Count > 0)
            {
                ordered.AddRange(deferred);
                items = ordered.ToArray();
            }
        }

        if (_recentCutoff is DateTimeOffset cutoff && items.Length > 1)
        {
            // Preserve the existing order inside both groups, including prior rule 703 deferrals.
            var recent = new List<MediaItem>();
            var remaining = new List<MediaItem>();
            foreach (var item in items)
            {
                (item.DateAdded >= cutoff && item.DateAdded <= _builtAt ? recent : remaining).Add(item);
            }

            if (recent.Count > 0 && remaining.Count > 0)
            {
                recent.AddRange(remaining);
                items = recent.ToArray();
            }
        }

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

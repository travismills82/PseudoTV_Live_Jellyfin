namespace PseudoTV.Core;

public enum ProgrammeKind
{
    Media,
    Filler,
    Slate
}

public sealed record Programme
{
    public Guid Id { get; init; }
    public Guid? MediaId { get; init; }
    public ProgrammeKind Kind { get; init; }
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset End { get; init; }
    public TimeSpan MediaOffset { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? OriginalTitle { get; init; }
    public string? SeriesTitle { get; init; }
    public string? Description { get; init; }
    public string[] Genres { get; init; } = [];
    public int? SeasonNumber { get; init; }
    public int? EpisodeNumber { get; init; }
    public int? Year { get; init; }
    public string? Rating { get; init; }
    public DateTimeOffset? PremiereDate { get; init; }
    public Guid? ArtworkItemId { get; init; }
    public bool IsRepeat { get; init; }
    public Guid? BlockId { get; init; }
    public long Sequence { get; init; }
    public bool AdvancesSequence { get; init; }

    public TimeSpan PositionAt(DateTimeOffset instant) =>
        MediaOffset + (instant <= Start ? TimeSpan.Zero : (instant >= End ? End : instant) - Start);
}

public sealed record ScheduleSettings
{
    public int GuideDays { get; init; } = 14;
    public int ProtectedMinutes { get; init; } = 120;
    public int HistoryHours { get; init; } = 6;
    public int FallbackMinutes { get; init; } = 15;
    public int MaximumEntriesPerChannel { get; init; } = 50_000;
    public string TimeZoneId { get; init; } = "UTC";
}

public sealed record ChannelSchedule
{
    public Guid ChannelId { get; init; }
    public Programme[] Programmes { get; init; } = [];
    public Dictionary<Guid, long> PriorSequences { get; init; } = [];
    public Dictionary<Guid, DateTimeOffset> PriorMediaAirs { get; init; } = [];
    public Dictionary<Guid, DateTimeOffset> PriorFillerAirs { get; init; } = [];

    public Programme? At(DateTimeOffset instant)
    {
        var index = FirstEndingAfter(instant);
        return index < Programmes.Length && Programmes[index].Start <= instant ? Programmes[index] : null;
    }

    public IEnumerable<Programme> Between(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start)
        {
            yield break;
        }

        for (var index = FirstEndingAfter(start); index < Programmes.Length && Programmes[index].Start < end; index++)
        {
            yield return Programmes[index];
        }
    }

    private int FirstEndingAfter(DateTimeOffset instant)
    {
        var low = 0;
        var high = Programmes.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (Programmes[middle].End <= instant)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}

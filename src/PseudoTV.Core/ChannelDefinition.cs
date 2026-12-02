namespace PseudoTV.Core;

public sealed record ChannelDefinition
{
    public Guid Id { get; init; }
    public int Number { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool Enabled { get; init; } = true;
    public string? Group { get; init; }
    public Guid? LogoItemId { get; init; }
    public StationWatermark Watermark { get; init; } = new();
    public GraphicWatermark? GraphicWatermark { get; init; }
    public bool ShowInGuide { get; init; } = true;
    public LiveSubtitleSettings? Subtitles { get; init; }
    public ChannelExportRules? ExportRules { get; init; }
    public string? AutoKey { get; init; }
    public MediaFilter Sources { get; init; } = new();
    public ChannelRules Rules { get; init; } = new();
    public ScheduleBlock[] Blocks { get; init; } = [];
}

public enum WatermarkPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public sealed record StationWatermark
{
    public bool Enabled { get; init; }
    public WatermarkPosition Position { get; init; } = WatermarkPosition.TopRight;
    public int OpacityPercent { get; init; } = 70;
    public int SizePercent { get; init; } = 10;
}

public enum GraphicWatermarkPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Center
}

public sealed record GraphicWatermark
{
    public bool Enabled { get; init; }
    public Guid? UploadId { get; init; }
    public bool UseChannelArtwork { get; init; }
    public GraphicWatermarkPosition Position { get; init; } = GraphicWatermarkPosition.TopRight;
    public int OpacityPercent { get; init; } = 75;
    public int SizePercent { get; init; } = 18;
    public int HorizontalMarginPercent { get; init; } = 3;
    public int VerticalMarginPercent { get; init; } = 3;
    public bool SuppressFillers { get; init; }
}

public sealed record ChannelExportRules
{
    public string[] HiddenGroups { get; init; } = [];
    public int? PlaylistStartNumber { get; init; }
    public string? Label { get; init; }
}

public enum PlaybackOrder
{
    Sequential,
    Shuffle,
    Random,
    EpisodeOrder,
    InterleavedSeries,
    PremiereDate,
    RecentlyAdded
}

public sealed record ChannelRules
{
    public PlaybackOrder? Order { get; init; }
    public MediaFilter? Filter { get; init; }
    public int? MinimumRepeatMinutes { get; init; }
    public bool? Repeat { get; init; }
    public int? PadToMinutes { get; init; }
    public int? SeriesRunLimit { get; init; }
    public int? RecentFirstDays { get; init; }
    public GenreWeight? GenreWeight { get; init; }
    public FillerSettings? Fillers { get; init; }

    public ChannelRules Inherit(ChannelRules defaults) => this with
    {
        Order = Order ?? defaults.Order,
        Filter = Filter ?? defaults.Filter,
        MinimumRepeatMinutes = MinimumRepeatMinutes ?? defaults.MinimumRepeatMinutes,
        Repeat = Repeat ?? defaults.Repeat,
        PadToMinutes = PadToMinutes ?? defaults.PadToMinutes,
        SeriesRunLimit = SeriesRunLimit ?? defaults.SeriesRunLimit,
        RecentFirstDays = RecentFirstDays ?? defaults.RecentFirstDays,
        GenreWeight = GenreWeight ?? defaults.GenreWeight,
        Fillers = Fillers ?? defaults.Fillers
    };
}

public sealed record GenreWeight(string Keyword, int Multiplier = 1);

public enum Holiday
{
    NewYearsDay,
    ValentinesDay,
    IndependenceDay,
    Halloween,
    Thanksgiving,
    ChristmasEve,
    ChristmasDay,
    NewYearsEve,
    Easter
}

public sealed record ScheduleBlock
{
    public Guid Id { get; init; }
    public int Priority { get; init; }
    public TimeOnly StartTime { get; init; }
    public TimeOnly EndTime { get; init; }
    public DayOfWeek[] Days { get; init; } = [];
    public DateOnly? FirstDate { get; init; }
    public DateOnly? LastDate { get; init; }
    public int? Month { get; init; }
    public int? DayOfMonth { get; init; }
    public Holiday? Holiday { get; init; }
    public bool FixedBoundaries { get; init; }
    public bool CommercialBlock { get; init; }
    public MediaFilter? Sources { get; init; }
    public ChannelRules Rules { get; init; } = new();
}

public sealed record FillerSettings
{
    public FillerPool[] Pools { get; init; } = [];
    public int? MidRollAfterMinutes { get; init; }
}

public enum FillerPosition
{
    PreRoll,
    PostRoll,
    MidRoll,
    Padding
}

public sealed record FillerPool
{
    public MediaFilter Sources { get; init; } = new();
    public FillerPosition Position { get; init; }
    public string[] ProgrammeGenres { get; init; } = [];
    public int EveryNthProgramme { get; init; } = 1;
    public int MaximumSeconds { get; init; } = 120;
    public int MinimumRepeatMinutes { get; init; }
}

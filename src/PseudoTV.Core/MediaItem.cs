namespace PseudoTV.Core;

public enum MediaKind
{
    Movie,
    Episode,
    MusicVideo,
    Audio,
    Video
}

public sealed record MediaItem
{
    public Guid Id { get; init; }
    public Guid LibraryId { get; init; }
    public MediaKind Kind { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? OriginalTitle { get; init; }
    public string? Description { get; init; }
    public TimeSpan Duration { get; init; }
    public Guid? SeriesId { get; init; }
    public Guid? SeasonId { get; init; }
    public string? SeriesTitle { get; init; }
    public int? SeasonNumber { get; init; }
    public int? EpisodeNumber { get; init; }
    public int? Year { get; init; }
    public string? Rating { get; init; }
    public DateTimeOffset? PremiereDate { get; init; }
    public DateTimeOffset? DateAdded { get; init; }
    public Guid? ArtworkItemId { get; init; }
    public string[] Genres { get; init; } = [];
    public string[] Tags { get; init; } = [];
    public string[] Studios { get; init; } = [];
    public string[] Networks { get; init; } = [];
    public MediaAffiliation[] Affiliations { get; init; } = [];
    public Dictionary<string, string> ProviderIds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SeriesProviderIds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string[] Languages { get; init; } = [];
    public Guid[] AncestorIds { get; init; } = [];
    public Guid[] CollectionIds { get; init; } = [];
    public Guid[] PlaylistIds { get; init; } = [];
}

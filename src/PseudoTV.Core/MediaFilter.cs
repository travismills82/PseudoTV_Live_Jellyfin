namespace PseudoTV.Core;

public sealed record MediaFilter
{
    public Guid[] ItemIds { get; init; } = [];
    public Guid[] LibraryIds { get; init; } = [];
    public Guid[] RequiredLibraryIds { get; init; } = [];
    public Guid[] ExcludeLibraryIds { get; init; } = [];
    public Guid[] FolderIds { get; init; } = [];
    public Guid[] CollectionIds { get; init; } = [];
    public Guid[] PlaylistIds { get; init; } = [];
    public Guid[] SeriesIds { get; init; } = [];
    public Guid[] SeasonIds { get; init; } = [];
    public MediaKind[] Kinds { get; init; } = [];
    public string[] IncludeGenres { get; init; } = [];
    public string[] ExcludeGenres { get; init; } = [];
    public string[] Tags { get; init; } = [];
    public string[] Studios { get; init; } = [];
    public string[] Networks { get; init; } = [];
    public MediaAffiliationFilter[] Affiliations { get; init; } = [];
    public MediaAffiliationFilter[] ExcludedAffiliations { get; init; } = [];
    public string[] Languages { get; init; } = [];
    public string[] Ratings { get; init; } = [];
    public int? MinimumYear { get; init; }
    public int? MaximumYear { get; init; }
    public int? MinimumSeconds { get; init; }
    public int? MaximumSeconds { get; init; }
    public int? AddedWithinDays { get; init; }

    public bool HasExplicitSources =>
        ItemIds?.Length > 0 || LibraryIds?.Length > 0 || FolderIds?.Length > 0 || CollectionIds?.Length > 0 ||
        PlaylistIds?.Length > 0 || SeriesIds?.Length > 0 || SeasonIds?.Length > 0;

    internal bool IsPlainLibrarySource =>
        LibraryIds.Length == 1 && ItemIds.Length == 0 && RequiredLibraryIds.Length == 0 &&
        ExcludeLibraryIds.Length == 0 && FolderIds.Length == 0 && CollectionIds.Length == 0 &&
        PlaylistIds.Length == 0 && SeriesIds.Length == 0 && SeasonIds.Length == 0 &&
        Kinds.Length == 0 && IncludeGenres.Length == 0 && ExcludeGenres.Length == 0 &&
        Tags.Length == 0 && Studios.Length == 0 && Networks.Length == 0 && Affiliations.Length == 0 &&
        ExcludedAffiliations.Length == 0 && Languages.Length == 0 && Ratings.Length == 0 &&
        MinimumYear is null && MaximumYear is null && MinimumSeconds is null && MaximumSeconds is null && AddedWithinDays is null;

    public IEnumerable<MediaItem> Select(IEnumerable<MediaItem> library, DateTimeOffset now) =>
        library.Where(Compile(now));

    internal Func<MediaItem, bool> Compile(DateTimeOffset now)
    {
        var itemIds = ItemIds.ToHashSet();
        var libraries = LibraryIds.ToHashSet();
        var requiredLibraries = RequiredLibraryIds.ToHashSet();
        var excludedLibraries = ExcludeLibraryIds.ToHashSet();
        var folders = FolderIds.ToHashSet();
        var collections = CollectionIds.ToHashSet();
        var playlists = PlaylistIds.ToHashSet();
        var series = SeriesIds.ToHashSet();
        var seasons = SeasonIds.ToHashSet();
        var kinds = Kinds.ToHashSet();
        var includeGenres = Values(IncludeGenres);
        var excludeGenres = Values(ExcludeGenres);
        var tags = Values(Tags);
        var studios = Values(Studios);
        var networks = Values(Networks);
        var affiliations = Affiliations.Select(filter => MediaAffiliations.Compile(filter, now)).ToArray();
        var excludedAffiliations = ExcludedAffiliations.Select(filter => MediaAffiliations.Compile(filter, now)).ToArray();
        var languages = Values(Languages);
        var ratings = Values(Ratings);
        var earliestAdded = AddedWithinDays is int age ? now.AddDays(-age) : (DateTimeOffset?)null;

        return item =>
            IsPlayable(item) &&
            (!HasExplicitSources || itemIds.Contains(item.Id) || libraries.Contains(item.LibraryId) ||
             item.AncestorIds.Any(folders.Contains) || item.CollectionIds.Any(collections.Contains) ||
             item.PlaylistIds.Any(playlists.Contains) || (item.SeriesId is Guid seriesId && series.Contains(seriesId)) ||
             (item.SeasonId is Guid seasonId && seasons.Contains(seasonId))) &&
            !excludedLibraries.Contains(item.LibraryId) &&
            (requiredLibraries.Count == 0 || requiredLibraries.Contains(item.LibraryId)) &&
            (kinds.Count == 0 || kinds.Contains(item.Kind)) &&
            MatchAny(includeGenres, item.Genres) &&
            !item.Genres.Any(excludeGenres.Contains) &&
            MatchAny(tags, item.Tags) &&
            MatchAny(studios, item.Studios) &&
            MatchAny(networks, item.Networks) &&
            (affiliations.Length == 0 || item.Affiliations.Any(affiliation =>
                MediaAffiliations.FitsMediaKind(item.Kind, affiliation) &&
                affiliations.Any(matches => matches(affiliation)) && !excludedAffiliations.Any(matches => matches(affiliation)))) &&
            MatchAny(languages, item.Languages) &&
            (ratings.Count == 0 || (item.Rating is not null && ratings.Contains(item.Rating))) &&
            (MinimumYear is null || item.Year >= MinimumYear) &&
            (MaximumYear is null || item.Year <= MaximumYear) &&
            (MinimumSeconds is null || item.Duration.TotalSeconds >= MinimumSeconds) &&
            (MaximumSeconds is null || item.Duration.TotalSeconds <= MaximumSeconds) &&
            (earliestAdded is null || (item.DateAdded >= earliestAdded && item.DateAdded <= now));
    }

    internal static bool IsPlayable(MediaItem item) =>
        item.Id != Guid.Empty && item.Duration >= TimeSpan.FromSeconds(1) && item.Duration <= TimeSpan.FromDays(1);

    private static HashSet<string> Values(string[] values) => values.ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool MatchAny(HashSet<string> filter, string[] values) =>
        filter.Count == 0 || values.Any(filter.Contains);
}

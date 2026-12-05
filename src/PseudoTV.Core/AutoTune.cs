using System.Text;
using System.Text.Json.Serialization;

namespace PseudoTV.Core;

public enum AutoTuneCategory
{
    Overview,
    RecentlyAdded,
    Genres,
    Mixed,
    Networks,
    Studios,
    Seasonal,
    Decades,
    Series,
    Collections,
    Playlists,
    StreamingTelevision,
    StreamingMovies,
    MovieNetworks,
    International,
    Distributors,
    Availability,
    HistoricalNetworks,
    Directories
}

public sealed record AutoTuneOptions
{
    public int MinimumItems { get; init; } = 3;
    public int MinimumMinutes { get; init; } = 60;
    public int MaximumChannels { get; init; } = 250;
    public int StartingNumber { get; init; } = 1;
    public int NumberStep { get; init; } = 1;
    public int RecentDays { get; init; } = 30;
    public Guid[] IncludedLibraries { get; init; } = [];
    public Guid[] ExcludedLibraries { get; init; } = [];
    public MediaKind[] IncludedKinds { get; init; } = [];
    public AutoTuneCategory[] IncludedCategories { get; init; } = Enum.GetValues<AutoTuneCategory>()
        .Where(category => category is not (AutoTuneCategory.Distributors or AutoTuneCategory.Availability or AutoTuneCategory.HistoricalNetworks)).ToArray();
    public bool SkipDuplicateLineups { get; init; } = true;
    public MediaAffiliationThreshold[] AffiliationThresholds { get; init; } = [];
    public MediaAffiliationFilter[] ExcludedAffiliations { get; init; } = [];
    public MediaAffiliationAlias[] AffiliationAliases { get; init; } = [];
    public string AvailabilityCountryCode { get; init; } = "US";
    public string HomeCountryCode { get; init; } = "US";
    public int AvailabilityMaximumAgeDays { get; init; } = 30;
    public string[] ExcludedGenres { get; init; } = [];
    public string NamePrefix { get; init; } = string.Empty;
    public string NameSuffix { get; init; } = string.Empty;
    public bool SelectArtwork { get; init; } = true;
    public IReadOnlyDictionary<Guid, string> SourceNames { get; init; } = new Dictionary<Guid, string>();
    [JsonIgnore]
    public IReadOnlyDictionary<Guid, string> DirectoryNames { get; init; } = new Dictionary<Guid, string>();
}

public sealed record AutoTuneDecision(string Name, string Disposition, int? Number = null, string? Reason = null,
    int? MediaCount = null, int? RuntimeMinutes = null, AutoTuneCategory? Category = null);

public sealed record AutoTuneProposal(ChannelDefinition[] Channels, IReadOnlyList<AutoTuneDecision> Decisions, bool HasMoreDecisions);

public static class AutoTune
{
    private const int MaximumPreviewDecisions = 500;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public static IEnumerable<ChannelDefinition> ActiveChannels(IEnumerable<ChannelDefinition> channels, int maximumAutomaticChannels)
    {
        var automatic = 0;
        foreach (var channel in channels.Where(channel => channel.Enabled).OrderBy(channel => channel.Number))
        {
            if (channel.AutoKey is null || automatic++ < maximumAutomaticChannels)
            {
                yield return channel;
            }
        }
    }

    public static ChannelDefinition[] Generate(
        IReadOnlyList<MediaItem> library,
        AutoTuneOptions options,
        IReadOnlyList<ChannelDefinition> existing,
        DateTimeOffset now,
        ChannelRules? defaults = null) =>
        GenerateCore(library, options, existing, now, defaults, false).Channels;

    public static AutoTuneProposal Preview(
        IReadOnlyList<MediaItem> library,
        AutoTuneOptions options,
        IReadOnlyList<ChannelDefinition> existing,
        DateTimeOffset now,
        ChannelRules? defaults = null) =>
        GenerateCore(library, options, existing, now, defaults, true);

    private static AutoTuneProposal GenerateCore(IReadOnlyList<MediaItem> library, AutoTuneOptions options,
        IReadOnlyList<ChannelDefinition> existing, DateTimeOffset now, ChannelRules? defaults, bool preview)
    {
        var errors = ConfigurationValidation.Validate(options);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(options));
        }

        var eligibleSlots = Math.Min(options.MaximumChannels - existing.Count(channel => channel.AutoKey is not null),
            ConfigurationValidation.MaximumTotalChannels - existing.Count);
        if (!preview && (eligibleSlots <= 0 || options.IncludedCategories.Length == 0))
        {
            return new(existing.OrderBy(channel => channel.Number).ToArray(), [], false);
        }

        var selection = new MediaFilter
        {
            RequiredLibraryIds = options.IncludedLibraries,
            ExcludeLibraryIds = options.ExcludedLibraries,
            Kinds = options.IncludedKinds,
            ExcludeGenres = options.ExcludedGenres
        };
        var selected = selection.Select(library, now);
        var eligible = (defaults?.Filter?.Select(selected, now) ?? selected)
            .DistinctBy(item => item.Id).OrderBy(item => item.Id).ToArray();
        var result = new List<ChannelDefinition>(existing);
        var knownIds = existing.Select(channel => channel.Id).ToHashSet();
        var knownKeys = existing.Select(channel => channel.AutoKey).OfType<string>().ToHashSet(Names);
        var legacyAffiliations = existing.Where(channel => channel.AutoKey is { } legacyKey &&
                (legacyKey.StartsWith("tv/network/", StringComparison.OrdinalIgnoreCase) ||
                 legacyKey.StartsWith("movie/studio/", StringComparison.OrdinalIgnoreCase)))
            .ToLookup(channel => channel.AutoKey!, Names);
        var occupiedNumbers = existing.Select(channel => channel.Number).ToHashSet();
        var nextNumber = options.StartingNumber;
        var additions = new List<AutoTuneDecision>();
        var skipped = new List<AutoTuneDecision>();
        var skippedMore = false;
        ProgrammingPools? pools = null;
        SchedulingLibrary? legacyLibrary = null;
        var thresholds = options.AffiliationThresholds.ToDictionary(threshold => threshold.Kind);
        foreach (var candidate in Candidates(eligible, options, now))
        {
            if ((eligibleSlots <= 0 || nextNumber > ConfigurationValidation.MaximumChannelNumber) && !preview)
            {
                break;
            }

            var id = StableIdentity.ForChannel(candidate.Key);
            if (knownKeys.Contains(candidate.Key) || knownIds.Contains(id))
            {
                continue;
            }

            var threshold = candidate.Filter.Affiliations.Length == 0
                ? null
                : thresholds.GetValueOrDefault(candidate.Filter.Affiliations[0].Kind);
            var minimumItems = threshold?.MinimumItems ?? options.MinimumItems;
            var minimumMinutes = threshold?.MinimumMinutes ?? options.MinimumMinutes;
            var runtime = candidate.Items.Sum(item => item.Duration.TotalMinutes);
            if (candidate.Items.Length < minimumItems || runtime < minimumMinutes)
            {
                ReportSkipped(candidate, runtime, "The source does not meet the media thresholds.");
                continue;
            }

            var legacy = candidate.LegacyKeys is { Length: > 0 } legacyKeys
                ? legacyKeys.SelectMany(key => legacyAffiliations[key]).DistinctBy(channel => channel.Id).ToArray()
                : [];
            if (options.SkipDuplicateLineups && legacy.Length > 0 &&
                DuplicateLegacyPool(legacy, candidate, defaults, legacyLibrary ??= new SchedulingLibrary(library), now))
            {
                ReportSkipped(candidate, runtime, "An existing legacy channel has the same media and playback order.");
                continue;
            }

            if (eligibleSlots <= 0)
            {
                ReportSkipped(candidate, runtime, "The automatic channel limit has been reached.");
                if (skippedMore)
                {
                    break;
                }

                continue;
            }

            while (nextNumber <= ConfigurationValidation.MaximumChannelNumber && occupiedNumbers.Contains(nextNumber))
            {
                nextNumber += options.NumberStep;
            }

            if (nextNumber > ConfigurationValidation.MaximumChannelNumber)
            {
                ReportSkipped(candidate, runtime, "No channel numbers are available.");
                if (skippedMore)
                {
                    break;
                }

                continue;
            }

            if (options.SkipDuplicateLineups && IsComparableSource(candidate.Key))
            {
                pools ??= new ProgrammingPools(library, existing, defaults, now, options.MinimumItems);
                if (!pools.TryAdd(candidate.Items, candidate.Order))
                {
                    ReportSkipped(candidate, runtime, "Another channel has the same media and playback order.");
                    continue;
                }
            }

            var name = ChannelLabel(candidate.Name, options);
            if (legacy.Any(channel => Names.Equals(channel.Name, name)))
            {
                name = ChannelLabel(candidate.Name + (candidate.Category == AutoTuneCategory.Studios ? " Studio" : " Network"), options);
            }

            result.Add(new ChannelDefinition
            {
                Id = id,
                Number = nextNumber,
                Name = name,
                Group = candidate.Group,
                AutoKey = candidate.Key,
                LogoItemId = options.SelectArtwork ? SourceLogo(candidate.Filter) : null,
                Sources = candidate.Filter with
                {
                    RequiredLibraryIds = selection.RequiredLibraryIds,
                    ExcludeLibraryIds = selection.ExcludeLibraryIds,
                    ExcludeGenres = selection.ExcludeGenres,
                    Kinds = candidate.Filter.Kinds.Length == 0 ? selection.Kinds : candidate.Filter.Kinds
                },
                Rules = new ChannelRules { Order = candidate.Order }
            });
            if (preview)
            {
                additions.Add(new(result[^1].Name, "Create", nextNumber, MediaCount: candidate.Items.Length,
                    RuntimeMinutes: (int)runtime, Category: candidate.Category));
            }
            occupiedNumbers.Add(nextNumber);
            knownIds.Add(id);
            knownKeys.Add(candidate.Key);
            eligibleSlots--;
        }

        var channels = result.OrderBy(channel => channel.Number).ToArray();
        if (!preview)
        {
            return new(channels, [], false);
        }

        var decisions = additions
            .Concat(existing.OrderBy(channel => channel.Number)
                .Select(channel => new AutoTuneDecision(channel.Name, "Keep", channel.Number, "An existing channel is preserved.")))
            .Concat(skipped).Take(MaximumPreviewDecisions).ToArray();
        return new(channels, decisions, skippedMore || additions.Count + existing.Count + skipped.Count > decisions.Length);

        void ReportSkipped(Candidate candidate, double runtime, string reason)
        {
            if (preview && skipped.Count < MaximumPreviewDecisions)
            {
                skipped.Add(new(candidate.Name, "Skip", Reason: reason, MediaCount: candidate.Items.Length,
                    RuntimeMinutes: (int)runtime, Category: candidate.Category));
            }
            else if (preview)
            {
                skippedMore = true;
            }
        }
    }

    private static string ChannelLabel(string name, AutoTuneOptions options)
    {
        var label = options.NamePrefix + name + options.NameSuffix;
        return label.Length <= ConfigurationValidation.MaximumLabelLength
            ? label
            : string.Concat(label.AsSpan(0, ConfigurationValidation.MaximumLabelLength - 1), "…");
    }

    private static bool DuplicateLegacyPool(IEnumerable<ChannelDefinition> channels, Candidate candidate, ChannelRules? defaults,
        SchedulingLibrary library, DateTimeOffset now)
    {
        var candidateIds = candidate.Items.Select(item => item.Id).ToHashSet();
        foreach (var channel in channels)
        {
            if (!channel.Enabled || channel.Blocks.Length != 0 || channel.Rules with { Order = null } != new ChannelRules())
            {
                continue;
            }

            var rules = channel.Rules.Inherit(defaults ?? new ChannelRules());
            if ((rules.Order ?? PlaybackOrder.Shuffle) == candidate.Order &&
                candidateIds.SetEquals(library.Order(channel.Sources, rules, [], now).Select(item => item.Id)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<Candidate> Candidates(MediaItem[] library, AutoTuneOptions options, DateTimeOffset now)
    {
        var categories = options.IncludedCategories.ToHashSet();
        var movies = library.Where(item => item.Kind == MediaKind.Movie).ToArray();
        var television = library.Where(item => item.Kind == MediaKind.Episode).ToArray();
        var affiliations = AffiliationCandidates(library, categories, options, now).ToArray();
        foreach (var candidate in affiliations.Where(IsTelevisionNetwork)
                     .OrderBy(candidate => candidate.Category switch
                     {
                         AutoTuneCategory.Networks or AutoTuneCategory.International => 0,
                         AutoTuneCategory.StreamingTelevision => 1,
                         _ => 2
                     }))
        {
            yield return candidate;
        }

        if (categories.Contains(AutoTuneCategory.Genres))
        {
            foreach (var candidate in MetadataGroups(movies, item => item.Genres, "movie/genre", "Movies", MediaKind.Movie,
                         value => GenreName(value, "Movies"), (filter, value) => filter with { IncludeGenres = [value] }))
            {
                yield return candidate;
            }

            foreach (var candidate in MetadataGroups(television, item => item.Genres, "tv/genre", "Television", MediaKind.Episode,
                         value => GenreName(value, "Television"), (filter, value) => filter with { IncludeGenres = [value] }))
            {
                yield return candidate;
            }

            var audio = library.Where(item => item.Kind == MediaKind.Audio).ToArray();
            foreach (var candidate in MetadataGroups(audio, item => item.Genres, "audio/genre", "Music", MediaKind.Audio,
                         value => value + " Music", (filter, value) => filter with { IncludeGenres = [value] }))
            {
                yield return candidate;
            }
        }

        if (categories.Contains(AutoTuneCategory.Mixed) && movies.Length > 0 && television.Length > 0)
        {
            MediaKind[] mixedKinds = [MediaKind.Movie, MediaKind.Episode];
            var mixedItems = movies.Concat(television).ToArray();
            foreach (var bucket in mixedItems.SelectMany(item => item.Genres.Distinct(Names)
                         .Where(ValidMetadataValue).Select(genre => (Genre: genre, Item: item)))
                         .GroupBy(pair => pair.Genre, Names).OrderBy(bucket => bucket.Key, Names))
            {
                var channelItems = bucket.Select(pair => pair.Item).ToArray();
                if (channelItems.All(item => item.Kind == channelItems[0].Kind))
                {
                    continue;
                }

                yield return new Candidate("mixed/genre/" + Key(bucket.Key), bucket.Key + " Movies and Television",
                    "Mixed", new MediaFilter { Kinds = mixedKinds, IncludeGenres = [bucket.Key] },
                    channelItems, PlaybackOrder.Shuffle, AutoTuneCategory.Genres);
            }
        }

        if (categories.Contains(AutoTuneCategory.Playlists))
        {
            foreach (var candidate in SourceGroups(library, item => item.PlaylistIds, options.SourceNames, "playlist", "Playlists",
                         AutoTuneCategory.Playlists, id => new MediaFilter { PlaylistIds = [id] }))
            {
                yield return candidate;
            }
        }

        if (categories.Contains(AutoTuneCategory.Directories) && options.DirectoryNames.Count > 0)
        {
            foreach (var candidate in SourceGroups(library, item => item.AncestorIds, options.DirectoryNames,
                         "directory", "Directories", AutoTuneCategory.Directories, id => new MediaFilter { FolderIds = [id] }))
            {
                yield return candidate;
            }
        }

        if (categories.Contains(AutoTuneCategory.Overview))
        {
            yield return All("movie/all", "All Movies", "Movies", MediaKind.Movie, movies);
            yield return All("tv/all", "All Television", "Television", MediaKind.Episode, television);
            yield return All("music-video/all", "Music Videos", "Music", MediaKind.MusicVideo,
                library.Where(item => item.Kind == MediaKind.MusicVideo).ToArray());
            yield return All("audio/all", "Music", "Music", MediaKind.Audio,
                library.Where(item => item.Kind == MediaKind.Audio).ToArray());
            yield return All("video/all", "Videos", "Videos", MediaKind.Video,
                library.Where(item => item.Kind == MediaKind.Video).ToArray());
            yield return Classic("movie/classic", "Classic Movies", "Movies", MediaKind.Movie, movies);
            yield return Classic("tv/classic", "Classic Television", "Television", MediaKind.Episode, television);
        }

        if (categories.Contains(AutoTuneCategory.RecentlyAdded))
        {
            yield return Recent("movie/recent", "Recently Added Movies", "Movies", MediaKind.Movie, movies, options.RecentDays, now);
            yield return Recent("tv/recent", "Recently Added Television", "Television", MediaKind.Episode, television, options.RecentDays, now);
        }

        if (categories.Contains(AutoTuneCategory.Mixed) && movies.Length > 0 && television.Length > 0)
        {
            yield return new Candidate("mixed/all", "Movies and Television", "Mixed",
                new MediaFilter { Kinds = [MediaKind.Movie, MediaKind.Episode] }, movies.Concat(television).ToArray(),
                PlaybackOrder.Shuffle, AutoTuneCategory.Mixed);
        }

        foreach (var candidate in affiliations.Where(candidate => !IsTelevisionNetwork(candidate)))
        {
            yield return candidate;
        }

        if (categories.Contains(AutoTuneCategory.Seasonal))
        {
            foreach (var genre in new[] { "Christmas", "Holiday", "Halloween", "Seasonal", "Thanksgiving", "Easter" })
            {
                var name = genre == "Seasonal" ? "Seasonal Movies" : genre + " Programming";
                yield return new Candidate("movie/season/" + Key(genre), name, "Seasonal",
                    new MediaFilter { Kinds = [MediaKind.Movie], IncludeGenres = [genre] },
                    movies.Where(item => item.Genres.Contains(genre, Names)).ToArray(), PlaybackOrder.Shuffle);
                yield return new Candidate("movie/season-tag/" + Key(genre), name + " (Tagged)", "Seasonal",
                    new MediaFilter { Kinds = [MediaKind.Movie], Tags = [genre] },
                    movies.Where(item => item.Tags.Contains(genre, Names)).ToArray(), PlaybackOrder.Shuffle);
            }
        }

        if (categories.Contains(AutoTuneCategory.Decades))
        {
            foreach (var decade in movies.Where(item => item.Year is >= 1800 and <= 2200)
                         .GroupBy(item => item.Year!.Value / 10 * 10).OrderBy(group => group.Key))
            {
                yield return new Candidate("movie/decade/" + decade.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FormattableString.Invariant($"{decade.Key}s Movies"), "Decades",
                    new MediaFilter { Kinds = [MediaKind.Movie], MinimumYear = decade.Key, MaximumYear = decade.Key + 9 },
                    decade.ToArray(), PlaybackOrder.Shuffle);
            }
        }

        if (categories.Contains(AutoTuneCategory.Series))
        {
            foreach (var series in television.Where(item => item.SeriesId.HasValue)
                         .GroupBy(item => item.SeriesId!.Value)
                         .Select(group => (Id: group.Key, Name: group.Select(item => item.SeriesTitle)
                             .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)), Items: group.ToArray()))
                         .Where(group => group.Name is not null)
                         .OrderBy(group => group.Name, Names).ThenBy(group => group.Id))
            {
                yield return new Candidate("tv/series/" + series.Id.ToString("N"), series.Name!, "Series",
                    new MediaFilter { Kinds = [MediaKind.Episode], SeriesIds = [series.Id] },
                    series.Items, PlaybackOrder.EpisodeOrder);
            }
        }

        if (categories.Contains(AutoTuneCategory.Collections))
        {
            foreach (var candidate in SourceGroups(library, item => item.CollectionIds, options.SourceNames, "collection", "Collections",
                         AutoTuneCategory.Collections, id => new MediaFilter { CollectionIds = [id] }))
            {
                yield return candidate;
            }
        }
    }

    private static bool IsTelevisionNetwork(Candidate candidate) =>
        candidate.Filter.Kinds is [MediaKind.Episode] &&
        candidate.Category is AutoTuneCategory.Networks or AutoTuneCategory.International
            or AutoTuneCategory.StreamingTelevision or AutoTuneCategory.HistoricalNetworks;

    private static IEnumerable<Candidate> AffiliationCandidates(MediaItem[] library, HashSet<AutoTuneCategory> categories,
        AutoTuneOptions options, DateTimeOffset now)
    {
        if (!categories.Overlaps([AutoTuneCategory.Networks, AutoTuneCategory.StreamingTelevision, AutoTuneCategory.StreamingMovies,
            AutoTuneCategory.Studios, AutoTuneCategory.MovieNetworks, AutoTuneCategory.International,
            AutoTuneCategory.Distributors, AutoTuneCategory.Availability, AutoTuneCategory.HistoricalNetworks]))
        {
            yield break;
        }

        var excludes = options.ExcludedAffiliations.Select(filter => MediaAffiliations.Compile(filter, now)).ToArray();
        var groups = new Dictionary<(MediaAffiliationKind Kind, string Identity, MediaKind? Media, string? Country), AffiliationBucket>();
        var availabilityCutoff = now.AddDays(-options.AvailabilityMaximumAgeDays);
        foreach (var item in library)
        {
            if (item.Kind is not (MediaKind.Movie or MediaKind.Episode))
            {
                continue;
            }

            foreach (var affiliation in item.Affiliations)
            {
                if (!MediaAffiliations.IsVerified(affiliation) || !MediaAffiliations.FitsMediaKind(item.Kind, affiliation))
                {
                    continue;
                }

                var country = affiliation.CountryCode?.ToUpperInvariant();
                var international = country is not null && !Names.Equals(country, options.HomeCountryCode);
                var category = affiliation.Kind switch
                {
                    MediaAffiliationKind.OriginalNetwork when item.Kind == MediaKind.Episode =>
                        international ? AutoTuneCategory.International : AutoTuneCategory.Networks,
                    MediaAffiliationKind.OriginalMovieNetwork when item.Kind == MediaKind.Movie =>
                        international ? AutoTuneCategory.International : AutoTuneCategory.MovieNetworks,
                    MediaAffiliationKind.OriginalStreamingService when item.Kind == MediaKind.Episode => AutoTuneCategory.StreamingTelevision,
                    MediaAffiliationKind.OriginalStreamingService => AutoTuneCategory.StreamingMovies,
                    MediaAffiliationKind.ProductionStudio => AutoTuneCategory.Studios,
                    MediaAffiliationKind.Distributor when item.Kind == MediaKind.Movie && affiliation.IsStreamingOutlet &&
                        categories.Contains(AutoTuneCategory.StreamingMovies) => AutoTuneCategory.StreamingMovies,
                    MediaAffiliationKind.Distributor => AutoTuneCategory.Distributors,
                    MediaAffiliationKind.HistoricalNetwork when item.Kind == MediaKind.Episode => AutoTuneCategory.HistoricalNetworks,
                    MediaAffiliationKind.CurrentAvailability when Names.Equals(country, options.AvailabilityCountryCode)
                        && affiliation.ObservedAt >= availabilityCutoff && affiliation.ObservedAt <= now => AutoTuneCategory.Availability,
                    _ => (AutoTuneCategory?)null
                };
                if (category is not { } included || !categories.Contains(included))
                {
                    continue;
                }

                var canonical = MediaAffiliations.ApplyAlias(affiliation, options.AffiliationAliases);
                if (included == AutoTuneCategory.StreamingMovies && canonical.Kind == MediaAffiliationKind.Distributor)
                {
                    // The two roles share a station, while the original provider claim remains a distributor credit.
                    var streaming = MediaAffiliations.ApplyAlias(canonical with { Kind = MediaAffiliationKind.OriginalStreamingService },
                        options.AffiliationAliases);
                    canonical = streaming with { Kind = MediaAffiliationKind.Distributor };
                }

                if (excludes.Any(exclude => exclude(affiliation) || exclude(canonical)))
                {
                    continue;
                }

                var entity = MediaAffiliations.Identity(canonical);
                var media = included is AutoTuneCategory.StreamingMovies or AutoTuneCategory.StreamingTelevision ? item.Kind : (MediaKind?)null;
                // Availability is always territorial. Country disambiguates same-named network entities without provider IDs.
                var region = IsRegionalRelationship(affiliation.Kind) ? country : null;
                var stationKind = included == AutoTuneCategory.StreamingMovies ? MediaAffiliationKind.OriginalStreamingService : affiliation.Kind;
                var key = (stationKind, entity, media, region);
                if (!groups.TryGetValue(key, out var bucket))
                {
                    bucket = new AffiliationBucket(included, canonical.Name);
                    groups.Add(key, bucket);
                }

                bucket.Items.TryAdd(item.Id, item);
                bucket.HasStreamingDistribution |= included == AutoTuneCategory.StreamingMovies && affiliation.Kind == MediaAffiliationKind.Distributor;
                if (MediaAffiliations.ValidLabel(canonical.SourceName, ConfigurationValidation.MaximumLabelLength))
                {
                    bucket.SourceNames.Add(canonical.SourceName!);
                }
                if (!Names.Equals(entity, MediaAffiliations.Identity(affiliation)))
                {
                    bucket.AddAlias(affiliation);
                }
            }
        }

        foreach (var group in groups.OrderBy(entry => entry.Value.Category).ThenBy(entry => entry.Value.Name, Names)
                     .ThenBy(entry => entry.Key.Identity, Names).ThenBy(entry => entry.Key.Country, Names))
        {
            var (kind, identity, media, country) = group.Key;
            var bucket = group.Value;
            if (bucket.Category == AutoTuneCategory.Distributors &&
                groups.TryGetValue((MediaAffiliationKind.OriginalStreamingService, identity, MediaKind.Movie, null), out var streaming) &&
                streaming.HasStreamingDistribution)
            {
                continue;
            }

            var items = bucket.Items.Values.ToArray();
            MediaKind[] kinds = media is { } explicitKind ? [explicitKind] : kind switch
            {
                MediaAffiliationKind.OriginalNetwork or MediaAffiliationKind.HistoricalNetwork => [MediaKind.Episode],
                MediaAffiliationKind.OriginalMovieNetwork => [MediaKind.Movie],
                _ => [MediaKind.Movie, MediaKind.Episode]
            };
            var (name, label) = bucket.Category switch
            {
                AutoTuneCategory.StreamingTelevision => (bucket.Name + " TV", "Streaming television"),
                AutoTuneCategory.StreamingMovies => (bucket.Name + " Movies", "Streaming movies"),
                AutoTuneCategory.Studios => (bucket.Name, "Production studios"),
                AutoTuneCategory.MovieNetworks => (bucket.Name + " Movies", "Original movie networks"),
                AutoTuneCategory.International => (bucket.Name + (country is null ? string.Empty : " (" + country + ")"), "International networks"),
                AutoTuneCategory.Distributors => (bucket.Name, "Distributors"),
                AutoTuneCategory.Availability => (bucket.Name + " Availability (" + country + ")", "Current availability"),
                AutoTuneCategory.HistoricalNetworks => (bucket.Name + " History", "Historical networks"),
                _ => (bucket.Name, "Original television networks")
            };
            var key = FormattableString.Invariant($"affiliation/{kind}/{media}/{country}/{identity}");
            MediaAffiliationKind[] relationships = bucket.Category == AutoTuneCategory.StreamingMovies
                ? [MediaAffiliationKind.OriginalStreamingService, MediaAffiliationKind.Distributor]
                : [kind];
            var legacyPrefix = kind switch
            {
                MediaAffiliationKind.OriginalNetwork => "tv/network/",
                MediaAffiliationKind.ProductionStudio => "movie/studio/",
                _ => null
            };
            var relationshipsByAlias = relationships.ToDictionary(relationship => relationship,
                relationship => bucket.Aliases(relationship, identity, options.AffiliationAliases));
            string[] legacyKeys = legacyPrefix is null ? [] : relationshipsByAlias[kind]
                .Select(alias => legacyPrefix + alias["name:".Length..])
                .Concat(bucket.SourceNames.Select(name => legacyPrefix + Key(name)))
                .Append(legacyPrefix + Key(bucket.Name)).Distinct(Names).ToArray();
            yield return new Candidate(key, name, label, new MediaFilter
            {
                Kinds = kinds,
                Affiliations = relationships.Select(relationship => new MediaAffiliationFilter
                {
                    Kind = relationship,
                    Identity = identity,
                    SourceIdentities = relationshipsByAlias[relationship],
                    CountryCode = country,
                    RequireNoCountry = IsRegionalRelationship(kind) && country is null,
                    RequireStreamingOutlet = bucket.Category == AutoTuneCategory.StreamingMovies &&
                        relationship == MediaAffiliationKind.Distributor,
                    MaximumAgeDays = bucket.Category == AutoTuneCategory.Availability ? options.AvailabilityMaximumAgeDays : null
                }).ToArray(),
                ExcludedAffiliations = options.ExcludedAffiliations.Where(exclude => relationships.Contains(exclude.Kind))
                    .Select(exclude => IncludeCanonicalExclusionAliases(exclude, identity, bucket.Name, relationshipsByAlias[exclude.Kind]))
                    .ToArray()
            }, items, items.All(item => item.Kind == MediaKind.Episode) ? PlaybackOrder.InterleavedSeries : PlaybackOrder.Shuffle,
                bucket.Category, legacyKeys);
        }
    }

    private static bool IsRegionalRelationship(MediaAffiliationKind kind) =>
        kind is MediaAffiliationKind.CurrentAvailability or MediaAffiliationKind.OriginalNetwork
            or MediaAffiliationKind.OriginalMovieNetwork or MediaAffiliationKind.HistoricalNetwork;

    private static MediaAffiliationFilter IncludeCanonicalExclusionAliases(MediaAffiliationFilter exclude, string identity,
        string name, string[] aliases)
    {
        var nameIdentity = MediaAffiliations.NameIdentity(name);
        if (aliases.Length == 0 || !exclude.SourceIdentities.Prepend(exclude.Identity)
                .Any(source => Names.Equals(source, identity) || Names.Equals(source, nameIdentity)))
        {
            return exclude;
        }

        return exclude with { SourceIdentities = exclude.SourceIdentities.Concat(aliases).Distinct(Names).ToArray() };
    }

    private static Candidate All(string key, string name, string group, MediaKind kind, MediaItem[] items) =>
        new(key, name, group, new MediaFilter { Kinds = [kind] }, items,
            kind == MediaKind.Episode ? PlaybackOrder.InterleavedSeries : PlaybackOrder.Shuffle);

    private static Candidate Classic(string key, string name, string group, MediaKind kind, MediaItem[] items) =>
        new(key, name, group, new MediaFilter { Kinds = [kind], MaximumYear = 1979 },
            items.Where(item => item.Year <= 1979).ToArray(), PlaybackOrder.Shuffle);

    private static Candidate Recent(string key, string name, string group, MediaKind kind, MediaItem[] items, int days,
        DateTimeOffset now) =>
        new(key, name, group, new MediaFilter { Kinds = [kind], AddedWithinDays = days },
            items.Where(item => item.DateAdded >= now.AddDays(-days) && item.DateAdded <= now).ToArray(), PlaybackOrder.RecentlyAdded);

    private static IEnumerable<Candidate> MetadataGroups(
        MediaItem[] items, Func<MediaItem, string[]> values, string category, string group, MediaKind kind,
        Func<string, string> name, Func<MediaFilter, string, MediaFilter> filter)
    {
        return items.SelectMany(item => values(item).Distinct(Names).Where(ValidMetadataValue)
                .Select(value => (Value: value, Item: item)))
            .GroupBy(pair => pair.Value, Names)
            .OrderBy(bucket => bucket.Key, Names)
            .Select(bucket => new Candidate(category + "/" + Key(bucket.Key), name(bucket.Key), group,
                filter(new MediaFilter { Kinds = [kind] }, bucket.Key), bucket.Select(pair => pair.Item).ToArray(),
                kind == MediaKind.Episode ? PlaybackOrder.InterleavedSeries : PlaybackOrder.Shuffle, AutoTuneCategory.Genres));
    }

    private static IEnumerable<Candidate> SourceGroups(
        MediaItem[] items, Func<MediaItem, Guid[]> values, IReadOnlyDictionary<Guid, string> names, string keyPrefix, string group,
        AutoTuneCategory category, Func<Guid, MediaFilter> filter)
    {
        return items.SelectMany(item => values(item).Distinct().Where(names.ContainsKey)
                .Select(id => (Id: id, Item: item)))
            .GroupBy(pair => pair.Id)
            .Where(bucket => ValidName(names[bucket.Key]))
            .OrderBy(bucket => names[bucket.Key], Names).ThenBy(bucket => bucket.Key)
            .Select(bucket => new Candidate(keyPrefix + "/" + bucket.Key.ToString("N"), names[bucket.Key], group,
                filter(bucket.Key), bucket.Select(pair => pair.Item).ToArray(), PlaybackOrder.Shuffle, category));
    }

    private static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    private static bool ValidMetadataValue(string value) => ValidName(value) && value.Length <= ConfigurationValidation.MaximumLabelLength;

    private static Guid? SourceLogo(MediaFilter filter)
    {
        var identities = filter.SeriesIds.Concat(filter.CollectionIds).Concat(filter.PlaylistIds).Take(2).ToArray();
        return identities.Length == 1 ? identities[0] : null;
    }

    private static string GenreName(string genre, string suffix) => genre.ToLowerInvariant() switch
    {
        "science fiction" or "sci-fi" => $"Science Fiction {suffix}",
        "animation" when suffix == "Movies" => "Animated Movies",
        "animation" => "Cartoons",
        "documentary" => "Documentaries",
        _ => $"{genre} {suffix}"
    };

    private static string Key(string value) => value.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();

    // Calendar windows and dedicated sources can deliberately agree today while retaining distinct programming criteria.
    private static bool IsComparableSource(string key) =>
        key.EndsWith("/all", StringComparison.Ordinal) ||
        key.StartsWith("movie/genre/", StringComparison.Ordinal) ||
        key.StartsWith("tv/genre/", StringComparison.Ordinal) ||
        key.StartsWith("audio/genre/", StringComparison.Ordinal) ||
        key.StartsWith("mixed/genre/", StringComparison.Ordinal) ||
        key.StartsWith("tv/network/", StringComparison.Ordinal) ||
        key.StartsWith("movie/studio/", StringComparison.Ordinal);

    private sealed class ProgrammingPools
    {
        private readonly Dictionary<(PlaybackOrder Order, int Count, int Hash), List<MediaItem[]>> _candidates = [];

        public ProgrammingPools(IReadOnlyList<MediaItem> library, IReadOnlyList<ChannelDefinition> existing,
            ChannelRules? defaults, DateTimeOffset now, int minimumItems)
        {
            var index = new SchedulingLibrary(library);
            var unmodified = new ChannelRules();
            foreach (var channel in existing)
            {
                var source = channel.Sources;
                if (!channel.Enabled || channel.Blocks.Length != 0 || channel.Rules with { Order = null } != unmodified ||
                    (channel.AutoKey is { } key && !IsComparableSource(key)) ||
                    source.CollectionIds.Length > 0 || source.PlaylistIds.Length > 0 || source.SeriesIds.Length > 0 ||
                    source.SeasonIds.Length > 0 || source.Affiliations.Length > 0 || source.AddedWithinDays.HasValue ||
                    source.MinimumYear.HasValue || source.MaximumYear.HasValue)
                {
                    continue;
                }

                var order = channel.Rules.Order ?? defaults?.Order ?? PlaybackOrder.Shuffle;
                if (order is not (PlaybackOrder.Shuffle or PlaybackOrder.InterleavedSeries))
                {
                    continue;
                }

                var selected = index.Select(source, now);
                var items = (defaults?.Filter?.Select(selected, now) ?? selected).DistinctBy(item => item.Id).ToArray();
                if (items.Length >= minimumItems)
                {
                    TryAdd(items, order);
                }
            }
        }

        public bool TryAdd(MediaItem[] items, PlaybackOrder order)
        {
            var hash = 0;
            foreach (var item in items)
            {
                hash = unchecked(hash + item.Id.GetHashCode());
            }

            var key = (order, items.Length, hash);
            if (!_candidates.TryGetValue(key, out var candidates))
            {
                _candidates.Add(key, [items]);
                return true;
            }

            // The order-independent hash only narrows the search. Check exact IDs before excluding a candidate.
            var ids = items.Select(item => item.Id).ToHashSet();
            if (candidates.Any(candidate => candidate.All(item => ids.Contains(item.Id))))
            {
                return false;
            }

            candidates.Add(items);
            return true;
        }
    }

    private sealed class AffiliationBucket(AutoTuneCategory category, string name)
    {
        private readonly Dictionary<MediaAffiliationKind, HashSet<string>> _aliases = [];

        public AutoTuneCategory Category { get; } = category;
        public string Name { get; } = name;
        public Dictionary<Guid, MediaItem> Items { get; } = [];
        public HashSet<string> SourceNames { get; } = new(Names);
        public bool HasStreamingDistribution { get; set; }

        public void AddAlias(MediaAffiliation affiliation)
        {
            if (!_aliases.TryGetValue(affiliation.Kind, out var identities))
            {
                identities = new(Names);
                _aliases.Add(affiliation.Kind, identities);
            }

            identities.Add(MediaAffiliations.NameIdentity(affiliation.Name));
        }

        public string[] Aliases(MediaAffiliationKind kind, string identity, IReadOnlyList<MediaAffiliationAlias> configured)
        {
            var entries = _aliases.TryGetValue(kind, out var observed) ? observed : new HashSet<string>(Names);
            foreach (var alias in configured)
            {
                var appliesToStreamingDistributor = Category == AutoTuneCategory.StreamingMovies &&
                    kind == MediaAffiliationKind.Distributor && alias.Kind == MediaAffiliationKind.OriginalStreamingService;
                if ((alias.Kind == kind || appliesToStreamingDistributor) &&
                    Names.Equals(identity, MediaAffiliations.Identity(new MediaAffiliation { Name = alias.CanonicalName, EntityId = alias.EntityId })))
                {
                    entries.Add(MediaAffiliations.NameIdentity(alias.Name));
                    entries.Add(MediaAffiliations.NameIdentity(alias.CanonicalName));
                }
            }

            return entries.Order(Names).ToArray();
        }
    }

    private sealed record Candidate(string Key, string Name, string Group, MediaFilter Filter, MediaItem[] Items, PlaybackOrder Order,
        AutoTuneCategory? Category = null, string[]? LegacyKeys = null);
}

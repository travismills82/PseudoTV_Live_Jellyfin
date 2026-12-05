using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class AutoTuneCategoriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly AutoTuneOptions Options = new() { MinimumItems = 2, MinimumMinutes = 60, MaximumChannels = 40 };
    private static readonly ScheduleSettings Settings = new() { GuideDays = 1 };

    [Fact]
    public void FreshLineupNumbersNetworksBeforeGenresPlaylistsAndDirectories()
    {
        var playlistId = Id(21);
        var directoryId = Id(22);
        var rootId = Id(23);
        var episode = Media(1, "Pilot") with
        {
            Kind = MediaKind.Episode,
            Genres = ["Comedy"],
            Affiliations = [Evidence(MediaAffiliationKind.OriginalNetwork, "Signal")]
        };
        var streamingEpisode = Media(2, "Streaming premiere") with
        {
            Kind = MediaKind.Episode,
            Affiliations = [Evidence(MediaAffiliationKind.OriginalStreamingService, "Example Stream")]
        };
        var playlistFilm = Media(3, "Playlist film") with { PlaylistIds = [playlistId], AncestorIds = [rootId] };
        var directoryFilm = Media(4, "Directory film") with { AncestorIds = [directoryId, rootId] };
        var library = new[] { episode, streamingEpisode, playlistFilm, directoryFilm };
        var options = Options with
        {
            IncludedCategories = [AutoTuneCategory.Directories, AutoTuneCategory.Playlists, AutoTuneCategory.Genres,
                AutoTuneCategory.Overview, AutoTuneCategory.StreamingTelevision, AutoTuneCategory.Networks],
            MinimumItems = 1, MinimumMinutes = 0, SkipDuplicateLineups = false,
            SourceNames = new Dictionary<Guid, string> { [playlistId] = "My playlist", [rootId] = "Movies" },
            DirectoryNames = new Dictionary<Guid, string> { [directoryId] = "My directory" }
        };

        var preview = AutoTune.Preview(library, options, [], Now);
        Assert.Equal(new[] { AutoTuneCategory.Networks, AutoTuneCategory.StreamingTelevision, AutoTuneCategory.Genres,
                AutoTuneCategory.Playlists, AutoTuneCategory.Directories },
            preview.Decisions.Where(decision => decision.Disposition == "Create").Take(5).Select(decision => decision.Category!.Value));
        Assert.Equal(Enumerable.Range(1, preview.Channels.Length), preview.Channels.Select(channel => channel.Number));
        Assert.Equal(preview.Channels.Select(channel => channel.Id),
            AutoTune.Generate(library.Reverse().ToArray(), options, [], Now).Select(channel => channel.Id));
        Assert.Equal(preview.Channels.Take(2).Select(channel => channel.Id),
            AutoTune.Generate(library, options with { MaximumChannels = 2 }, [], Now).Select(channel => channel.Id));
        Assert.Equal(preview.Channels, AutoTune.Generate(library, options, preview.Channels, Now));
        var folder = Assert.Single(preview.Channels, channel => channel.Group == "Directories");
        Assert.Equal(new[] { directoryId }, folder.Sources.FolderIds);
        AssertSchedule(folder, library, directoryFilm);
    }

    [Fact]
    public void StudioAndNetworkChannelsScheduleOnlyTheirMediaKindAndExactMetadataMatches()
    {
        var studioEvidence = Evidence(MediaAffiliationKind.ProductionStudio, "Northlight");
        var networkEvidence = Evidence(MediaAffiliationKind.OriginalNetwork, "Northlight");
        var film = Media(1, "Opening film") with { Affiliations = [studioEvidence, studioEvidence with { Name = "NORTHLIGHT" }] };
        var sequel = Media(2, "Second film") with { Affiliations = [studioEvidence with { Name = "northlight" }] };
        var firstEpisode = Media(3, "First episode") with { Kind = MediaKind.Episode, Affiliations = [networkEvidence] };
        var secondEpisode = Media(4, "Second episode") with { Kind = MediaKind.Episode, Affiliations = [networkEvidence with { Name = "northlight" }] };
        var library = new[]
        {
            film, sequel, firstEpisode, secondEpisode,
            Media(5, "Similar studio name") with { Studios = ["Northlight Pictures"], Networks = ["Northlight"] },
            Media(6, "Similar network name") with
            {
                Kind = MediaKind.Episode, Networks = ["Northlight Plus"], Studios = ["Northlight"]
            }
        };

        var channels = AutoTune.Generate(library, Options, [], Now);
        var studio = Assert.Single(channels, item => item.Sources.Affiliations.Any(filter => filter.Kind == MediaAffiliationKind.ProductionStudio));
        var network = Assert.Single(channels, item => item.Sources.Affiliations.Any(filter => filter.Kind == MediaAffiliationKind.OriginalNetwork));
        Assert.NotEqual(studio.Id, network.Id);
        Assert.Equal("Production studios", studio.Group);
        Assert.Equal("Original television networks", network.Group);
        AssertSchedule(studio, library, film, sequel);
        AssertSchedule(network, library, firstEpisode, secondEpisode);
    }

    [Fact]
    public void VerifiedNetworksDoNotReplaceLegacyChannelsAndStreamingMediaTypesAreIndependent()
    {
        var service = Evidence(MediaAffiliationKind.OriginalStreamingService, "Example Stream");
        var network = Evidence(MediaAffiliationKind.OriginalNetwork, "North");
        var inferred = Evidence(MediaAffiliationKind.OriginalNetwork, "Unconfirmed") with { Confidence = MediaAffiliationConfidence.Inferred };
        var legacy = Channel() with
        {
            Number = 19, AutoKey = "tv/network/HOSTED", LogoItemId = Id(123),
            Sources = new MediaFilter { Kinds = [MediaKind.Episode], Networks = ["Hosted"] }
        };
        var film = Media(1, "Original movie") with { Affiliations = [service with { Granularity = MediaAffiliationGranularity.Movie }] };
        var episode = Media(2, "Original episode") with { Kind = MediaKind.Episode, Affiliations = [service with { Granularity = MediaAffiliationGranularity.Series }, network, inferred] };
        var ordinary = Media(3, "Legacy episode") with { Kind = MediaKind.Episode, Studios = ["Hosted"], Networks = ["Hosted"] };
        var options = Options with
        {
            MinimumItems = 1, MinimumMinutes = 0,
            IncludedCategories = [AutoTuneCategory.Networks, AutoTuneCategory.StreamingMovies]
        };

        var proposal = AutoTune.Preview([film, episode, ordinary], options, [legacy], Now);
        Assert.Contains(legacy, proposal.Channels);
        var movie = Assert.Single(proposal.Channels, channel => channel.Group == "Streaming movies");
        var original = Assert.Single(proposal.Channels, channel => channel.Group == "Original television networks");
        Assert.Equal(3, proposal.Channels.Length);
        AssertSchedule(legacy, [film, episode, ordinary], ordinary);
        AssertSchedule(movie, [film, episode, ordinary], film);
        AssertSchedule(original, [film, episode, ordinary], episode);
        Assert.Contains(proposal.Decisions, decision => decision is { Category: AutoTuneCategory.StreamingMovies, MediaCount: 1 });
        var both = AutoTune.Generate([film, episode, ordinary],
            options with { IncludedCategories = [.. options.IncludedCategories, AutoTuneCategory.StreamingTelevision] }, [legacy], Now);
        AssertSchedule(Assert.Single(both, channel => channel.Group == "Streaming television"), [film, episode, ordinary], episode);
    }

    [Fact]
    public void StreamingMovieChannelsUseVerifiedOriginalReleasesAndStreamingDistributorsOnly()
    {
        var original = Evidence(MediaAffiliationKind.OriginalStreamingService, "Example Stream") with { EntityId = "service:42" };
        var distributor = Evidence(MediaAffiliationKind.Distributor, "Example Stream") with
        {
            EntityId = "service:42",
            Granularity = MediaAffiliationGranularity.Movie,
            IsStreamingOutlet = true
        };
        var released = Media(1, "Original movie") with { Affiliations = [original] };
        var distributed = Media(2, "Licensed distribution") with { Affiliations = [distributor] };
        var doubleCredit = Media(3, "Original and distributed") with { Affiliations = [original, distributor] };
        var theatrical = Media(4, "Theatrical movie") with
        {
            Affiliations = [Evidence(MediaAffiliationKind.Distributor, "Fox") with { EntityId = "theatrical:11" }]
        };
        var unclassified = Media(5, "Unclassified distributor") with { Affiliations = [distributor with { IsStreamingOutlet = false }] };
        var unverified = Media(6, "Unverified distributor") with
        {
            Affiliations = [distributor with { Confidence = MediaAffiliationConfidence.Inferred }]
        };
        var available = Media(7, "Current availability only") with
        {
            Affiliations = [original with
            {
                Kind = MediaAffiliationKind.CurrentAvailability, CountryCode = "US",
                Scope = MediaAffiliationScope.Country, ObservedAt = Now
            }]
        };
        var episode = Media(8, "Original episode") with
        {
            Kind = MediaKind.Episode,
            Affiliations = [original with { Granularity = MediaAffiliationGranularity.Series }]
        };
        var library = new[] { released, distributed, doubleCredit, theatrical, unclassified, unverified, available, episode };
        var options = Options with
        {
            MinimumItems = 1,
            MinimumMinutes = 0,
            IncludedCategories = [AutoTuneCategory.StreamingMovies, AutoTuneCategory.StreamingTelevision]
        };

        var earlier = Assert.Single(AutoTune.Generate([released], options, [], Now));
        var proposal = AutoTune.Preview(library, options, [], Now);
        var movieChannel = Assert.Single(proposal.Channels, channel => channel.Name == "Example Stream Movies");
        Assert.Equal(earlier.Id, movieChannel.Id);
        Assert.True(Assert.Single(movieChannel.Sources.Affiliations, filter => filter.Kind == MediaAffiliationKind.Distributor).RequireStreamingOutlet);
        Assert.Equal(2, proposal.Channels.Length);
        Assert.Contains(proposal.Decisions, decision => decision is { Category: AutoTuneCategory.StreamingMovies, MediaCount: 3 });
        AssertSchedule(earlier, library, released, distributed, doubleCredit);
        AssertSchedule(movieChannel, library, released, distributed, doubleCredit);
        AssertSchedule(Assert.Single(proposal.Channels, channel => channel.Name == "Example Stream TV"), library, episode);
        Assert.Equal(MediaAffiliationKind.Distributor, Assert.Single(distributed.Affiliations).Kind);

        var directlyPermitted = AutoTune.Generate(library,
            options with { IncludedCategories = [AutoTuneCategory.StreamingMovies, AutoTuneCategory.Distributors] }, [], Now);
        Assert.Equal(new[] { "Example Stream Movies", "Fox" }, directlyPermitted.Select(channel => channel.Name));
        AssertSchedule(Assert.Single(directlyPermitted, channel => channel.Name == "Fox"), library, theatrical);
    }

    [Fact]
    public void StreamingMovieSelectorsRetainRoleSpecificAliasesAndExclusions()
    {
        var original = Evidence(MediaAffiliationKind.OriginalStreamingService, "Example Stream") with { EntityId = "service:42" };
        var distributor = Evidence(MediaAffiliationKind.Distributor, "Example Delivery") with
        {
            EntityId = "distributor:42",
            IsStreamingOutlet = true
        };
        var album = Media(4, "Audio with mixed attribution") with { Kind = MediaKind.Audio, Affiliations = [distributor] };
        var released = Media(1, "Original movie") with { Affiliations = [original] };
        var distributed = Media(2, "Licensed distribution") with { Affiliations = [distributor] };
        var excluded = Media(3, "Territorial distribution") with
        {
            Affiliations = [distributor with { CountryCode = "GB", Scope = MediaAffiliationScope.Country }]
        };
        var excludedByCanonicalId = Media(5, "Excluded canonical territory") with
        {
            Affiliations = [distributor with { CountryCode = "US", Scope = MediaAffiliationScope.Country }]
        };
        var options = Options with
        {
            MinimumItems = 1,
            MinimumMinutes = 0,
            IncludedCategories = [AutoTuneCategory.StreamingMovies],
            AffiliationAliases = [new MediaAffiliationAlias
            {
                Kind = MediaAffiliationKind.Distributor, Name = "Example Delivery",
                CanonicalName = original.Name, EntityId = original.EntityId
            }],
            ExcludedAffiliations =
            [
                new MediaAffiliationFilter
                {
                    Kind = MediaAffiliationKind.Distributor, Identity = MediaAffiliations.NameIdentity(distributor.Name), CountryCode = "GB"
                },
                new MediaAffiliationFilter
                {
                    Kind = MediaAffiliationKind.Distributor, Identity = MediaAffiliations.Identity(original), CountryCode = "US"
                }
            ]
        };
        var earlier = Assert.Single(AutoTune.Generate([released], options, [], Now));
        var library = new[] { released, distributed, excluded, excludedByCanonicalId, album };
        var proposal = AutoTune.Preview(library, options, [], Now);
        var channel = Assert.Single(proposal.Channels);
        Assert.Equal(earlier.Id, channel.Id);
        Assert.All(proposal.Decisions, decision => Assert.Equal(2, decision.MediaCount));
        AssertSchedule(earlier, library, released, distributed);
    }

    [Fact]
    public void LegacyChannelWithEquivalentProgrammingKeepsItsIdentityWithoutDuplicatingTheStation()
    {
        var affiliation = Evidence(MediaAffiliationKind.OriginalNetwork, "North");
        var episode = Media(1, "Verified episode") with { Kind = MediaKind.Episode, Affiliations = [affiliation], Networks = ["North"] };
        var another = Media(2, "Legacy episode") with { Kind = MediaKind.Episode, Networks = ["North"] };
        var existing = Channel() with
        {
            Number = 19, Name = "North", AutoKey = "tv/network/NORTH", LogoItemId = Id(123),
            Sources = new MediaFilter { Kinds = [MediaKind.Episode], Networks = ["North"] },
            Rules = new ChannelRules { Order = PlaybackOrder.InterleavedSeries }
        };
        var options = Options with { MinimumItems = 1, MinimumMinutes = 0, IncludedCategories = [AutoTuneCategory.Networks] };

        var same = AutoTune.Preview([episode], options, [existing], Now);
        Assert.Equal(existing, Assert.Single(same.Channels));
        Assert.Contains(same.Decisions, decision => decision.Disposition == "Skip" && decision.Reason!.Contains("legacy channel"));

        var different = AutoTune.Generate([episode, another], options, [existing], Now);
        Assert.Contains(existing, different);
        var verified = Assert.Single(different, channel => channel.Id != existing.Id);
        Assert.Equal("North Network", verified.Name);
        AssertSchedule(verified, [episode, another], episode);
    }

    [Fact]
    public void CanonicalDisplayAliasFindsOlderChannelByOriginalName()
    {
        const string expanded = "National Broadcasting Company";
        var affiliation = Evidence(MediaAffiliationKind.OriginalNetwork, "NBC") with
        {
            SourceName = expanded, EntityId = "tvmaze:network:42"
        };
        var episode = Media(1, "Episode") with { Kind = MediaKind.Episode, Affiliations = [affiliation], Networks = [expanded] };
        var existing = Channel() with
        {
            Number = 19, Name = expanded, AutoKey = "tv/network/NATIONAL BROADCASTING COMPANY",
            Sources = new MediaFilter { Kinds = [MediaKind.Episode], Networks = [expanded] },
            Rules = new ChannelRules { Order = PlaybackOrder.InterleavedSeries }
        };
        var options = Options with { MinimumItems = 1, MinimumMinutes = 0, IncludedCategories = [AutoTuneCategory.Networks] };

        var proposal = AutoTune.Preview([episode], options, [existing], Now);
        Assert.Equal(existing, Assert.Single(proposal.Channels));
        Assert.Contains(proposal.Decisions, decision => decision.Disposition == "Skip" && decision.Reason!.Contains("legacy channel"));
    }

    [Fact]
    public void MaximumAutomaticBudgetIsIndependentOfManuallyAllocatedChannels()
    {
        var channels = Enumerable.Range(1, 3).Select(number => Channel() with { Id = Id(100 + number), Number = number }).ToArray();
        var library = new[] { Media(1, "Tagged media") with { Genres = Enumerable.Range(0, 520).Select(i => $"Genre {i:D3}").ToArray() } };
        var options = Options with
        {
            IncludedCategories = [AutoTuneCategory.Genres], MaximumChannels = 500, MinimumItems = 1, MinimumMinutes = 0,
            SkipDuplicateLineups = false
        };

        var proposal = AutoTune.Preview(library, options, channels, Now);
        Assert.Equal(503, proposal.Channels.Length);
        Assert.Equal(channels, proposal.Channels.Take(3));
        Assert.Equal(500, proposal.Decisions.Count(decision => decision.Disposition == "Create"));
        Assert.True(proposal.HasMoreDecisions);
        Assert.Equal(503, proposal.Channels[^1].Number);
    }

    [Fact]
    public void AffiliationsUseIndependentThresholdsAliasesExclusionsAndAvailabilityRegion()
    {
        var original = Evidence(MediaAffiliationKind.OriginalMovieNetwork, "Premier Cable");
        var available = Evidence(MediaAffiliationKind.CurrentAvailability, "Current Service") with
        {
            Scope = MediaAffiliationScope.Country, CountryCode = "US", ObservedAt = Now.AddDays(-3)
        };
        var studio = Evidence(MediaAffiliationKind.ProductionStudio, "Example Studios");
        var hidden = Evidence(MediaAffiliationKind.ProductionStudio, "Excluded Studio");
        var first = Media(1, "First") with { Affiliations = [original, available, studio, hidden] };
        var second = Media(2, "Second") with { Affiliations = [studio with { Name = "Example Pictures" }, hidden] };
        var foreign = Media(3, "Foreign availability") with { Affiliations = [available with { CountryCode = "GB" }] };
        var stale = Media(4, "Stale availability") with { Affiliations = [available with { ObservedAt = Now.AddDays(-45) }] };
        var regionalEpisode = Media(5, "International") with
        {
            Kind = MediaKind.Episode,
            Affiliations = [Evidence(MediaAffiliationKind.OriginalNetwork, "Regional") with { Scope = MediaAffiliationScope.Country, CountryCode = "GB" }]
        };
        var library = new[] { first, second, foreign, stale, regionalEpisode };
        var options = Options with
        {
            IncludedCategories = [AutoTuneCategory.Availability, AutoTuneCategory.Studios, AutoTuneCategory.MovieNetworks, AutoTuneCategory.International],
            AffiliationThresholds = [
                new() { Kind = MediaAffiliationKind.CurrentAvailability, MinimumItems = 1, MinimumMinutes = 0 },
                new() { Kind = MediaAffiliationKind.OriginalMovieNetwork, MinimumItems = 1, MinimumMinutes = 0 },
                new() { Kind = MediaAffiliationKind.OriginalNetwork, MinimumItems = 1, MinimumMinutes = 0 }
            ],
            ExcludedAffiliations = [new() { Kind = hidden.Kind, Identity = MediaAffiliations.Identity(hidden) }],
            AffiliationAliases = [new() { Kind = studio.Kind, Name = "Example Pictures", CanonicalName = "Example Studios", EntityId = "custom:studio:example" }]
        };
        var channels = AutoTune.Generate(library, options, [], Now);

        Assert.Equal(4, channels.Length);
        AssertSchedule(Assert.Single(channels, channel => channel.Group == "Current availability"), library, first);
        AssertSchedule(Assert.Single(channels, channel => channel.Group == "Original movie networks"), library, first);
        AssertSchedule(Assert.Single(channels, channel => channel.Group == "International networks"), library, regionalEpisode);
        AssertSchedule(Assert.Single(channels, channel => channel.Group == "Production studios"), library, first, second);
        Assert.DoesNotContain(channels, channel => channel.Name == "Excluded Studio");
        Assert.DoesNotContain(AutoTune.Generate(library, Options, [], Now), channel => channel.Group == "Current availability");
    }

    [Fact]
    public void DecadeAndClassicChannelsApplyInclusiveYearBoundsAndExcludeUnknownYears()
    {
        var beforeDecade = Media(1, "Earlier release") with { Year = 1969 };
        var openingYear = Media(2, "Decade opening") with { Year = 1970 };
        var closingYear = Media(3, "Decade closing") with { Year = 1979 };
        var nextDecade = Media(4, "Next decade") with { Year = 1980 };
        var library = new[]
        {
            beforeDecade, openingYear, closingYear, nextDecade, Media(5, "No production year"),
            Media(6, "Television from the seventies") with { Kind = MediaKind.Episode, Year = 1971 }
        };

        var channels = AutoTune.Generate(library, Options, [], Now);
        var seventies = Assert.Single(channels, item => item.AutoKey == "movie/decade/1970");
        var classics = Assert.Single(channels, item => item.AutoKey == "movie/classic");
        AssertSchedule(seventies, library, openingYear, closingYear);
        AssertSchedule(classics, library, beforeDecade, openingYear, closingYear);
        Assert.DoesNotContain(channels, item => item.AutoKey is "movie/decade/1960" or "movie/decade/1980");
    }

    [Fact]
    public void HolidayTagAndGenreGenerateSeparateSchedules()
    {
        var tagged = Media(1, "Tagged feature") with { Tags = ["cHrIsTmAs"] };
        var inBoth = Media(2, "Tagged holiday genre") with { Tags = ["Christmas"], Genres = ["Christmas"] };
        var genre = Media(3, "Genre feature") with { Genres = ["christmas"] };
        var library = new[]
        {
            tagged, inBoth, genre,
            Media(4, "Similar tag") with { Tags = ["Christmas Special"] },
            Media(5, "Holiday episode") with { Kind = MediaKind.Episode, Tags = ["Christmas"], Genres = ["Christmas"] }
        };

        var channels = AutoTune.Generate(library, Options, [], Now);
        var holidayTags = Assert.Single(channels, item => item.AutoKey == "movie/season-tag/CHRISTMAS");
        var holidayGenres = Assert.Single(channels, item => item.AutoKey == "movie/season/CHRISTMAS");
        AssertSchedule(holidayTags, library, tagged, inBoth);
        AssertSchedule(holidayGenres, library, inBoth, genre);
    }

    [Fact]
    public void CataloguedCollectionsAndPlaylistsKeepTheirOwnMembersAndLibraryRestrictions()
    {
        var collection = Id(70);
        var playlist = Id(71);
        var unknown = Id(72);
        var blockedLibrary = Id(98);
        var collectionFilm = Media(1, "Collection feature") with { CollectionIds = [collection, collection, unknown] };
        var sharedEpisode = Media(2, "Shared episode") with
        {
            Kind = MediaKind.Episode, CollectionIds = [collection, unknown], PlaylistIds = [playlist]
        };
        var playlistFilm = Media(3, "Playlist feature") with { PlaylistIds = [playlist, playlist] };
        var library = new[]
        {
            collectionFilm, sharedEpisode, playlistFilm,
            Media(4, "Nonmember"),
            Media(5, "Excluded member") with { LibraryId = blockedLibrary, CollectionIds = [collection], PlaylistIds = [playlist] }
        };
        var options = Options with
        {
            IncludedLibraries = [Id(99), blockedLibrary], ExcludedLibraries = [blockedLibrary],
            SourceNames = new Dictionary<Guid, string> { [collection] = "Curated", [playlist] = "Curated" }
        };

        var channels = AutoTune.Generate(library, options, [], Now);
        Assert.Equal(2, channels.Count(item => item.Name == "Curated"));
        var collectionChannel = Assert.Single(channels, item => item.Group == "Collections");
        var playlistChannel = Assert.Single(channels, item => item.Group == "Playlists");
        Assert.NotEqual(collectionChannel.Id, playlistChannel.Id);
        AssertSchedule(collectionChannel, library, collectionFilm, sharedEpisode);
        AssertSchedule(playlistChannel, library, sharedEpisode, playlistFilm);
    }

    [Fact]
    public void MediaThresholdsCountDistinctItemsAndAcceptTheExactMinimumDuration()
    {
        var first = Media(1, "First qualifying film", 25) with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Eligible")] };
        var second = Media(2, "Second qualifying film", 35) with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Eligible")] };
        var duplicate = Media(3, "Repeated database result", 60) with
        {
            Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Duplicate"), Evidence(MediaAffiliationKind.ProductionStudio, "duplicate")]
        };
        var library = new[]
        {
            first, second, duplicate, duplicate,
            Media(4, "Almost enough runtime", 30) with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Too Short")] },
            Media(5, "Below runtime threshold", 29) with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Too Short")] }
        };

        var proposal = AutoTune.Preview(library, Options, [], Now);
        var studio = Assert.Single(proposal.Channels, item => item.Group == "Production studios");
        Assert.Equal("Eligible", studio.Name);
        AssertSchedule(studio, library, first, second);
        Assert.Contains(proposal.Decisions, item => item.Name == "Duplicate" && item.Disposition == "Skip");
        Assert.Contains(proposal.Decisions, item => item.Name == "Too Short" && item.Disposition == "Skip");
    }

    [Fact]
    public void NumberAllocationSkipsOccupiedStepsAndDistinguishesQuotaFromExhaustion()
    {
        const int last = ConfigurationValidation.MaximumChannelNumber;
        var library = new[]
        {
            Media(1, "Opening film") with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Future Studio")], Genres = ["Adventure"] },
            Media(2, "Second film") with { Affiliations = [Evidence(MediaAffiliationKind.ProductionStudio, "Future Studio")], Genres = ["Adventure"] }
        };
        var existing = new[]
        {
            Channel() with { Id = Id(10), Number = last - 4 },
            Channel() with { Id = Id(11), Number = last - 2 },
            Channel() with { Id = Id(12), Number = 15, Name = "Customized", Enabled = false, AutoKey = "movie/all" }
        };
        var options = Options with { MaximumChannels = 2, StartingNumber = last - 4, NumberStep = 2, SkipDuplicateLineups = false };
        var quota = AutoTune.Preview(library, options, existing, Now);
        var created = Assert.Single(quota.Channels, channel => !existing.Any(item => item.Id == channel.Id));
        Assert.Equal(last, created.Number);
        Assert.Contains(quota.Channels, channel => channel == existing[2]);
        Assert.Equal(quota.Channels.Select(channel => channel.Id),
            AutoTune.Generate(library, options, existing, Now).Select(channel => channel.Id));
        AssertSchedule(created, library, library);

        var exhausted = AutoTune.Preview(library, options with { MaximumChannels = 3 }, existing, Now);
        Assert.Equal(quota.Channels.Select(channel => channel.Id), exhausted.Channels.Select(channel => channel.Id));
        Assert.Contains(quota.Decisions, decision => decision.Reason == "The automatic channel limit has been reached.");
        Assert.Contains(exhausted.Decisions, decision => decision.Reason == "No channel numbers are available.");
    }

    [Fact]
    public void SelectedMusicGenresPreserveExistingManualAndAutomaticEdits()
    {
        var rock = Media(1, "Rock track") with { Kind = MediaKind.Audio, Genres = ["Rock"] };
        var pop = Media(2, "Pop track") with { Kind = MediaKind.Audio, Genres = ["Pop"] };
        var soul = Media(3, "Soul track") with { Kind = MediaKind.Audio, Genres = ["Soul"] };
        var film = Media(4, "Music documentary") with { Genres = ["Rock"] };
        var options = Options with
        {
            MinimumItems = 1, MinimumMinutes = 0,
            IncludedKinds = [MediaKind.Audio], IncludedCategories = [AutoTuneCategory.Genres]
        };
        var manual = Channel() with
        {
            Id = Id(111), Number = 7, Name = "Manual rock", LogoItemId = Id(77),
            Sources = new MediaFilter { Kinds = [MediaKind.Audio], IncludeGenres = ["Rock"] }
        };
        var automatic = AutoTune.Generate([rock, pop], options, [manual], Now)
            .Single(channel => channel.AutoKey == "audio/genre/POP") with
        {
            Number = 20, Name = "Custom pop", Enabled = false, LogoItemId = Id(78),
            Rules = new ChannelRules { Order = PlaybackOrder.Sequential, MinimumRepeatMinutes = 120 }
        };

        var preview = AutoTune.Preview([rock, pop, soul, film], options, [manual, automatic], Now);
        Assert.Equal(3, preview.Channels.Length);
        Assert.Contains(manual, preview.Channels);
        Assert.Contains(automatic, preview.Channels);
        Assert.Contains(preview.Decisions, decision => decision is { Disposition: "Keep", Name: "Custom pop", Number: 20 });
        Assert.Contains(preview.Decisions, decision => decision is
            { Name: "Rock Music", Disposition: "Skip", Reason: "Another channel has the same media and playback order." });
        var addition = Assert.Single(preview.Channels, channel => channel.AutoKey == "audio/genre/SOUL");
        Assert.Equal(1, addition.Number);
        AssertSchedule(addition, [rock, pop, soul, film], soul);
        Assert.Equal(new[] { manual, automatic },
            AutoTune.Generate([rock, pop, soul, film], options with { IncludedCategories = [] }, [manual, automatic], Now));
    }

    [Fact]
    public void DuplicateSuppressionLeavesTemporalAndCuratedStationsAndCanBeDisabled()
    {
        var collection = Id(72);
        var first = Media(1, "Opening film") with { Genres = ["Action", "Christmas"], CollectionIds = [collection], DateAdded = Now };
        var second = Media(2, "Another film") with { Genres = ["Action", "Christmas"], CollectionIds = [collection], DateAdded = Now };
        var library = new[] { first, second };
        var options = Options with { SourceNames = new Dictionary<Guid, string> { [collection] = "Festival favourites" } };

        var channels = AutoTune.Generate(library, options, [], Now);
        Assert.Equal("movie/genre/ACTION", channels[0].AutoKey);
        Assert.Contains(channels, channel => channel.AutoKey == "movie/recent");
        Assert.Contains(channels, channel => channel.AutoKey == "movie/season/CHRISTMAS");
        Assert.Contains(channels, channel => channel.Group == "Collections");
        Assert.DoesNotContain(channels, channel => channel.AutoKey == "movie/all");
        Assert.Contains(AutoTune.Generate(library, options with { SkipDuplicateLineups = false }, [], Now),
            channel => channel.AutoKey == "movie/all");
        Assert.Contains(AutoTune.Generate([first, second, Media(3, "Unrelated release")], options, channels, Now),
            channel => channel.AutoKey == "movie/all");
    }

    [Fact]
    public void PreviewPrioritizesProposedAdditionsWhenSkippedCandidatesOverflow()
    {
        var collection = Id(60);
        var library = new[]
        {
            Media(1, "Tagged title") with { CollectionIds = [collection], Genres = Enumerable.Range(0, 600).Select(i => $"Label {i}").ToArray() },
            Media(2, "Another title") with { CollectionIds = [collection] }
        };
        var options = Options with
        {
            IncludedCategories = [AutoTuneCategory.Genres, AutoTuneCategory.Collections],
            SourceNames = new Dictionary<Guid, string> { [collection] = "Selected collection" }
        };

        var preview = AutoTune.Preview(library, options, [], Now);
        Assert.True(preview.HasMoreDecisions);
        Assert.Equal(500, preview.Decisions.Count);
        Assert.Equal("Create", preview.Decisions[0].Disposition);
        Assert.Equal("Selected collection", Assert.Single(preview.Channels).Name);
    }

    [Fact]
    public void PreviewUsesInheritedMediaRulesForCandidateThresholdsAndRejectsInvalidCategories()
    {
        var library = new[] { Media(1, "First") with { Genres = ["Action"] }, Media(2, "Second") };
        var defaults = new ChannelRules { Filter = new MediaFilter { IncludeGenres = ["Action"] } };
        var preview = AutoTune.Preview(library, Options, [], Now, defaults);

        Assert.Empty(preview.Channels);
        Assert.Contains(preview.Decisions, decision => decision is { Name: "All Movies", Disposition: "Skip" });
        Assert.NotEmpty(ConfigurationValidation.Validate(Options with { IncludedCategories = [(AutoTuneCategory)999] }));
        Assert.NotEmpty(ConfigurationValidation.Validate(Options with { IncludedCategories = [AutoTuneCategory.Genres, AutoTuneCategory.Genres] }));
        var overlong = new string('X', ConfigurationValidation.MaximumLabelLength + 1);
        var channels = AutoTune.Generate(library.Select(item => item with { Genres = [overlong] }).ToArray(), Options, [], Now);
        Assert.Single(channels);
        Assert.Empty(ConfigurationValidation.Validate(channels[0]));
    }

    private static void AssertSchedule(ChannelDefinition channel, IReadOnlyList<MediaItem> library, params MediaItem[] expected)
    {
        var schedule = Scheduler.Extend(channel, new ChannelRules(), library, null, Settings, Now);
        Assert.All(schedule.Programmes, programme => Assert.Equal(ProgrammeKind.Media, programme.Kind));
        Assert.Equal(expected.Select(item => (Guid?)item.Id).Order(),
            schedule.Programmes.Select(programme => programme.MediaId).Distinct().Order());
    }

    private static MediaAffiliation Evidence(MediaAffiliationKind kind, string name) => new()
    {
        Kind = kind,
        Name = name,
        Service = "Synthetic fixture",
        Confidence = MediaAffiliationConfidence.Verified
    };
}

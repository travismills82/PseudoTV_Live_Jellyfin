using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class AutoTuneCategoriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly AutoTuneOptions Options = new() { MinimumItems = 2, MinimumMinutes = 60, MaximumChannels = 40 };
    private static readonly ScheduleSettings Settings = new() { GuideDays = 1 };

    [Fact]
    public void StudioAndNetworkChannelsScheduleOnlyTheirMediaKindAndExactMetadataMatches()
    {
        var film = Media(1, "Opening film") with { Studios = ["Northlight", "NORTHLIGHT"] };
        var sequel = Media(2, "Second film") with { Studios = ["northlight"] };
        var firstEpisode = Media(3, "First episode") with { Kind = MediaKind.Episode, Networks = ["Northlight"] };
        var secondEpisode = Media(4, "Second episode") with { Kind = MediaKind.Episode, Networks = ["northlight"] };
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
        var studio = Assert.Single(channels, item => item.AutoKey == "movie/studio/NORTHLIGHT");
        var network = Assert.Single(channels, item => item.AutoKey == "tv/network/NORTHLIGHT");
        Assert.NotEqual(studio.Id, network.Id);
        Assert.Equal("Studios", studio.Group);
        Assert.Equal("Networks", network.Group);
        AssertSchedule(studio, library, film, sequel);
        AssertSchedule(network, library, firstEpisode, secondEpisode);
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
        var first = Media(1, "First qualifying film", 25) with { Studios = ["Eligible"] };
        var second = Media(2, "Second qualifying film", 35) with { Studios = ["Eligible"] };
        var duplicate = Media(3, "Repeated database result", 60) with { Studios = ["Duplicate", "duplicate"] };
        var library = new[]
        {
            first, second, duplicate, duplicate,
            Media(4, "Almost enough runtime", 30) with { Studios = ["Too Short"] },
            Media(5, "Below runtime threshold", 29) with { Studios = ["Too Short"] }
        };

        var proposal = AutoTune.Preview(library, Options, [], Now);
        var studio = Assert.Single(proposal.Channels, item => item.Group == "Studios");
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
            Media(1, "Opening film") with { Studios = ["Future Studio"], Genres = ["Adventure"] },
            Media(2, "Second film") with { Studios = ["Future Studio"], Genres = ["Adventure"] }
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
        Assert.Contains(channels, channel => channel.AutoKey == "movie/all");
        Assert.Contains(channels, channel => channel.AutoKey == "movie/recent");
        Assert.Contains(channels, channel => channel.AutoKey == "movie/season/CHRISTMAS");
        Assert.Contains(channels, channel => channel.Group == "Collections");
        Assert.DoesNotContain(channels, channel => channel.AutoKey == "movie/genre/ACTION");
        Assert.Contains(AutoTune.Generate(library, options with { SkipDuplicateLineups = false }, [], Now),
            channel => channel.AutoKey == "movie/genre/ACTION");
        Assert.Contains(AutoTune.Generate([first, second, Media(3, "Unrelated release")], options, channels, Now),
            channel => channel.AutoKey == "movie/genre/ACTION");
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
}

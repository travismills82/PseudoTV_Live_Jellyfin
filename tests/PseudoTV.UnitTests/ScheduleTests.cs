using System.Text.Json;
using PseudoTV.Core;

namespace PseudoTV.UnitTests;

public sealed class ScheduleTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-03T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly ScheduleSettings Settings = new() { GuideDays = 1 };
    private static readonly ChannelRules DefaultRules = new() { Order = PlaybackOrder.Sequential };

    [Fact]
    public void SequentialScheduleIsContinuousAndUsesWallClockOffset()
    {
        var first = Media(1, "Alpine", 30);
        var second = Media(2, "Canyon", 20);
        var channel = Channel();
        var schedule = Build(channel, [second, first]);

        Assert.Equal(first.Id, schedule.At(Start)?.MediaId);
        Assert.Equal(second.Id, schedule.At(Start.AddMinutes(30))?.MediaId);
        Assert.Equal(TimeSpan.FromMinutes(17), schedule.At(Start.AddMinutes(47))?.PositionAt(Start.AddMinutes(47)));
        Assert.Equal(TimeSpan.Zero, schedule.Programmes[0].PositionAt(Start.AddSeconds(-1)));
        Assert.Equal(first.Duration, schedule.Programmes[0].PositionAt(Start.AddMinutes(50)));
        Assert.Null(schedule.At(Start.AddMinutes(-1)));
        Assert.Empty(schedule.Between(Start, Start));
        Assert.Equal(channel.Id, schedule.ChannelId);
        AssertContinuous(schedule);
    }

    [Fact]
    public void LibraryChangesRebuildMatchingFutureWhilePreservingCurrentProgrammes()
    {
        var movie = Media(1, "First movie", 30);
        var newMovie = Media(2, "New movie", 20);
        var episode = Media(3, "Episode", 25) with { Kind = MediaKind.Episode };
        var movies = Channel() with { Sources = new MediaFilter { Kinds = [MediaKind.Movie] } };
        var television = Channel() with
        {
            Id = Id(501), Number = 11, Sources = new MediaFilter { Kinds = [MediaKind.Episode] }
        };
        var settings = Settings with { ProtectedMinutes = 60 };
        var previous = Scheduler.ExtendAll([movies, television], DefaultRules, [movie, episode], null, settings, Start);
        var now = Start.AddMinutes(5);
        var next = Scheduler.ExtendAll([movies, television], DefaultRules, [movie, episode, newMovie], previous,
            settings, now, changedItems: [newMovie]);

        Assert.Equal(previous[movies.Id].At(now), next[movies.Id].At(now));
        Assert.Contains(next[movies.Id].Programmes, slot => slot.MediaId == newMovie.Id && slot.Start >= now.AddMinutes(60));
        Assert.Equal(previous[television.Id].Programmes.Select(Signature),
            next[television.Id].Programmes.Take(previous[television.Id].Programmes.Length).Select(Signature));
        AssertContinuous(next[movies.Id]);
    }

    [Fact]
    public void ChangedMediaAlreadyInGuideRebuildsEvenWhenCurrentFiltersRejectIt()
    {
        var recent = Media(1, "Formerly recent") with { DateAdded = Start.AddDays(-1) };
        var replacement = Media(2, "Replacement") with { DateAdded = Start };
        var channel = Channel() with { Sources = new MediaFilter { AddedWithinDays = 1 } };
        var settings = Settings with { ProtectedMinutes = 30 };
        var previous = Scheduler.ExtendAll([channel], DefaultRules, [recent], null, settings, Start);
        var now = Start.AddMinutes(1);
        var next = Scheduler.ExtendAll([channel], DefaultRules, [replacement], previous, settings, now,
            changedItems: [recent]);

        Assert.Equal(previous[channel.Id].At(now), next[channel.Id].At(now));
        Assert.DoesNotContain(next[channel.Id].Programmes,
            slot => slot.MediaId == recent.Id && slot.Start >= now.AddMinutes(30));
        Assert.Contains(next[channel.Id].Programmes, slot => slot.MediaId == replacement.Id);
    }

    [Theory]
    [InlineData(PlaybackOrder.Shuffle)]
    [InlineData(PlaybackOrder.Random)]
    public void InputOrderAndJsonRestartDoNotChangeSchedule(PlaybackOrder order)
    {
        var media = Enumerable.Range(1, 19).Select(id => Media(id, "Title " + id, 31)).ToArray();
        var channel = Channel() with { Rules = new ChannelRules { Order = order } };
        var firstDay = Build(channel, media);
        var persisted = JsonSerializer.Deserialize<ChannelSchedule>(JsonSerializer.Serialize(firstDay));
        var continued = Scheduler.Extend(channel, DefaultRules, media.Reverse().ToArray(), persisted,
            Settings with { GuideDays = 2 }, Start);
        var fresh = Scheduler.Extend(channel, DefaultRules, media, null, Settings with { GuideDays = 2 }, Start);

        Assert.Equal(fresh.Programmes.Select(Signature), continued.Programmes.Select(Signature));
        AssertContinuous(continued);
        if (order == PlaybackOrder.Shuffle)
        {
            Assert.Equal(media.Length, continued.Programmes.Take(media.Length).DistinctBy(item => item.MediaId).Count());
        }
    }

    [Fact]
    public void SharedSourceOrderingKeepsEachChannelsRulesAndSeed()
    {
        var library = Id(81);
        var media = Enumerable.Range(1, 12).Select(id => Media(id, "Title " + id, 31) with
        {
            LibraryId = library,
            Genres = id % 2 == 0 ? ["Drama"] : ["Comedy"]
        }).Append(Media(80, "Outside source") with { LibraryId = Id(82) }).ToArray();
        var source = new MediaFilter { LibraryIds = [library] };
        var channels = new[]
        {
            Channel() with { Sources = source, Rules = new ChannelRules { Order = PlaybackOrder.Random } },
            Channel() with { Id = Id(83), Sources = source, Rules = new ChannelRules { Order = PlaybackOrder.Shuffle } },
            Channel() with { Id = Id(84), Sources = source, Rules = new ChannelRules
            {
                Order = PlaybackOrder.Shuffle, GenreWeight = new GenreWeight("Comedy", 2)
            } },
            Channel() with { Id = Id(85), Sources = source with { IncludeGenres = ["Drama"] } }
        };

        var schedules = Scheduler.ExtendAll(channels, DefaultRules, media, null, Settings, Start);

        foreach (var channel in channels)
        {
            var standalone = Build(channel, media);
            Assert.Equal(standalone.Programmes.Select(Signature), schedules[channel.Id].Programmes.Select(Signature));
        }

        Assert.All(schedules[Id(85)].Programmes, entry =>
            Assert.Contains(media, item => item.Id == entry.MediaId && item.Genres.Contains("Drama")));
    }

    [Fact]
    public void RegenerationProtectsOnAirAndUpcomingAdvertising()
    {
        var oldMedia = Media(1, "Old", 30);
        var replacement = Media(2, "New", 30);
        var channel = Channel();
        var original = Build(channel, [oldMedia]);
        var moment = Start.AddMinutes(20);
        var newSchedule = Scheduler.Extend(channel, DefaultRules, [replacement], original,
            Settings with { ProtectedMinutes = 25 }, moment, regenerate: true);

        Assert.Equal(oldMedia.Id, newSchedule.At(moment)?.MediaId);
        Assert.Equal(oldMedia.Id, newSchedule.At(Start.AddMinutes(59))?.MediaId);
        Assert.Equal(replacement.Id, newSchedule.At(Start.AddHours(1))?.MediaId);
        Assert.Equal(original.At(moment)?.Id, newSchedule.At(moment)?.Id);
        AssertContinuous(newSchedule);
    }

    [Fact]
    public void PruningPreservesCursorsAndDoesNotMutateThePriorSchedule()
    {
        var channel = Channel();
        var items = new[] { Media(1, "Alpha"), Media(2, "Beta"), Media(3, "Gamma") };
        var prior = Build(channel, items);
        var later = Start.AddHours(12);
        var extended = Scheduler.Extend(channel, DefaultRules, items, prior, Settings, later);
        var full = Scheduler.Extend(channel, DefaultRules, items, null, Settings with { GuideDays = 2 }, Start);

        Assert.All(extended.Programmes, programme => Assert.Equal(Signature(full.At(programme.Start)!), Signature(programme)));
        Assert.Equal(Start, prior.Programmes[0].Start);
        Assert.Empty(prior.PriorSequences);
        Assert.NotEmpty(extended.PriorSequences);
        Assert.NotEmpty(extended.PriorMediaAirs);
        AssertContinuous(extended);
    }

    [Fact]
    public void ClockCorrectionsLeavePreviouslyAdvertisedProgrammesIntact()
    {
        var channel = Channel();
        var media = new[] { Media(1, "First", 30), Media(2, "Second", 30) };
        var prior = Build(channel, media);
        var earlier = Start.AddHours(-4);
        var backwards = Scheduler.Extend(channel, DefaultRules, media, prior, Settings, earlier);
        var forward = Scheduler.Extend(channel, DefaultRules, media, prior, Settings, Start.AddDays(7).AddMinutes(23));

        Assert.Equal(ProgrammeKind.Slate, backwards.At(earlier)?.Kind);
        Assert.Equal(prior.At(Start)?.Id, backwards.At(Start)?.Id);
        Assert.Equal(Start.AddDays(7).AddMinutes(23), forward.Programmes[0].Start);
        Assert.Equal(prior.Programmes[^1].Sequence + 1, forward.Programmes[0].Sequence);
        AssertContinuous(backwards);
        AssertContinuous(forward);
    }

    [Fact]
    public void EmptyDisabledAndMissingContentAreHandled()
    {
        var channel = Channel() with { Sources = new MediaFilter { ItemIds = [Id(88)] } };
        var vacant = Build(channel, [Media(1, "Wrong selection")]);
        Assert.All(vacant.Programmes, programme => Assert.Equal(ProgrammeKind.Slate, programme.Kind));

        var disabled = Build(channel with { Enabled = false }, []);
        Assert.Empty(disabled.Programmes);
        Assert.Null(disabled.At(Start));

        var media = Media(88, "Selected");
        var prior = Build(channel, [media]);
        var missing = Scheduler.Extend(channel, DefaultRules, [], prior, Settings with { ProtectedMinutes = 0 }, Start.AddMinutes(3),
            regenerate: true);
        Assert.Equal(media.Id, missing.At(Start.AddMinutes(3))?.MediaId);
        Assert.Equal(ProgrammeKind.Slate, missing.At(Start.AddMinutes(30))?.Kind);
        AssertContinuous(missing);
    }

    [Fact]
    public void BatchLookupRetainsSourceUnionsAndLibraryIntersections()
    {
        var first = Media(1, "A");
        var second = Media(2, "B") with { LibraryId = Id(98) };
        var union = Channel() with { Sources = new MediaFilter { LibraryIds = [first.LibraryId], ItemIds = [second.Id] } };
        var intersected = union with
        {
            Id = Id(501), Number = 11, Sources = union.Sources with { RequiredLibraryIds = [second.LibraryId] }
        };
        var libraryOnly = union with
        {
            Id = Id(502), Number = 12, Sources = new MediaFilter { LibraryIds = [second.LibraryId, second.LibraryId] }
        };

        var batch = Scheduler.ExtendAll([union, intersected, libraryOnly], DefaultRules, [first, second], null, Settings, Start);
        Assert.Equal(new[] { first.Id, second.Id }, batch[union.Id].Programmes.Take(2).Select(entry => entry.MediaId!.Value));
        Assert.All(batch[intersected.Id].Programmes, programme => Assert.Equal(second.Id, programme.MediaId));
        Assert.All(batch[libraryOnly.Id].Programmes, programme => Assert.Equal(second.Id, programme.MediaId));
    }

    [Fact]
    public void GlobalDefaultsAllowScopedOverridesWithoutChangingOtherChannels()
    {
        var featured = Media(1, "Zeta", 30) with { Genres = ["Science Fiction"] };
        var secondary = Media(2, "Alpha", 30) with { Genres = ["Comedy"] };
        var defaultRules = new ChannelRules { Order = PlaybackOrder.Sequential, Filter = new MediaFilter { IncludeGenres = ["comedy"] } };
        var movies = new[] { featured, secondary };
        var overrides = Channel() with { Rules = new ChannelRules { Filter = new MediaFilter { IncludeGenres = ["Science Fiction"] } } };
        var inherited = Channel() with { Id = Id(600) };

        Assert.Equal(featured.Id, Scheduler.Extend(overrides, defaultRules, movies, null, Settings, Start).At(Start)?.MediaId);
        Assert.Equal(secondary.Id, Scheduler.Extend(inherited, defaultRules, movies, null, Settings, Start).At(Start)?.MediaId);
        Assert.Equal(defaultRules.Filter, inherited.Rules.Inherit(defaultRules).Filter);
    }

    [Theory]
    [InlineData(PlaybackOrder.EpisodeOrder, 1, 2, 3, 4)]
    [InlineData(PlaybackOrder.InterleavedSeries, 1, 3, 2, 4)]
    [InlineData(PlaybackOrder.PremiereDate, 4, 2, 1, 3)]
    [InlineData(PlaybackOrder.RecentlyAdded, 3, 1, 2, 4)]
    public void PlaybackOrdersFollowMetadata(PlaybackOrder order, int first, int second, int third, int fourth)
    {
        var episodes = new[]
        {
            Episode(1, "A", 1, 7, 3),
            Episode(2, "A", 2, 3, 2),
            Episode(3, "B", 1, 9, 4),
            Episode(4, "B", 2, 1, 1)
        };
        var channel = Channel() with { Rules = new ChannelRules { Order = order } };
        var schedule = Build(channel, episodes);
        Assert.Equal(new[] { Id(first), Id(second), Id(third), Id(fourth) }, schedule.Programmes.Take(4).Select(item => item.MediaId!.Value));
    }

    [Fact]
    public void RepeatIntervalAndRepeatDisabledAreEnforced()
    {
        var media = Media(1, "Single", 10);
        var channel = Channel() with { Rules = new ChannelRules { MinimumRepeatMinutes = 60 } };
        var schedule = Build(channel, [media], Settings with { FallbackMinutes = 5 });
        Assert.Equal(ProgrammeKind.Slate, schedule.At(Start.AddMinutes(12))?.Kind);
        Assert.Equal(media.Id, schedule.At(Start.AddHours(1))?.MediaId);
        Assert.True(schedule.At(Start.AddHours(1))?.IsRepeat);

        channel = channel with { Rules = new ChannelRules { Order = PlaybackOrder.Random, Repeat = false } };
        var noRepeat = Build(channel, [media, Media(2, "Another", 15)]);
        Assert.Equal(2, noRepeat.Programmes.Count(item => item.MediaId is not null));
        Assert.Equal(ProgrammeKind.Slate, noRepeat.At(Start.AddHours(1))?.Kind);
        AssertContinuous(noRepeat);
    }

    [Fact]
    public void FillerAndPaddingAppearInTheTimeline()
    {
        var movie = Media(1, "Feature", 73) with { Genres = ["Drama"] };
        var trailer = Media(2, "Trailer", 2);
        var commercial = Media(3, "Commercial", 1);
        var bumper = Media(4, "Bumper", 1);
        var filler = Media(5, "Intermission", 2);
        var fillers = new FillerSettings
        {
            MidRollAfterMinutes = 32,
            Pools =
            [
                Pool(trailer, FillerPosition.PreRoll) with { ProgrammeGenres = ["Drama"], MinimumRepeatMinutes = 180 },
                Pool(commercial, FillerPosition.MidRoll),
                Pool(bumper, FillerPosition.PostRoll) with { EveryNthProgramme = 2 },
                Pool(filler, FillerPosition.Padding)
            ]
        };
        var channel = Channel() with { Rules = new ChannelRules { Fillers = fillers, PadToMinutes = 15 } };
        var schedule = Build(channel, [movie, trailer, commercial, bumper, filler]);

        Assert.Equal(trailer.Id, schedule.At(Start)?.MediaId);
        Assert.Equal(commercial.Id, schedule.At(Start.AddMinutes(34))?.MediaId);
        Assert.Equal(TimeSpan.FromMinutes(34), schedule.At(Start.AddMinutes(37))?.PositionAt(Start.AddMinutes(37)));
        Assert.Equal(filler.Id, schedule.At(Start.AddMinutes(76))?.MediaId);
        Assert.Equal(ProgrammeKind.Slate, schedule.At(Start.AddMinutes(85))?.Kind);
        Assert.Equal(movie.Id, schedule.At(Start.AddMinutes(90))?.MediaId);
        Assert.Contains(schedule.Programmes, programme => programme.MediaId == bumper.Id);
        AssertContinuous(schedule);
    }

    [Fact]
    public void ProtectedWindowKeepsTheRestOfAMidRollFeature()
    {
        var film = Media(1, "Film", 120);
        var ad = Media(2, "Commercial", 1);
        var channel = Channel() with
        {
            Rules = new ChannelRules
            {
                Fillers = new FillerSettings { MidRollAfterMinutes = 45, Pools = [Pool(ad, FillerPosition.MidRoll)] }
            }
        };
        var prior = Build(channel, [film, ad]);
        var changed = Scheduler.Extend(channel, DefaultRules, [Media(3, "Replacement", 60), ad], prior,
            Settings with { ProtectedMinutes = 0 }, Start.AddMinutes(45), regenerate: true);

        Assert.Equal(ad.Id, changed.At(Start.AddMinutes(45))?.MediaId);
        Assert.Equal(film.Id, changed.At(Start.AddMinutes(46))?.MediaId);
        Assert.Equal(Id(3), changed.At(Start.AddMinutes(121))?.MediaId);
    }

    [Fact]
    public void BoundsAndCancellationApplyDuringScheduleGeneration()
    {
        var tiny = Media(1, "Short clip") with { Duration = TimeSpan.FromSeconds(1) };
        var channel = Channel();
        var tinySchedule = Build(channel, [tiny], Settings with { MaximumEntriesPerChannel = 500 });
        Assert.InRange(tinySchedule.Programmes.Length, 490, 500);
        AssertContinuous(tinySchedule);

        var cancelled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => Scheduler.Extend(channel, DefaultRules, [tiny], null, Settings,
            Start, cancellationToken: cancelled));
        Assert.Throws<ArgumentException>(() => Scheduler.Extend(channel, DefaultRules, [tiny],
            tinySchedule with { ChannelId = Id(900) }, Settings, Start));
        Assert.Throws<ArgumentException>(() => Build(channel, [tiny], Settings with { GuideDays = 0 }));
    }

    private static FillerPool Pool(MediaItem item, FillerPosition position) =>
        new() { Position = position, Sources = new MediaFilter { ItemIds = [item.Id] }, MaximumSeconds = 300 };

    private static object Signature(Programme programme) =>
        (programme.Id, programme.MediaId, programme.Start, programme.End, programme.MediaOffset, programme.Kind, programme.Sequence);

    private static void AssertContinuous(ChannelSchedule schedule)
    {
        Assert.All(schedule.Programmes, programme => Assert.True(programme.End > programme.Start));
        Assert.All(schedule.Programmes.Zip(schedule.Programmes.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
    }

    internal static Guid Id(int id) => new(id, 0, 0, new byte[8]);

    internal static MediaItem Media(int id, string title, int minutes = 30) => new()
    {
        Id = Id(id), LibraryId = Id(99), Title = title, Duration = TimeSpan.FromMinutes(minutes)
    };

    internal static ChannelDefinition Channel() => new() { Id = Id(500), Number = 10, Name = "Test Channel" };

    private static MediaItem Episode(int id, string series, int episode, int premiereDate, int added) => Media(id, "Episode " + id) with
    {
        Kind = MediaKind.Episode, SeriesId = Id(200 + series[0]), SeriesTitle = series, SeasonNumber = 1, EpisodeNumber = episode,
        PremiereDate = Start.AddDays(premiereDate), DateAdded = Start.AddDays(added)
    };

    private static ChannelSchedule Build(ChannelDefinition channel, IReadOnlyList<MediaItem> library, ScheduleSettings? settings = null) =>
        Scheduler.Extend(channel, DefaultRules, library, null, settings ?? Settings, Start);
}

using Jellyfin.Plugin.PseudoTV.Migration;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class UpstreamProgrammeRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly ScheduleSettings Settings = new() { GuideDays = 1 };

    [Fact]
    public void ImportedSeriesRunLimitDefersOverflowWithoutDroppingEpisodes()
    {
        var channel = Import("""{"703":{"values":{"0":"1"}}}""");
        var media = new[]
        {
            Episode(1, "A - First", 100, "Evening Series"),
            Episode(2, "A - Second", 100, "Series Display Name Changed"),
            Episode(3, "A - Third", 100, "Evening Series"),
            Episode(4, "B - First", 101, "Evening Series"),
            Episode(5, "B - Second", 101, "Evening Series"),
            Media(6, "Unrelated Film")
        };

        Assert.Equal(1, channel.Rules.SeriesRunLimit);
        Assert.Equal([Id(1), Id(4), Id(6), Id(2), Id(3), Id(5)], FirstCycle(channel, media));
    }

    [Fact]
    public void ImportedRecentFirstUsesTheCutoffAndKeepsExistingOrderWithinBothGroups()
    {
        var channel = Import("""{"704":{"values":{"0":30}}}""");
        var media = new[]
        {
            Media(1, "A - Old") with { DateAdded = Now.AddDays(-31) },
            Media(2, "B - New") with { DateAdded = Now.AddDays(-10) },
            Media(3, "C - At cutoff") with { DateAdded = Now.AddDays(-30) },
            Media(4, "D - Future") with { DateAdded = Now.AddHours(1) },
            Media(5, "E - Missing date")
        };

        Assert.Equal(30, channel.Rules.RecentFirstDays);
        Assert.Equal([Id(2), Id(3), Id(1), Id(4), Id(5)], FirstCycle(channel, media));
    }

    [Theory]
    [InlineData(PlaybackOrder.Shuffle, true)]
    [InlineData(PlaybackOrder.Random, false)]
    public void RecentFirstPartitionsASeededPermutationWithoutChangingWithinGroupOrder(PlaybackOrder order, bool repeat)
    {
        var media = Enumerable.Range(1, 8).Select(id => Media(id, "Item " + id) with
        {
            DateAdded = Now.AddDays(-id)
        }).ToArray();
        var channel = Channel() with { Rules = new ChannelRules { Order = order, Repeat = repeat } };
        var original = FirstCycle(channel, media);
        var prioritize = channel with { Rules = channel.Rules with { RecentFirstDays = 3 } };
        var expected = original.Where(IsRecent).Concat(original.Where(id => !IsRecent(id)));

        Assert.Equal(expected, FirstCycle(prioritize, media));
        Assert.Equal(expected, FirstCycle(prioritize, media.Reverse().ToArray()));

        static bool IsRecent(Guid id) => id == Id(1) || id == Id(2) || id == Id(3);
    }

    [Fact]
    public void ZeroOverridesInheritedRulesWithoutChangingOtherChannelsSharingAnOrderedPool()
    {
        var sources = new MediaFilter { LibraryIds = [Id(99)] };
        var inherited = Channel() with { Sources = sources };
        var disabled = inherited with
        {
            Id = Id(901), Number = 11, Rules = new ChannelRules { SeriesRunLimit = 0, RecentFirstDays = 0 }
        };
        var defaults = new ChannelRules { Order = PlaybackOrder.Sequential, SeriesRunLimit = 1, RecentFirstDays = 3 };
        var media = new[]
        {
            Episode(1, "A1", 100, "Evening Series"),
            Episode(2, "A2", 100, "Evening Series"),
            Media(3, "B") with { DateAdded = Now.AddDays(-1) }
        };

        var schedules = Scheduler.ExtendAll([inherited, disabled], defaults, media, null, Settings, Now);

        Assert.Equal([Id(3), Id(1), Id(2)], OrderedMedia(schedules[inherited.Id], 3));
        Assert.Equal([Id(1), Id(2), Id(3)], OrderedMedia(schedules[disabled.Id], 3));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(26, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 366)]
    public void RuleBoundsAreEnforced(int seriesRunLimit, int recentFirstDays)
    {
        var channel = Channel() with
        {
            Rules = new ChannelRules { SeriesRunLimit = seriesRunLimit, RecentFirstDays = recentFirstDays }
        };

        Assert.Throws<ArgumentException>(() => FirstCycle(channel, [Media(1, "Example")]));
    }

    private static ChannelDefinition Import(string rules)
    {
        var document = $$"""
            {"channels":[{"name":"Example","number":10,"path":["/media/library"],"rules":{{rules}}}]}
            """;
        var result = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, _ =>
            new Dictionary<string, KodiSourceMatch[]> { ["/media/library"] = [new(Id(99), KodiSourceKind.Library)] });
        Assert.Empty(result.Issues);
        return Assert.Single(result.Channels);
    }

    private static Guid[] FirstCycle(ChannelDefinition channel, MediaItem[] items) =>
        OrderedMedia(Scheduler.Extend(channel, new ChannelRules { Order = PlaybackOrder.Sequential }, items, null, Settings, Now), items.Length);

    private static Guid[] OrderedMedia(ChannelSchedule schedule, int count) =>
        schedule.Programmes.Take(count).Select(programme => programme.MediaId!.Value).ToArray();

    private static MediaItem Episode(int id, string title, int series, string seriesTitle) =>
        Media(id, title) with { Kind = MediaKind.Episode, SeriesId = Id(series), SeriesTitle = seriesTitle };
}

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class CalendarAndGuideTests
{
    [Theory]
    [InlineData("2026-03-08T06:55:00Z", 2, 30, 4, 0, "2026-03-08T08:00:00Z", "2026-03-08T09:00:00Z")]
    [InlineData("2026-11-01T05:55:00Z", 1, 15, 1, 45, "2026-11-01T06:15:00Z", "2026-11-01T07:45:00Z")]
    public void DaylightSavingBoundariesResolveToOneUtcInterval(string start, int fromHour, int fromMinute,
        int toHour, int toMinute, string expectedStart, string expectedEnd)
    {
        var fallback = Media(1, "Default", 180);
        var special = Media(2, "Window", 200);
        var block = Block(71, special, new(fromHour, fromMinute), new(toHour, toMinute)) with { Days = [DayOfWeek.Sunday] };
        var channel = Channel() with { Sources = new MediaFilter { ItemIds = [fallback.Id] }, Blocks = [block] };
        var schedule = Scheduler.Extend(channel, new(), [special, fallback], null,
            new ScheduleSettings { GuideDays = 1, TimeZoneId = "America/Chicago" }, At(start));

        var interval = Assert.Single(schedule.Programmes, programme => programme.BlockId == block.Id);
        Assert.Equal(At(expectedStart), interval.Start);
        Assert.Equal(At(expectedEnd), interval.End);
        Assert.Equal(special.Id, interval.MediaId);
        Assert.Equal(fallback.Id, schedule.At(interval.Start.AddSeconds(-1))?.MediaId);
        Assert.Equal(fallback.Id, schedule.At(interval.End)?.MediaId);
        Assert.All(schedule.Programmes, programme => Assert.Equal(TimeSpan.Zero, programme.Start.Offset));
    }

    [Fact]
    public void LeapDayOvernightWindowYieldsToAHigherPriorityCommercialBlock()
    {
        var leap = Media(1, "Leap day", 300);
        var commercial = Media(2, "Station break", 60);
        var fallback = Media(3, "Default", 300);
        var overnight = Block(10, leap, new(23, 0), new(2, 0)) with
        {
            Days = [DayOfWeek.Tuesday], FirstDate = new(2028, 2, 29), LastDate = new(2028, 2, 29)
        };
        var fixedBreak = Block(11, commercial, new(0, 30), new(0, 40)) with
        {
            Month = 3, DayOfMonth = 1, Priority = 10, CommercialBlock = true
        };
        var channel = Channel() with
        {
            Sources = new MediaFilter { ItemIds = [fallback.Id] },
            Blocks = [overnight, fixedBreak]
        };

        var schedule = Scheduler.Extend(channel, new(), [leap, commercial, fallback], null,
            new ScheduleSettings { GuideDays = 1 }, At("2028-02-29T22:00:00Z"));
        Assert.Equal(leap.Id, schedule.At(At("2028-03-01T00:29:00Z"))?.MediaId);
        var atBreak = schedule.At(At("2028-03-01T00:30:00Z"));
        Assert.Equal(ProgrammeKind.Filler, atBreak?.Kind);
        Assert.Equal(At("2028-03-01T00:40:00Z"), atBreak?.End);
        Assert.Equal(leap.Id, schedule.At(atBreak!.End)?.MediaId);
        Assert.Equal(fallback.Id, schedule.At(At("2028-03-01T02:00:00Z"))?.MediaId);
    }

    [Theory]
    [InlineData(Holiday.NewYearsDay, 1, 1)]
    [InlineData(Holiday.ValentinesDay, 2, 14)]
    [InlineData(Holiday.Easter, 4, 5)]
    [InlineData(Holiday.IndependenceDay, 7, 4)]
    [InlineData(Holiday.Halloween, 10, 31)]
    [InlineData(Holiday.Thanksgiving, 11, 26)]
    [InlineData(Holiday.ChristmasEve, 12, 24)]
    [InlineData(Holiday.ChristmasDay, 12, 25)]
    [InlineData(Holiday.NewYearsEve, 12, 31)]
    public void HolidaysSelectTheirSourcesOnTheConfiguredDate(Holiday holiday, int month, int day)
    {
        var movie = Media(2, holiday.ToString(), 60);
        var fallback = Media(3, "Everyday programme", 60);
        var block = Block(10, movie, new(12, 0), new(13, 0)) with { Holiday = holiday };
        var channel = Channel() with { Sources = new MediaFilter { ItemIds = [fallback.Id] }, Blocks = [block] };
        var date = new DateTimeOffset(2026, month, day, 0, 0, 0, TimeSpan.Zero);
        var schedule = Scheduler.Extend(channel, new(), [movie, fallback], null, new ScheduleSettings { GuideDays = 1 }, date);

        Assert.Equal(movie.Id, schedule.At(date.AddHours(12))?.MediaId);
        Assert.Equal(fallback.Id, schedule.At(date.AddHours(13))?.MediaId);
    }

    [Fact]
    public void GuideAndPlaylistShareStableIdsAndEscapeTitles()
    {
        var date = At("2026-01-01T00:00:00Z");
        var item = Media(1, "Pilot <&> \u0001", 29) with
        {
            Description = "A < B & C",
            Genres = ["Science & fiction"],
            SeriesTitle = "Example show",
            SeasonNumber = 2,
            EpisodeNumber = 4,
            PremiereDate = date,
            Rating = "TV-PG",
            ArtworkItemId = Id(22)
        };
        var channel = Channel() with { Name = "WQRF & \"Partners\"", Group = "Family", LogoItemId = Id(23) };
        var hidden = Channel() with { Id = Id(9), Number = 20, ShowInGuide = false };
        var lineup = new[] { hidden, channel };
        var guide = Scheduler.Extend(channel, new(), [item], null, new ScheduleSettings { GuideDays = 1 }, date);
        var end = date.AddHours(1);

        using var playlist = new StringWriter();
        GuideExports.WriteM3u(playlist, lineup, selected => new Uri($"https://example.test/play/{selected.Id:N}"),
            image => new Uri($"https://example.test/art/{image:N}"), new Uri("https://example.test/guide"));
        var m3u = playlist.ToString();

        using var xml = new MemoryStream();
        GuideExports.WriteXmlTv(xml, lineup, new Dictionary<Guid, ChannelSchedule> { [channel.Id] = guide }, date, end,
            image => new Uri($"https://example.test/art/{image:N}"));
        var document = XDocument.Parse(Encoding.UTF8.GetString(xml.ToArray()));
        var station = Assert.Single(document.Root!.Elements("channel"));
        Assert.Equal(channel.Id.ToString("N"), station.Attribute("id")?.Value);
        Assert.Equal(channel.Name, station.Element("display-name")?.Value);
        Assert.Contains($"tvg-id=\"{channel.Id:N}\"", m3u);
        Assert.Contains("tvg-name=\"WQRF & 'Partners'\"", m3u);
        Assert.DoesNotContain(hidden.Id.ToString("N"), m3u);
        var programme = document.Root.Elements("programme").First();
        Assert.Equal("Pilot <&> ", programme.Element("sub-title")?.Value);
        Assert.Equal(item.Description, programme.Element("desc")?.Value);
        Assert.Equal("1.3.", programme.Elements("episode-num").Last().Value);
        Assert.Equal("20260101000000 +0000", programme.Attribute("start")?.Value);
        Assert.NotNull(programme.Element("premiere"));
        Assert.NotNull(document.Root.Elements("programme").Skip(1).First().Element("previously-shown"));
    }

    [Fact]
    public void ExportRulesFilterBothOutputsRenumberThePlaylistAndKeepNativeIdentity()
    {
        var date = At("2026-01-01T00:00:00Z");
        const string label = "WQRF & \"Partners\" <1>";
        var renamed = Channel() with
        {
            Group = "Movies",
            ExportRules = new() { Label = label, PlaylistStartNumber = 50 }
        };
        var hidden = Channel() with
        {
            Id = Id(2), Number = 20, Group = "  PRIVATE ",
            ExportRules = new() { HiddenGroups = [" Private ", "Off-Air"], PlaylistStartNumber = 120 }
        };
        var unchanged = Channel() with { Id = Id(3), Number = 30, ExportRules = new() { PlaylistStartNumber = 0 } };
        var offAir = Channel() with { Id = Id(4), Number = 40, Group = "Off-Air" };
        var disabled = Channel() with
        {
            Id = Id(5), Number = 999, Enabled = false,
            ExportRules = new() { HiddenGroups = ["Movies"], PlaylistStartNumber = 990 }
        };
        var lineup = new[] { disabled, unchanged, hidden, offAir, renamed };
        var item = Media(6, "Scheduled film", 600);
        var settings = new ScheduleSettings { GuideDays = 1 };
        var schedules = lineup.ToDictionary(channel => channel.Id,
            channel => Scheduler.Extend(channel, new(), [item], null, settings, date));
        var resolved = new List<ChannelDefinition>();

        using var playlist = new StringWriter();
        GuideExports.WriteM3u(playlist, lineup, channel =>
        {
            resolved.Add(channel);
            return new Uri($"https://example.test/play/{channel.Id:N}");
        });

        var text = playlist.ToString();
        Assert.Collection(resolved, first => Assert.Same(renamed, first), second => Assert.Same(unchanged, second));
        Assert.Contains($"tvg-id=\"{renamed.Id:N}\" tvg-name=\"WQRF & 'Partners' <1>\" tvg-chno=\"120\"", text);
        Assert.Contains($"tvg-id=\"{unchanged.Id:N}\" tvg-name=\"{unchanged.Name}\" tvg-chno=\"121\"", text);
        Assert.DoesNotContain(hidden.Id.ToString("N"), text);
        Assert.DoesNotContain(offAir.Id.ToString("N"), text);

        using var xml = new MemoryStream();
        GuideExports.WriteXmlTv(xml, lineup, schedules, date, date.AddMinutes(1));
        xml.Position = 0;
        var guide = XDocument.Load(xml).Root!;
        var ids = new[] { renamed.Id.ToString("N"), unchanged.Id.ToString("N") };
        Assert.Equal(ids, guide.Elements("channel").Select(station => station.Attribute("id")?.Value));
        Assert.Equal([label, unchanged.Name],
            guide.Elements("channel").Select(station => station.Element("display-name")?.Value));
        Assert.Equal(ids, guide.Elements("programme").Select(programme => programme.Attribute("channel")?.Value));
        Assert.All(guide.Elements("programme"), programme => Assert.Equal(item.Title, programme.Element("title")?.Value));
    }

    [Fact]
    public void RedactedExportsKeepGroupFiltersAndSuppressExportNamesGroupsAndLogos()
    {
        var date = At("2026-01-01T00:00:00Z");
        var visible = Channel() with
        {
            Name = "PseudoTV 10", Group = "Private group name", LogoItemId = Id(2),
            ExportRules = new() { Label = "Private export name", HiddenGroups = ["Hidden"] }
        };
        var hidden = Channel() with { Id = Id(3), Number = 30, Group = "Hidden" };
        var lineup = new[] { visible, hidden };
        using var playlist = new StringWriter();
        GuideExports.WriteM3u(playlist, lineup, selected => new Uri($"https://example.test/play/{selected.Id:N}"),
            _ => throw new InvalidOperationException("Redacted artwork was resolved."), includeChannelDetails: false);

        Assert.Contains($"tvg-id=\"{visible.Id:N}\" tvg-name=\"PseudoTV 10\"", playlist.ToString());
        Assert.DoesNotContain("Private", playlist.ToString());
        Assert.DoesNotContain(hidden.Id.ToString("N"), playlist.ToString());

        using var xml = new MemoryStream();
        GuideExports.WriteXmlTv(xml, lineup, new Dictionary<Guid, ChannelSchedule>(), date, date.AddMinutes(1),
            _ => throw new InvalidOperationException("Redacted artwork was resolved."), includeChannelDetails: false);
        xml.Position = 0;
        var station = Assert.Single(XDocument.Load(xml).Root!.Elements("channel"));
        Assert.Equal(visible.Id.ToString("N"), station.Attribute("id")?.Value);
        Assert.Equal("PseudoTV 10", station.Element("display-name")?.Value);
        Assert.Null(station.Element("icon"));
    }

    private static ScheduleBlock Block(int id, MediaItem item, TimeOnly from, TimeOnly to) => new()
    {
        Id = Id(id), StartTime = from, EndTime = to, FixedBoundaries = true, Sources = new MediaFilter { ItemIds = [item.Id] }
    };

    private static DateTimeOffset At(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
}

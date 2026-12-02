using System.Text.Json;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class ConfigurationValidationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ScheduleSettings Settings = new() { GuideDays = 1 };

    [Fact]
    public void AChannelWithoutWatermarkSettingsRetainsAnOffDefault()
    {
        var legacy = JsonSerializer.Deserialize<ChannelDefinition>("""
            {"Id":"6b84227e-2126-4f72-85e5-79288c47a384","Name":"Fixture","Number":8}
            """)!;

        Assert.False(legacy.Watermark.Enabled);
        Assert.Equal(WatermarkPosition.TopRight, legacy.Watermark.Position);
        Assert.Empty(ConfigurationValidation.Validate(legacy));
    }

    [Theory]
    [InlineData(9, 4)]
    [InlineData(101, 21)]
    public void StationWatermarkValidatesBoundsAndPosition(int opacity, int size)
    {
        var channel = Channel() with
        {
            Watermark = new StationWatermark
            {
                Enabled = true, Position = (WatermarkPosition)99, OpacityPercent = opacity, SizePercent = size
            }
        };
        var errors = ConfigurationValidation.Validate(channel);
        Assert.Collection(errors,
            error => Assert.Equal("Station watermark position is invalid.", error),
            error => Assert.Contains("Station watermark opacity must be in the range", error),
            error => Assert.Contains("Station watermark size must be in the range", error));
        Assert.Contains("Station watermark must be an object.",
            ConfigurationValidation.Validate(channel with { Watermark = null! }));
    }

    [Theory]
    [InlineData(10, 5)]
    [InlineData(100, 20)]
    public void StationWatermarkAcceptsBoundarySettings(int opacity, int size)
    {
        var channel = Channel() with
        {
            Watermark = new StationWatermark
            {
                Enabled = true, Position = WatermarkPosition.BottomLeft, OpacityPercent = opacity, SizePercent = size
            }
        };
        Assert.Empty(ConfigurationValidation.Validate(channel));
    }

    [Fact]
    public void SchedulerRejectsMalformedPlaybackAndUnscopedFillerRules()
    {
        var rules = JsonSerializer.Deserialize<ChannelRules>("""
            {
              "Order": 120,
              "MinimumRepeatMinutes": 10081,
              "GenreWeight": { "Keyword": " ", "Multiplier": 4 },
              "Fillers": {
                "MidRollAfterMinutes": 0,
                "Pools": [
                  { "Position": 90 },
                  { "Position": 1, "EveryNthProgramme": 0, "MaximumSeconds": 3601 }
                ]
              }
            }
            """)!;

        var rejected = Assert.Throws<ArgumentException>(() => Scheduler.Extend(Channel(), rules,
            [Media(1, "Fixture film")], null, Settings, Now));

        Assert.Equal("defaults", rejected.ParamName);
        Assert.Contains("Rules playback order is invalid.", rejected.Message);
        Assert.Contains("Rules minimum repeat minutes must be in the range", rejected.Message);
        Assert.Contains("Rules genre weight keyword contains an invalid label.", rejected.Message);
        Assert.Contains("Rules genre weight multiplier must be in the range", rejected.Message);
        Assert.Contains("Rules mid-roll position must be in the range", rejected.Message);
        Assert.Contains("Rules filler pool position is invalid.", rejected.Message);
        Assert.Contains("Rules filler media requires explicit source IDs.", rejected.Message);
        Assert.Contains("Rules filler frequency must be in the range", rejected.Message);
        Assert.Contains("Rules maximum filler seconds must be in the range", rejected.Message);
    }

    [Fact]
    public void SchedulerRejectsUnknownCalendarValuesAndDuplicateBlockIds()
    {
        var block = new ScheduleBlock
        {
            Id = Id(701), StartTime = new(20, 0), EndTime = new(22, 0), Priority = 1001, Month = 13,
            DayOfMonth = 0, Days = [(DayOfWeek)7], Holiday = (Holiday)99,
            FirstDate = new(2026, 12, 31), LastDate = new(2026, 12, 1), Rules = null!
        };
        var channel = Channel() with { Blocks = [block, block with { Priority = 0 }] };

        var rejected = Assert.Throws<ArgumentException>(() => Scheduler.Extend(channel, new ChannelRules(),
            [Media(1, "Fixture film")], null, Settings, Now));

        Assert.Equal("channel", rejected.ParamName);
        Assert.Contains("Each schedule block requires a unique ID.", rejected.Message);
        Assert.Contains("Block priority must be in the range", rejected.Message);
        Assert.Contains("Block month must be in the range", rejected.Message);
        Assert.Contains("Block day must be in the range", rejected.Message);
        Assert.Contains("Block days must be valid days of the week.", rejected.Message);
        Assert.Contains("Block holiday is invalid.", rejected.Message);
        Assert.Contains("Block date range is reversed.", rejected.Message);
        Assert.Contains("Block rules must be an object.", rejected.Message);
    }

    [Fact]
    public void BlockAndFillerCollectionsAcceptTheirLimitAndRejectTheNextEntry()
    {
        var blocks = Enumerable.Range(1, 64).Select(index => new ScheduleBlock
        {
            Id = Id(index), StartTime = new(1, 0), EndTime = new(2, 0)
        }).ToArray();
        var pool = new FillerPool { Sources = new MediaFilter { RequiredLibraryIds = [Id(99)] } };
        var fillers = new FillerSettings { Pools = Enumerable.Repeat(pool, 16).ToArray() };
        var channel = Channel() with { Blocks = blocks, Rules = new ChannelRules { Fillers = fillers } };

        Assert.Empty(ConfigurationValidation.Validate(channel));
        Assert.Contains("A channel supports up to 64 schedule blocks.",
            ConfigurationValidation.Validate(channel with { Blocks = [.. blocks, blocks[0] with { Id = Id(65) }] }));
        Assert.Contains("Rules supports up to 16 filler pools.", ConfigurationValidation.Validate(channel.Rules with
        {
            Fillers = fillers with { Pools = [.. fillers.Pools, pool] }
        }));
    }

    [Fact]
    public void LibraryFiltersRejectOversizedCollectionsAndMalformedMetadataBeforeScheduling()
    {
        var collections = Enumerable.Range(1, 10_000).Select(Id).ToArray();
        var filter = new MediaFilter { CollectionIds = collections };
        Assert.Empty(ConfigurationValidation.Validate(filter));
        var invalid = filter with
        {
            CollectionIds = [.. collections, Id(10_001)], PlaylistIds = [Guid.Empty], Kinds = [(MediaKind)90],
            IncludeGenres = ["Family\n"], MinimumYear = 2020, MaximumYear = 1990
        };

        var rejected = Assert.Throws<ArgumentException>(() => Scheduler.Extend(Channel() with { Sources = invalid },
            new ChannelRules(), [Media(1, "Fixture film")], null, Settings, Now));

        Assert.Equal("channel", rejected.ParamName);
        Assert.Contains("Channel sources collection IDs must contain no more than 10,000 valid IDs.", rejected.Message);
        Assert.Contains("Channel sources playlist IDs must contain no more than 10,000 valid IDs.", rejected.Message);
        Assert.Contains("Channel sources media types contains invalid media types.", rejected.Message);
        Assert.Contains("Channel sources included genres must contain no more than 128 valid labels.", rejected.Message);
        Assert.Contains("Channel sources contains a reversed range.", rejected.Message);
    }

    [Fact]
    public void SchedulerRejectsAnUnknownTimeZoneAndAnOversizedGuideBudget()
    {
        var settings = Settings with { TimeZoneId = "PseudoTV/Unavailable", MaximumEntriesPerChannel = 100_001 };

        var rejected = Assert.Throws<ArgumentException>(() => Scheduler.Extend(Channel(), new ChannelRules(),
            [Media(1, "Fixture film")], null, settings, Now));

        Assert.Equal("settings", rejected.ParamName);
        Assert.Contains("Schedule time zone must be a valid system time zone.", rejected.Message);
        Assert.Contains("Maximum schedule entries per channel must be in the range", rejected.Message);
    }
}

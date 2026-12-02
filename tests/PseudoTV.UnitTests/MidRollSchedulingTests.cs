using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class MidRollSchedulingTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 20, 0, 0, TimeSpan.Zero);
    private static readonly MediaItem Movie = Media(901, "Feature", 2);
    private static readonly MediaItem Bumper = Media(902, "Station break") with { Duration = TimeSpan.FromSeconds(12) };

    [Fact]
    public void MidRollKeepsTheFeatureClockAndResumesTheSameProgramme()
    {
        var schedule = Schedule(BreakRules(1));
        var entries = schedule.Programmes.Take(3).ToArray();

        Assert.Equal(
            [(Movie.Id, ProgrammeKind.Media), (Bumper.Id, ProgrammeKind.Filler), (Movie.Id, ProgrammeKind.Media)],
            entries.Select(entry => (entry.MediaId!.Value, entry.Kind)));
        Assert.Equal(TimeSpan.FromSeconds(60), entries[0].End - entries[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(12), entries[1].End - entries[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(60), entries[2].End - entries[2].Start);
        Assert.Equal(entries[0].End, entries[1].Start);
        Assert.Equal(entries[1].End, entries[2].Start);
        Assert.Equal(Start.AddSeconds(132), entries[2].End);
        Assert.Equal(TimeSpan.FromSeconds(68), entries[2].PositionAt(Start.AddSeconds(80)));
        Assert.Equal(entries[0].Sequence, entries[2].Sequence);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public void MidRollRequiresAnExplicitInsertionPointInsideTheProgramme(int? minutes)
    {
        var entry = Schedule(BreakRules(minutes)).Programmes[0];

        Assert.Equal(Movie.Id, entry.MediaId);
        Assert.Equal(Movie.Duration, entry.End - entry.Start);
        Assert.Equal(TimeSpan.Zero, entry.MediaOffset);
    }

    private static ChannelSchedule Schedule(ChannelRules rules) =>
        Scheduler.Extend(Channel() with
        {
            Sources = new MediaFilter { ItemIds = [Movie.Id] },
            Rules = rules
        }, new ChannelRules(), [Movie, Bumper], null, new ScheduleSettings { GuideDays = 1 }, Start);

    private static ChannelRules BreakRules(int? minutes) => new()
    {
        Fillers = new FillerSettings
        {
            MidRollAfterMinutes = minutes,
            Pools =
            [
                new FillerPool
                {
                    Position = FillerPosition.MidRoll,
                    Sources = new MediaFilter { ItemIds = [Bumper.Id] },
                    MaximumSeconds = 12
                }
            ]
        }
    };
}

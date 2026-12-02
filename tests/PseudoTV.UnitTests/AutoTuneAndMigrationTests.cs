using Jellyfin.Plugin.PseudoTV.Migration;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class AutoTuneAndMigrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AutoTunePreservesRenamedChannelsAndUsesOnlyEligibleLibraryItems()
    {
        var media = new[]
        {
            Media(1, "First", 70) with { Genres = ["Action"], ArtworkItemId = Id(55) },
            Media(2, "Second", 70) with { Genres = ["Action"] },
            Media(3, "Third", 70) with { Genres = ["Drama"], LibraryId = Id(51) },
            Media(4, "Another", 70) with { Genres = ["Horror"] }
        };
        var manual = Channel() with { Number = 100 };
        var options = new AutoTuneOptions
        {
            MinimumItems = 2, MinimumMinutes = 130, MaximumChannels = 6, StartingNumber = 100, NumberStep = 5,
            IncludedLibraries = [Id(99)], ExcludedGenres = ["Horror"], IncludedKinds = [MediaKind.Movie],
            NamePrefix = "Test ", NameSuffix = " TV"
        };
        var generated = AutoTune.Generate(media, options, [manual], Now);
        Assert.Equal(new[] { 100, 105, 110 }, generated.Select(channel => channel.Number));
        var genre = Assert.Single(generated, channel => channel.Sources.IncludeGenres.Contains("Action"));
        Assert.Equal("Test Action Movies TV", genre.Name);
        Assert.Equal(Id(55), genre.LogoItemId);
        Assert.Equal(new[] { Id(1), Id(2) }, genre.Sources.Select(media, Now).Select(item => item.Id));
        Assert.Equal(generated.Select(channel => channel.Id), AutoTune.Generate(media.Reverse().ToArray(), options, [manual], Now).Select(channel => channel.Id));

        var edited = genre with { Name = "My action station", Number = 42, Enabled = false };
        var repeated = AutoTune.Generate(media, options, [manual, edited], Now);
        Assert.Equal(edited, repeated.Single(channel => channel.Id == edited.Id));
        Assert.Equal(3, repeated.Length);
        Assert.Empty(AutoTune.Generate(media, options with { MinimumMinutes = 150 }, [], Now));
    }

    [Fact]
    public void KodiImportDistinguishesLegacyVisibilityAndAmbiguousRule()
    {
        var document = """
            {"uuid":"fixture","channels":[{"id":"test","name":"Example","number":7,"group":["Cinema"],
              "path":["/media/movies"],"rules":{"505":{"values":{"0":true}}}}]}
            """;
        var legacy = KodiMigration.Preview(document, null, KodiRuleDialect.Legacy, Resolve);
        Assert.Empty(legacy.Issues);
        Assert.False(legacy.Channels[0].ShowInGuide);
        Assert.True(legacy.Channels[0].Enabled);
        Assert.Equal([Id(99)], legacy.Channels[0].Sources.LibraryIds);

        var automatic = KodiMigration.Preview(document, null, KodiRuleDialect.Auto, Resolve);
        Assert.Equal(legacy.Channels[0].Id, automatic.Channels[0].Id);
        Assert.Contains(automatic.Issues, issue => issue.Code == "RuleDialect");
        Assert.False(automatic.Channels[0].Enabled);
    }

    [Fact]
    public void KodiImportNeverResolvesRemoteOrUnknownPathAndReportsItsUnsupportedRule()
    {
        var document = """
            {"channels":[{"name":"Example","number":7,"path":["/media/movies","plugin://local/items","/media/missing"],
              "rules":{"1200":{"values":{"0":"https://example.test/"}}}}]}
            """;
        var preview = KodiMigration.Preview(document, "<settings><setting id=\"Max_Days\">7</setting></settings>",
            KodiRuleDialect.Nightly, paths =>
            {
                Assert.Equal(new[] { "/media/movies", "/media/missing" }, paths);
                return Resolve(paths);
            });
        Assert.Equal(7, preview.Settings.GuideDays);
        Assert.False(preview.Channels[0].Enabled);
        Assert.Equal(2, preview.Issues.Count(issue => issue.Code == "ChannelSource"));
        Assert.Contains(preview.Issues, issue => issue.Code == "RuleUnsupported");
    }

    private static IReadOnlyDictionary<string, KodiSourceMatch[]> Resolve(IReadOnlyList<string> _) =>
        new Dictionary<string, KodiSourceMatch[]> { ["/media/movies"] = [new(Id(99), KodiSourceKind.Library)] };
}

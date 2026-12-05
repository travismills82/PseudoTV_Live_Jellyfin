using Jellyfin.Plugin.PseudoTV.Migration;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class AutoTuneAndMigrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AutotuneDefaultsStartAtOneAndPermitUpTo250Channels()
    {
        var options = new AutoTuneOptions();
        var media = new[] { Media(1, "First", 70), Media(2, "Second", 80), Media(3, "Third", 90) };
        var channels = AutoTune.Generate(media, options, [], Now);

        Assert.Equal(250, options.MaximumChannels);
        Assert.Equal(1, channels[0].Number);
    }

    [Fact]
    public void LoweringAutomaticLimitPausesExcessChannelsAndRaisingItRestoresTheirSettings()
    {
        var automatic = Enumerable.Range(1, 412).Select(number => Channel() with
        {
            Id = Id(number),
            Number = number,
            AutoKey = $"test/{number}",
            Enabled = number != 2,
            Name = $"Customized channel {number}",
            LogoItemId = Id(900)
        }).ToArray();
        var manual = Channel() with { Id = Id(901), Number = 950 };
        var lineup = automatic.Reverse().Append(manual).ToArray();

        var limited = AutoTune.ActiveChannels(lineup, 300);
        var expected = automatic.Where(channel => channel.Enabled && channel.Number <= 301).Append(manual);
        Assert.Equal(expected, limited);
        Assert.Equal(expected, limited);
        Assert.Equal(automatic.Where(channel => channel.Enabled).Append(manual), AutoTune.ActiveChannels(lineup, 412));
    }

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
            NamePrefix = "Test ", NameSuffix = " TV", SkipDuplicateLineups = false
        };
        var generated = AutoTune.Generate(media, options, [manual], Now);
        Assert.Equal(new[] { 100, 105, 110 }, generated.Select(channel => channel.Number));
        var genre = Assert.Single(generated, channel => channel.Sources.IncludeGenres.Contains("Action"));
        Assert.Equal("Test Action Movies TV", genre.Name);
        Assert.Null(genre.LogoItemId);
        Assert.Equal(new[] { Id(1), Id(2) }, genre.Sources.Select(media, Now).Select(item => item.Id));
        Assert.Equal(generated.Select(channel => channel.Id), AutoTune.Generate(media.Reverse().ToArray(), options, [manual], Now).Select(channel => channel.Id));

        var edited = genre with { Name = "My action station", Number = 42, Enabled = false };
        var repeated = AutoTune.Generate(media, options, [manual, edited], Now);
        Assert.Equal(edited, repeated.Single(channel => channel.Id == edited.Id));
        Assert.Equal(3, repeated.Length);
        Assert.Empty(AutoTune.Generate(media, options with { MinimumMinutes = 150 }, [], Now));
    }

    [Fact]
    public void MixedAutotuneOnlyCreatesGenreStationsWithBothMoviesAndEpisodes()
    {
        var actionMovie = Media(1, "Film", 90) with { Genres = ["Action", "Drama"] };
        var actionEpisode = Media(2, "Episode", 45) with { Kind = MediaKind.Episode, Genres = ["action"] };
        var movieOnly = Media(3, "Another Film", 90) with { Genres = ["Drama"] };
        var musicVideo = Media(4, "Video", 5) with { Kind = MediaKind.MusicVideo, Genres = ["Action"] };
        var library = new[] { actionMovie, actionEpisode, movieOnly, musicVideo };
        var options = new AutoTuneOptions { MinimumItems = 2, MinimumMinutes = 60, MaximumChannels = 30 };

        var channels = AutoTune.Generate(library, options, [], Now);
        var mixedGenre = Assert.Single(channels, channel => channel.AutoKey == "mixed/genre/ACTION");
        Assert.Equal(new[] { actionMovie.Id, actionEpisode.Id },
            mixedGenre.Sources.Select(library, Now).Select(item => item.Id));
        Assert.DoesNotContain(channels, channel => channel.AutoKey == "mixed/genre/DRAMA");
        Assert.DoesNotContain(AutoTune.Generate(library, options with { IncludedKinds = [MediaKind.Movie] }, [], Now),
            channel => channel.Group == "Mixed");
    }

    [Fact]
    public void AutotunePreviewMatchesApplicationAndPreservesCustomChannels()
    {
        var media = new[] { Media(1, "First", 70), Media(2, "Second", 90) };
        var existing = AutoTune.Generate(media, new AutoTuneOptions { MinimumItems = 2, MaximumChannels = 1 }, [], Now);
        existing[0] = existing[0] with { Name = "Customized", Number = 24 };
        var options = new AutoTuneOptions { MinimumItems = 2, MaximumChannels = 3 };
        var preview = AutoTune.Preview(media, options, existing, Now);
        Assert.Contains(preview.Decisions, decision => decision.Disposition == "Keep");
        Assert.Contains(preview.Decisions, decision => decision.Disposition == "Skip");
        Assert.Equal(AutoTune.Generate(media, options, existing, Now).Select(channel => channel.Id),
            preview.Channels.Select(channel => channel.Id));
        Assert.Contains(preview.Channels, channel => channel.Name == "Customized" && channel.Number == 24);
    }

    [Fact]
    public void MigratedGenreWeightsIncreaseAirtimeWhileRepeatProtectionStillApplies()
    {
        var document = """
            {"channels":[{"name":"Weighted","number":7,"path":["/media/movies"],
              "rules":{"705":{"values":{"0":"Science","1":3}}}}]}
            """;
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, Resolve);
        var channel = Assert.Single(preview.Channels);
        Assert.Empty(preview.Issues);
        var stock = Media(1, "A standard movie", 10);
        var featured = Media(2, "B featured movie", 10) with { Genres = ["Science Fiction"] };
        var defaults = new ChannelRules { Order = PlaybackOrder.Sequential };
        var settings = new ScheduleSettings { GuideDays = 1 };
        var weighted = Scheduler.Extend(channel, defaults, [stock, featured], null, settings, Now);
        Assert.Equal(new[] { stock.Id, featured.Id, featured.Id, featured.Id },
            weighted.Programmes.Take(4).Select(item => item.MediaId!.Value));

        var spaced = Scheduler.Extend(channel with
        {
            Rules = channel.Rules with { MinimumRepeatMinutes = 30 }
        }, defaults, [stock, featured], null, settings, Now);
        Assert.NotEqual(spaced.Programmes[1].MediaId, spaced.Programmes[2].MediaId);
        var once = Scheduler.Extend(channel with
        {
            Rules = channel.Rules with { Repeat = false }
        }, defaults, [stock, featured], null, settings, Now);
        Assert.Equal(2, once.Programmes.Count(programme => programme.MediaId.HasValue));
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
    public void KodiImportMapsNightlyGuideRulesWithoutChangingTheNativeChannel()
    {
        var document = """
            {"channels":[{"name":"Example","number":7,"group":["Cinema"],"path":["/media/movies"],
              "rules":{"1101":{"values":{"0":" Kids | | Music | kids "}},
                       "1103":{"values":{"0":"100"}},"1104":{"values":{"0":" Films & Friends "}}}}]}
            """;
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Auto, Resolve);
        Assert.Empty(preview.Issues);
        var channel = Assert.Single(preview.Channels);
        Assert.True(channel.Enabled);
        Assert.True(channel.ShowInGuide);
        Assert.Equal("Example", channel.Name);
        Assert.Equal(7, channel.Number);
        Assert.Equal("Cinema", channel.Group);
        var export = Assert.IsType<ChannelExportRules>(channel.ExportRules);
        Assert.Equal(["Kids", "Music"], export.HiddenGroups);
        Assert.Equal(100, export.PlaylistStartNumber);
        Assert.Equal("Films & Friends", export.Label);
    }

    [Theory]
    [InlineData(1101, "[]")]
    [InlineData(1102, "\"/media/logo.png\"")]
    [InlineData(1103, "1000")]
    [InlineData(1104, "\"Station\\u0001Name\"")]
    public void KodiImportReportsUnsupportedExportOptions(int id, string option)
    {
        var document = FormattableString.Invariant($$$"""
            {"channels":[{"name":"Example","number":7,"path":["/media/movies"],
              "rules":{"{{{id}}}":{"values":{"0":{{{option}}} }} }}]}
            """);
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, Resolve);
        Assert.False(Assert.Single(preview.Channels).Enabled);
        Assert.Contains(preview.Issues, issue => issue.RuleId == id && issue.Code == (id == 1102 ? "RuleArtwork" : "RuleUnsupported"));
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

using Jellyfin.Plugin.PseudoTV.Migration;
using PseudoTV.Core;
using static PseudoTV.UnitTests.ScheduleTests;

namespace PseudoTV.UnitTests;

public sealed class KodiMigrationPathTests
{
    [Fact]
    public void MappedRootsUsePathBoundariesAndLongestMatch()
    {
        var mapper = new KodiPathMapper([
            new(@"D:\Videos", "/srv/general"),
            new("d:/videos/series/", "/srv/television"),
            new("/original/foo", "/srv/foo"),
            new("smb://NAS/Media%20Files", "/mnt/media")
        ], windowsServer: false);

        Assert.Equal("/srv/television/Show/Episode.mkv", mapper.Map(@"D:\VIDEOS\Series\Show\Episode.mkv"));
        Assert.Equal("/srv/general", mapper.Map("d:/videos/"));
        Assert.Equal("/srv/general/outside.mkv", mapper.Map(@"D:\videos\outside.mkv"));
        Assert.Null(mapper.Map(@"D:\videos2\outside.mkv"));
        Assert.Equal("/mnt/media/Movie Name.mkv", mapper.Map("smb://nas/media%20files/Movie%20Name.mkv"));
        Assert.Equal("/mnt/media/Movie Name.mkv", mapper.Map(@"\\nas\Media Files\Movie Name.mkv"));
        Assert.Equal("/srv/foo/Bar.mkv", mapper.Map("/original/foo/Bar.mkv"));
        Assert.Equal("/original/FOO/Bar.mkv", mapper.Map("/original/FOO/Bar.mkv"));
        Assert.Equal("/original/foobar/Bar.mkv", mapper.Map("/original/foobar/Bar.mkv"));
    }

    [Fact]
    public void ExplicitIndexedAliasesAreExactAndRetainNativePathFallback()
    {
        var id = Id(44);
        var mapper = new KodiPathMapper([new("/playlists/documentary.xsp", $"jellyfin:{id:D}"),
            new("/playlists", "/srv/playlists")], windowsServer: false);
        Assert.Equal($"jellyfin:{id:D}", mapper.Map("/playlists/documentary.xsp"));
        Assert.Equal("/srv/playlists/documentary.xsp/child", mapper.Map("/playlists/documentary.xsp/child"));
        Assert.Equal($"jellyfin:{id:D}", mapper.Map($"JELLYFIN:{id:N}"));
        Assert.Equal(id, KodiPathMapper.ItemId(mapper.Map("/playlists/documentary.xsp")));
    }

    [Theory]
    [InlineData("smb://nas/media/%2e%2e/file")]
    [InlineData("smb://nas/media/%2ffile")]
    [InlineData("smb://nas/media/%5cfile")]
    [InlineData("smb://nas/media/%252e%252e/file")]
    [InlineData("smb://nas/media/%ZZ")]
    [InlineData("smb://user:password@nas/media/file")]
    [InlineData("smb://user%40nas/media/file")]
    [InlineData("smb://nas/media/file?query=token")]
    [InlineData("/media/../etc/passwd")]
    [InlineData("C:\\Media\\..\\Windows")]
    [InlineData("\\\\?\\C:\\Media")]
    [InlineData("https://example.test/media")]
    [InlineData("plugin://example/media")]
    [InlineData("multipath://example/media")]
    [InlineData("jellyfin:00000000-0000-0000-0000-000000000000")]
    public void InvalidReferencesAreNeverHandedToTheIndex(string reference)
    {
        var mapper = new KodiPathMapper([new("smb://nas/media", "/media")], windowsServer: false);
        Assert.False(KodiPathMapper.IsReference(reference));
        Assert.Null(mapper.Map(reference));
    }

    [Fact]
    public void MappingsValidateBothRootsAndRejectDuplicateNetworkAliases()
    {
        Assert.Throws<ArgumentException>(() => new KodiPathMapper([new("smb://NAS/media", "/media"),
            new(@"\\nas\Media", "/other")], windowsServer: false));
        Assert.Throws<ArgumentException>(() => new KodiPathMapper([new("/exported", "https://not-a-root")], windowsServer: false));
        Assert.Null(new KodiPathMapper([], windowsServer: false).Map("smb://NAS/media/item"));
        var windows = new KodiPathMapper([new("/old", "D:\\Movies")], windowsServer: true);
        Assert.Equal("D:/Movies/Clip.mkv", windows.Map("/old/Clip.mkv"));
        Assert.Equal("D:/Movies/Clip.mkv", windows.NormalizeIndexedPath(@"d:\Movies\Clip.mkv"));
    }

    [Fact]
    public void PreviewDifferentiatesExistingNumbersFromAnUpdateToTheSameKodiId()
    {
        const string document = """
            {"uuid":"fixture","channels":[
              {"id":"first","name":"From Kodi","number":12,"path":"/movies"},
              {"id":"second","name":"Occupied number","number":13,"path":"/movies"},
              {"id":"third","name":"Next","number":14,"path":"/movies"},
              {"id":"missing","name":"Missing","number":15,"path":"/missing"}]}
            """;
        var initial = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, Resolve);
        var existing = new[] { initial.Channels[0] with { Name = "Edited locally" }, Channel() with { Number = 13 } };
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, Resolve, existing);
        Assert.Equal([KodiChannelAction.Update, KodiChannelAction.NumberConflict, KodiChannelAction.Add, KodiChannelAction.Invalid],
            preview.Decisions.Select(decision => decision.Action));
        Assert.Equal(initial.Channels[0].Id, preview.Decisions[0].Id);
        Assert.Equal("Edited locally", existing[0].Name);
        Assert.Contains(preview.Issues, issue => issue.ChannelIndex == 4 && issue.Code == "NoSources");
    }

    [Fact]
    public void PreviewMapsOnlyArtworkAndSchedulesResolvedFillersAndKnownRules()
    {
        const string document = """
            {"channels":[{"name":"Example","number":7,"path":"/movies","logo":"/bad-logo.png",
              "rules":{"502":{"values":{"0":-1,"1":100,"4":["/bumpers"]}},
                       "503":{"values":{"0":1,"1":100,"3":["/adverts"]}},
                       "505":{"values":{"0":"episode","1":"ascending"}},
                       "603":{"values":{"0":0,"1":"Horror|Comedy"}},
                       "604":{"values":{"0":1,"1":30}},
                       "1102":{"values":{"0":"/station.png"}}}}]}
            """;
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, paths =>
        {
            Assert.Contains("/station.png", paths);
            return Resolve(paths);
        });
        var channel = Assert.Single(preview.Channels);
        Assert.True(channel.Enabled);
        Assert.Equal(Id(53), channel.LogoItemId);
        Assert.Equal(PlaybackOrder.EpisodeOrder, channel.Rules.Order);
        Assert.Equal(["Horror", "Comedy"], channel.Rules.Filter!.ExcludeGenres);
        Assert.Equal(60, channel.Rules.Filter.MinimumSeconds);
        Assert.Equal([502, 503, 505, 603, 604, 1102], Assert.Single(preview.Decisions).SupportedRules);
        Assert.Equal([FillerPosition.PreRoll, FillerPosition.PostRoll], channel.Rules.Fillers!.Pools.Select(pool => pool.Position));
        Assert.Equal(Id(51), Assert.Single(channel.Rules.Fillers.Pools[0].Sources.FolderIds));
        Assert.Equal(Id(52), Assert.Single(channel.Rules.Fillers.Pools[1].Sources.FolderIds));
        Assert.Equal("Logo", Assert.Single(preview.Issues).Code);
    }

    [Fact]
    public void PartialFillerMigrationRequiresReviewAndCannotUseAnArtworkReferenceAsMedia()
    {
        const string document = """
            {"channels":[{"name":"Example","number":7,"path":["/movies","/station.png"],
              "rules":{"503":{"values":{"0":2,"1":25,"3":["/adverts"],"7":true}}}}]}
            """;
        var preview = KodiMigration.Preview(document, null, KodiRuleDialect.Nightly, Resolve);
        var channel = Assert.Single(preview.Channels);
        Assert.False(channel.Enabled);
        Assert.Empty(channel.Sources.ItemIds);
        Assert.Equal(4, Assert.Single(channel.Rules.Fillers!.Pools).EveryNthProgramme);
        Assert.Contains(preview.Issues, issue => issue.RuleId == 503 && issue.Code == "RuleFillerOptions");
    }

    [Fact]
    public void SupportedDefaultSettingsAreOptionalAndInvalidGlobalValuesAreReported()
    {
        const string xml = """
            <settings><setting id="Enable_Even">1</setting>
              <setting id="Enable_Even_Force_Episode">true</setting>
              <setting id="Enable_Fillers">false</setting>
              <setting id="Max_Days">99</setting></settings>
            """;
        var preview = KodiMigration.Preview("{\"channels\":[]}", xml, KodiRuleDialect.Auto, Resolve);
        Assert.True(preview.Settings.HasChanges);
        Assert.Equal(PlaybackOrder.InterleavedSeries, preview.Settings.Defaults.Order);
        Assert.Empty(preview.Settings.Defaults.Fillers!.Pools);
        Assert.Null(preview.Settings.GuideDays);
        Assert.True(Assert.Single(preview.Issues).IsError);
    }

    private static IReadOnlyDictionary<string, KodiSourceMatch[]> Resolve(IReadOnlyList<string> _) =>
        new Dictionary<string, KodiSourceMatch[]>
        {
            ["/movies"] = [new(Id(50), KodiSourceKind.Library)],
            ["/bumpers"] = [new(Id(51), KodiSourceKind.Folder)],
            ["/adverts"] = [new(Id(52), KodiSourceKind.Folder)],
            ["/station.png"] = [new(Id(53), KodiSourceKind.Artwork)]
        };
}

using System.Net;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.PseudoTV.Library;
using Microsoft.Extensions.Logging.Abstractions;
using PseudoTV.Core;

namespace PseudoTV.UnitTests;

public sealed class LicensedMetadataProviderTests
{
    private const string Login = """{"status":"success","data":{"token":"test-tvdb-token"}}""";
    private const string Series = """
        {"data":{"id":42,"originalNetwork":{"id":25,"name":"Fixture Network","country":"usa"},
        "latestNetwork":{"id":25},"companies":[{"id":26,"name":"Fixture Studio","companyType":{"companyTypeName":"Studio"}}]}}
        """;
    private const string Movie = """
        {"data":{"id":99,"companies":{"production":[{"id":26,"name":"Fixture Studio"}],
        "distributor":[{"id":27,"name":"Fixture Distributor"}],"network":[{"id":28,"name":"A Later Airing"}]}}}
        """;
    private const string ImdbRecord = """
        {"titleId":"tt9000001","companies":{"production":[{"company":{"id":"co9000001","name":"Fixture Studio"}}],
        "distribution":[{"company":{"id":"co9000002","name":"Fixture Distributor"}},{"isUncredited":true,"company":{"id":"co9000003","name":"Uncredited"}}],
        "miscellaneous":[{"company":{"id":"co9000004","name":"Not a studio"}}]}}
        """;

    [Fact]
    public async Task TheTvdbUsesExactTypedIdsAndKeepsCredentialsOutOfItsCache()
    {
        using var temp = new TempPath();
        var path = Path.Combine(temp.DirectoryPath, "tvdb.json");
        using var handler = new Responses(Login, Movie, Series);
        using var provider = new TvdbAffiliationProvider(path, TimeProvider.System, "license-key", "subscriber-pin", handler, TimeSpan.Zero);
        var series = new TvdbTitle(MediaKind.Episode, 42);
        var movie = new TvdbTitle(MediaKind.Movie, 99);

        var changed = await provider.RefreshAsync([movie, series], CancellationToken.None, () => true);
        Assert.True(changed.SetEquals([series, movie]));
        Assert.Equal(["/v4/login", "/v4/movies/99/extended", "/v4/series/42/extended"], handler.Paths);
        Assert.Equal([null, "test-tvdb-token", "test-tvdb-token"], handler.Bearers);
        using var login = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("license-key", login.RootElement.Text("apikey"));
        Assert.Equal("subscriber-pin", login.RootElement.Text("pin"));
        var network = Assert.Single(provider.GetCached(series));
        Assert.Equal("Fixture Network", network.Name);
        Assert.Equal("US", network.CountryCode);
        Assert.Equal(MediaAffiliationKind.OriginalNetwork, network.Kind);
        Assert.Equal([MediaAffiliationKind.ProductionStudio, MediaAffiliationKind.Distributor],
            provider.GetCached(movie).Select(claim => claim.Kind));
        var saved = File.ReadAllText(path);
        Assert.DoesNotContain("license-key", saved);
        Assert.DoesNotContain("subscriber-pin", saved);
        Assert.DoesNotContain("test-tvdb-token", saved);

        using var offline = new Responses();
        using var restarted = new TvdbAffiliationProvider(path, TimeProvider.System, "license-key", null, offline, TimeSpan.Zero);
        Assert.Equal(network, Assert.Single(restarted.GetCached(series)));
        Assert.Empty(await restarted.RefreshAsync([movie, series], CancellationToken.None, () => true));
        Assert.Empty(offline.Paths);
    }

    [Fact]
    public void TheTvdbRejectsAmbiguousSeasonHistoryAndMismatchedResponses()
    {
        var title = new TvdbTitle(MediaKind.Episode, 42);
        using var moved = JsonDocument.Parse("""{"id":42,"originalNetwork":{"id":25,"name":"Original"},"latestNetwork":{"id":26,"name":"Later"}}""");
        Assert.Empty(TvdbAffiliationProvider.Parse(title, moved.RootElement, DateTimeOffset.UtcNow));
        Assert.Throws<JsonException>(() => TvdbAffiliationProvider.Parse(title with { Id = 43 }, moved.RootElement, DateTimeOffset.UtcNow));
        Assert.Null(TvdbTitle.From(MediaKind.Episode, new Dictionary<string, string> { ["TVDB"] = "bad-id" }));
    }

    [Fact]
    public async Task TheTvdbStopsRequestsWhenSharedAccessChangesBetweenLoginAndLookup()
    {
        using var temp = new TempPath();
        using var handler = new Responses(Login);
        using var provider = new TvdbAffiliationProvider(Path.Combine(temp.DirectoryPath, "tvdb.json"), TimeProvider.System,
            "license-key", null, handler, TimeSpan.Zero);
        var title = new TvdbTitle(MediaKind.Movie, 99);
        Assert.Empty(await provider.RefreshAsync([title], CancellationToken.None, () => handler.Paths.Count == 0));
        Assert.Equal(["/v4/login"], handler.Paths);
        Assert.Empty(provider.GetCached(title));
        using var login = JsonDocument.Parse(handler.RequestBody!);
        Assert.False(login.RootElement.TryGetProperty("pin", out _));
    }

    [Fact]
    public async Task ImdbLoadsOnlyEligibleTitleCreditsAndDropsThemWhenTheExportIsRemoved()
    {
        using var temp = new TempPath();
        var path = Path.Combine(temp.DirectoryPath, "imdb.jsonl");
        using var provider = new ImdbCompanyProvider(path, NullLogger<ImdbCompanyProvider>.Instance);
        var title = Imdb("tt9000001");
        var excluded = Imdb("tt9000002");
        Assert.False(provider.Configured);
        var movie = ImdbRecord.ReplaceLineEndings("");
        await File.WriteAllTextAsync(path, movie.Replace(title.Imdb, excluded.Imdb, StringComparison.Ordinal) + "\r\n" + movie);

        Assert.True(provider.Configured);
        Assert.Empty(await provider.RefreshAsync([title], CancellationToken.None, () => false));
        Assert.Equal(title, Assert.Single(await provider.RefreshAsync([title], CancellationToken.None, () => true)));
        Assert.Empty(provider.GetCached(excluded));
        var credits = provider.GetCached(title);
        Assert.Equal(["Fixture Studio", "Fixture Distributor"], credits.Select(credit => credit.Name));
        Assert.Equal([MediaAffiliationKind.ProductionStudio, MediaAffiliationKind.Distributor], credits.Select(credit => credit.Kind));
        Assert.All(credits, credit => Assert.False(credit.IsStreamingOutlet));
        Assert.Empty(await provider.RefreshAsync([title], CancellationToken.None, () => true));

        File.Delete(path);
        Assert.Equal(title, Assert.Single(await provider.RefreshAsync([title], CancellationToken.None, () => true)));
        Assert.Empty(provider.GetCached(title));
    }

    private static ImdbTitleId Imdb(string value) => ImdbTitleId.From(new Dictionary<string, string> { ["IMDb"] = value })!;

    private sealed class Responses(params string[] responses) : HttpMessageHandler
    {
        internal List<string> Paths { get; } = [];
        internal List<string?> Bearers { get; } = [];
        internal string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = responses[Paths.Count];
            Assert.Equal("api4.thetvdb.com", request.RequestUri!.Host);
            Paths.Add(request.RequestUri.AbsolutePath);
            Bearers.Add(request.Headers.Authorization?.Parameter);
            if (request.Content is not null)
            {
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class TempPath : IDisposable
    {
        internal string DirectoryPath { get; } = Directory.CreateTempSubdirectory("pseudotv-licensed-test-").FullName;

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Jellyfin.Plugin.PseudoTV.Library;

namespace PseudoTV.UnitTests;

public sealed class TvMazeNetworkProviderTests
{
    private const string Show = """
        {"id":42,"externals":{"imdb":"tt0000001","thetvdb":99},"webChannel":{"id":25,"name":"Stream A"}}
        """;

    private const string Seasons = """
        [
          {"number":1,"network":{"id":20,"name":"Network A","country":{"code":"US"}}},
          {"number":2,"webChannel":{"id":25,"name":"Stream A"}},
          {"number":3,"network":{"id":20,"name":"Network A"},"webChannel":{"id":25,"name":"Stream A"}}
        ]
        """;

    [Fact]
    public async Task ExactIdLookupUsesSeasonAffiliationAndPersistsIt()
    {
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var cache = new TestCache();
        var handler = new FixtureHandler(Redirect("/shows/42"), Json(Show), Json(Seasons));
        using var provider = cache.Create(handler);
        var ids = Ids(("Imdb", "tt0000001"));

        Assert.Null(provider.GetCached(ids, 1));
        Assert.Equal(ids, Assert.Single(await provider.RefreshAsync([ids], CancellationToken.None)));
        Assert.Equal(
            [
                "https://api.tvmaze.com/lookup/shows?imdb=tt0000001",
                "https://api.tvmaze.com/shows/42",
                "https://api.tvmaze.com/shows/42/seasons"
            ],
            handler.Requests);

        var network = Assert.IsType<TvMazeNetworkEvidence>(provider.GetCached(ids, 1));
        Assert.Equal(new TvMazeNetworkEvidence("Network A", false, 20, "US", "https://www.tvmaze.com/shows/42",
            TvMazeNetworkScope.Season, cache.Clock.GetUtcNow()), network);
        var streaming = Assert.IsType<TvMazeNetworkEvidence>(provider.GetCached(ids, 2));
        Assert.Equal("Stream A", streaming.Name);
        Assert.True(streaming.IsStreaming);
        Assert.Null(streaming.CountryCode);
        Assert.Null(provider.GetCached(ids, 3));
        Assert.Null(provider.GetCached(ids, 4));
        Assert.Null(provider.GetCached(ids, null));

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(ownerOnly, File.GetUnixFileMode(cache.PathName));
            File.SetUnixFileMode(cache.PathName, ownerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        var restartedHandler = new FixtureHandler();
        using var restarted = cache.Create(restartedHandler);
        Assert.Equal(network, restarted.GetCached(ids, 1));
        Assert.Empty(await restarted.RefreshAsync([ids], CancellationToken.None));
        Assert.Empty(restartedHandler.Requests);
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(ownerOnly, File.GetUnixFileMode(cache.PathName));
        }
    }

    [Fact]
    public async Task SeriesFallbackRequiresNoConflictingSeasonEvidence()
    {
        using var cache = new TestCache();
        var handler = new FixtureHandler(Json(Show),
            Json("""[{"number":1,"webChannel":{"id":25,"name":"Stream A"}}]"""));
        using var provider = cache.Create(handler);
        var ids = Ids(("TvMaze", "42"));

        await provider.RefreshAsync([ids], CancellationToken.None);
        Assert.Equal(TvMazeNetworkScope.Season, provider.GetCached(ids, 1)?.Scope);
        Assert.Equal(TvMazeNetworkScope.Series, provider.GetCached(ids, null)?.Scope);
        Assert.Null(provider.GetCached(ids, 0));
        Assert.Null(provider.GetCached(ids, 5));
    }

    [Fact]
    public async Task MissingAndConflictingStableIdsAreNegativeCached()
    {
        using var cache = new TestCache();
        using var first = cache.Create(new FixtureHandler(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var missing = Ids(("Tvdb", "10"));
        Assert.Empty(await first.RefreshAsync([missing], CancellationToken.None));

        var handler = new FixtureHandler(new HttpResponseMessage(HttpStatusCode.NotFound), Json(Show));
        using var restarted = cache.Create(handler);
        Assert.Empty(await restarted.RefreshAsync([missing], CancellationToken.None));
        Assert.Empty(handler.Requests);

        cache.Clock.Advance(TimeSpan.FromHours(25));
        Assert.Empty(await restarted.RefreshAsync([missing], CancellationToken.None));
        Assert.Equal("https://api.tvmaze.com/lookup/shows?thetvdb=10", Assert.Single(handler.Requests));

        var conflicting = Ids(("Tvmaze", "42"), ("Imdb", "tt0000002"));
        Assert.Empty(await restarted.RefreshAsync([conflicting], CancellationToken.None));
        Assert.Null(restarted.GetCached(conflicting, 1));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RateLimitBackoffIsPersistedAndExpiredEvidenceIsReported()
    {
        using var cache = new TestCache();
        var ids = Ids(("TvMaze", "42"));
        using var original = cache.Create(new FixtureHandler(Json(Show), Json(Seasons)));
        Assert.Single(await original.RefreshAsync([ids], CancellationToken.None));
        cache.Clock.Advance(TimeSpan.FromDays(31));

        var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(20));
        var handler = new FixtureHandler(throttled);
        using var provider = cache.Create(handler);
        Assert.Null(provider.GetCached(ids, 1));
        Assert.Equal(ids, Assert.Single(await provider.RefreshAsync([ids], CancellationToken.None)));
        Assert.Single(handler.Requests);

        var restartedHandler = new FixtureHandler(Json(Show), Json(Seasons));
        using var restarted = cache.Create(restartedHandler);
        Assert.Empty(await restarted.RefreshAsync([ids], CancellationToken.None));
        Assert.Empty(restartedHandler.Requests);
        cache.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(ids, Assert.Single(await restarted.RefreshAsync([ids], CancellationToken.None)));
        Assert.NotNull(restarted.GetCached(ids, 1));
    }

    [Fact]
    public async Task LookupRedirectOutsideTheDocumentedApiIsIgnoredDuringBackoff()
    {
        using var cache = new TestCache();
        var handler = new FixtureHandler(Redirect("https://example.org/shows/42"));
        using var provider = cache.Create(handler);
        var ids = Ids(("Imdb", "tt0000001"));

        Assert.Empty(await provider.RefreshAsync([ids], CancellationToken.None));
        Assert.Empty(await provider.RefreshAsync([ids], CancellationToken.None));
        Assert.Equal("https://api.tvmaze.com/lookup/shows?imdb=tt0000001", Assert.Single(handler.Requests));
        Assert.Null(provider.GetCached(ids, 1));
    }

    [Fact]
    public async Task ExpiredNegativesDoNotStarveLaterSeriesAfterRestart()
    {
        using var cache = new TestCache();
        var ids = Enumerable.Range(101, 25).Select(number =>
            Ids(("TvMaze", number.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToArray();
        var firstHandler = Missing();
        using var first = cache.Create(firstHandler);
        Assert.Empty(await first.RefreshAsync(ids, CancellationToken.None));
        Assert.Equal(24, firstHandler.Requests.Count);
        Assert.DoesNotContain("https://api.tvmaze.com/shows/125", firstHandler.Requests);

        cache.Clock.Advance(TimeSpan.FromDays(1));
        var restartedHandler = Missing();
        using var restarted = cache.Create(restartedHandler);
        Assert.Empty(await restarted.RefreshAsync(ids, CancellationToken.None));
        Assert.Equal("https://api.tvmaze.com/shows/125", restartedHandler.Requests[0]);

        static FixtureHandler Missing() => new(Enumerable.Range(0, 24)
            .Select(_ => new HttpResponseMessage(HttpStatusCode.NotFound)).ToArray());
    }

    [Fact]
    public async Task AuthorizationLossBetweenLookupAndSeriesPreventsFurtherRequests()
    {
        using var cache = new TestCache();
        var handler = new FixtureHandler(Redirect("/shows/42"), Redirect("/shows/42"), Json(Show), Json(Seasons));
        using var provider = cache.Create(handler);
        var ids = Ids(("Imdb", "tt0000001"));

        Assert.Empty(await provider.RefreshAsync([ids], CancellationToken.None, () => handler.Requests.Count == 0));
        Assert.Equal("https://api.tvmaze.com/lookup/shows?imdb=tt0000001", Assert.Single(handler.Requests));
        Assert.Null(provider.GetCached(ids, 1));

        Assert.Equal(ids, Assert.Single(await provider.RefreshAsync([ids], CancellationToken.None, () => true)));
        Assert.NotNull(provider.GetCached(ids, 1));
    }

    [Fact]
    public async Task CancelledRequestLeavesPreviousCacheReadable()
    {
        using var cache = new TestCache();
        var ids = Ids(("TvMaze", "42"));
        using var initial = cache.Create(new FixtureHandler(Json(Show), Json(Seasons)));
        await initial.RefreshAsync([ids], CancellationToken.None);
        var expected = initial.GetCached(ids, 1);
        using var cancellation = new CancellationTokenSource();
        var handler = new FixtureHandler();
        using var provider = cache.Create(handler);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.RefreshAsync([Ids(("TvMaze", "43"))], cancellation.Token));
        Assert.Empty(handler.Requests);
        Assert.NotNull(expected);
        Assert.Equal(expected, provider.GetCached(ids, 1));
    }

    [Fact]
    public void ProviderIdentifiersAcceptOnlyValidatedIds()
    {
        Assert.Null(TvMazeSeriesIds.From(new Dictionary<string, string>
        {
            ["Tvmaze"] = "42/other",
            ["Tvdb"] = "0",
            ["Imdb"] = "tt000000１",
            ["name"] = "Fixture name"
        }));

        Assert.Null(TvMazeSeriesIds.From(new Dictionary<string, string>
        {
            ["Tvmaze"] = "41",
            ["TVMAZE"] = "42"
        }));
    }

    private static TvMazeSeriesIds Ids(params (string Name, string Value)[] values) =>
        Assert.IsType<TvMazeSeriesIds>(TvMazeSeriesIds.From(values.ToDictionary(value => value.Name, value => value.Value)));

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };

    private sealed class FixtureHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        internal List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        internal void Advance(TimeSpan elapsed) => _now += elapsed;
    }

    private sealed class TestCache : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "pseudotv-tvmaze-tests",
            Guid.NewGuid().ToString("N"));
        internal TestClock Clock { get; } = new();
        internal string PathName => Path.Combine(_directory, "cache.json");

        internal TvMazeNetworkProvider Create(FixtureHandler handler) =>
            new(PathName, Clock, handler, TimeSpan.Zero);

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}

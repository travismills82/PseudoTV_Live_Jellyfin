using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jellyfin.Plugin.PseudoTV.Library;

namespace PseudoTV.UnitTests;

public sealed class WikidataDistributorProviderTests
{
    private const string First = "tt0000001";
    private const string Second = "tt0000002";

    [Fact]
    public async Task RequiresExactSingleWorkAndExplicitStreamingClass()
    {
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var fixture = new Fixture();
        if (OperatingSystem.IsLinux())
        {
            // An interrupted older write can leave a readable staging file behind.
            Directory.CreateDirectory(Path.GetDirectoryName(fixture.PathName)!);
            await File.WriteAllTextAsync(fixture.PathName + ".pending", "stale");
            File.SetUnixFileMode(fixture.PathName + ".pending", ownerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        var handler = new Handler(Results(
            Row(First, "Q42", "Q25", "Streaming outlet", streaming: true),
            Row(First, "Q42", "Q19", "Physical releases"),
            Row(First, "Q42", "Q23", null),
            Row(Second, "Q77", "Q19", "Physical releases"),
            Row(Second, "Q78", null, null)));
        using var provider = fixture.Create(handler);
        var first = Id(First);
        var second = Id(Second);

        Assert.Equal(first, Assert.Single(await provider.RefreshAsync([first, second], CancellationToken.None)));
        Assert.Empty(provider.GetCached(second));
        var found = provider.GetCached(first);
        Assert.Collection(found,
            item => Assert.Equal(new WikidataDistributorEvidence("Physical releases", "Q19",
                "https://www.wikidata.org/wiki/Q42", fixture.Clock.GetUtcNow(), false), item),
            item => Assert.Equal(new WikidataDistributorEvidence("Streaming outlet", "Q25",
                "https://www.wikidata.org/wiki/Q42", fixture.Clock.GetUtcNow(), true), item));

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://query.wikidata.org/sparql", request.GetLeftPart(UriPartial.Path));
        var query = Uri.UnescapeDataString(request.Query);
        Assert.Contains("VALUES ?imdb { \"tt0000001\" \"tt0000002\" }", query, StringComparison.Ordinal);
        Assert.Contains("wdt:P750", query, StringComparison.Ordinal);
        Assert.Contains("wdt:P31 wd:Q59152282", query, StringComparison.Ordinal);

        Assert.False(File.Exists(fixture.PathName + ".pending"));
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(ownerOnly, File.GetUnixFileMode(fixture.PathName));
            File.SetUnixFileMode(fixture.PathName, ownerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        var restartedHandler = new Handler();
        using var restarted = fixture.Create(restartedHandler);
        Assert.Equal(found, restarted.GetCached(first));
        Assert.Empty(await restarted.RefreshAsync([first, second], CancellationToken.None));
        Assert.Empty(restartedHandler.Requests);
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(ownerOnly, File.GetUnixFileMode(fixture.PathName));
        }
    }

    [Fact]
    public async Task NegativeEntryExpiresAndReportsNewEvidence()
    {
        using var fixture = new Fixture();
        var handler = new Handler(Results(), Results(Row(First, "Q42", "Q19", "Physical releases")));
        using var provider = fixture.Create(handler);
        var id = Id(First);

        Assert.Empty(await provider.RefreshAsync([id], CancellationToken.None));
        Assert.Empty(await provider.RefreshAsync([id], CancellationToken.None));
        Assert.Single(handler.Requests);
        fixture.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(id, Assert.Single(await provider.RefreshAsync([id], CancellationToken.None)));
        Assert.Single(provider.GetCached(id));
    }

    [Fact]
    public async Task RetryAfterAndPositiveExpiryPersistAcrossRestart()
    {
        using var fixture = new Fixture();
        var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(3));
        var handler = new Handler(Results(Row(First, "Q42", "Q19", "Physical releases")), throttled);
        using var provider = fixture.Create(handler);
        var id = Id(First);

        Assert.Single(await provider.RefreshAsync([id], CancellationToken.None));
        fixture.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal(id, Assert.Single(await provider.RefreshAsync([id], CancellationToken.None)));
        Assert.Empty(provider.GetCached(id));

        var restartedHandler = new Handler(Results());
        using var restarted = fixture.Create(restartedHandler);
        Assert.Empty(await restarted.RefreshAsync([id], CancellationToken.None));
        Assert.Empty(restartedHandler.Requests);
        fixture.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Empty(await restarted.RefreshAsync([id], CancellationToken.None));
        Assert.Single(restartedHandler.Requests);
    }

    [Fact]
    public async Task RejectsTruncatedResultsAndBoundsBatch()
    {
        using var fixture = new Fixture();
        var handler = new Handler(Results(Enumerable.Repeat(Row(First, "Q42", "Q19", "A"), 513).ToArray()));
        using var provider = fixture.Create(handler);
        var ids = Enumerable.Range(1, 36).Select(number => Id(FormattableString.Invariant($"tt{number:D7}"))).ToArray();

        Assert.Empty(await provider.RefreshAsync(ids, CancellationToken.None));
        Assert.Empty(provider.GetCached(ids[0]));
        Assert.Empty(await provider.RefreshAsync(ids, CancellationToken.None));
        var query = Uri.UnescapeDataString(Assert.Single(handler.Requests).Query);
        Assert.Contains("\"tt0000032\"", query, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tt0000033\"", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpiredNegativesDoNotStarveLaterMoviesAfterRestart()
    {
        using var fixture = new Fixture();
        var ids = Enumerable.Range(1, 36).Select(number => Id(FormattableString.Invariant($"tt{number:D7}"))).ToArray();
        var handler = new Handler(Results());
        using var original = fixture.Create(handler);
        Assert.Empty(await original.RefreshAsync(ids, CancellationToken.None));
        Assert.DoesNotContain("\"tt0000033\"", Uri.UnescapeDataString(Assert.Single(handler.Requests).Query), StringComparison.Ordinal);

        fixture.Clock.Advance(TimeSpan.FromDays(3));
        var restartedHandler = new Handler(Results());
        using var restarted = fixture.Create(restartedHandler);
        Assert.Empty(await restarted.RefreshAsync(ids, CancellationToken.None));
        var query = Uri.UnescapeDataString(Assert.Single(restartedHandler.Requests).Query);
        Assert.Contains("VALUES ?imdb { \"tt0000033\" \"tt0000034\"", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefusesToSendWithoutValidIdsOrAfterCancellation()
    {
        using var fixture = new Fixture();
        var handler = new Handler();
        using var provider = fixture.Create(handler);
        var titleAndInvalidId = new Dictionary<string, string> { ["Title"] = "Fixture title", ["Imdb"] = "tt000001;" };
        var contradictoryIds = new Dictionary<string, string> { ["Imdb"] = First, ["IMDB"] = Second };
        Assert.Null(WikidataMovieId.From(titleAndInvalidId));
        Assert.Null(WikidataMovieId.From(contradictoryIds));
        Assert.Empty(await provider.RefreshAsync([], CancellationToken.None));

        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.RefreshAsync([Id(First)], aborted.Token));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RechecksAuthorizationImmediatelyBeforeOutboundBatch()
    {
        using var fixture = new Fixture();
        var handler = new Handler(Results(Row(First, "Q42", "Q19", "Physical releases")));
        using var provider = fixture.Create(handler);
        var checks = 0;
        var id = Id(First);

        Assert.Empty(await provider.RefreshAsync([id], CancellationToken.None, () => ++checks < 2));
        Assert.Empty(handler.Requests);
        Assert.Empty(provider.GetCached(id));

        Assert.Equal(id, Assert.Single(await provider.RefreshAsync([id], CancellationToken.None, () => true)));
        Assert.Single(handler.Requests);
    }

    private static WikidataMovieId Id(string value) =>
        Assert.IsType<WikidataMovieId>(WikidataMovieId.From(new Dictionary<string, string> { ["Imdb"] = value }));

    private static HttpResponseMessage Results(params Dictionary<string, object>[] rows) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { results = new { bindings = rows } })) };

    private static Dictionary<string, object> Row(string imdb, string work, string? distributor, string? name, bool streaming = false)
    {
        var row = new Dictionary<string, object>
        {
            ["imdb"] = new { type = "literal", value = imdb },
            ["work"] = Entity(work)
        };
        if (distributor is not null)
        {
            row["distributor"] = Entity(distributor);
        }

        if (name is not null)
        {
            row["name"] = new { type = "literal", value = name };
        }

        if (streaming)
        {
            row["streamingClass"] = Entity("Q59152282");
        }

        return row;

        static object Entity(string value) => new { type = "uri", value = "http://www.wikidata.org/entity/" + value };
    }

    private sealed class Handler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        internal List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan delay) => _now += delay;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "pseudotv-wikidata-tests", Guid.NewGuid().ToString("N"));
        internal TestClock Clock { get; } = new();
        internal string PathName => Path.Combine(_path, "cache.json");

        internal WikidataDistributorProvider Create(Handler handler) =>
            new(PathName, Clock, handler, TimeSpan.Zero);

        public void Dispose()
        {
            if (Directory.Exists(_path))
            {
                Directory.Delete(_path, recursive: true);
            }
        }
    }
}

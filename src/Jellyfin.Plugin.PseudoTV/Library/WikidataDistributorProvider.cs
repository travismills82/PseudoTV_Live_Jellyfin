using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal sealed record WikidataMovieId
{
    private WikidataMovieId(string imdb) => Imdb = imdb;

    internal string Imdb { get; }

    internal static WikidataMovieId? From(IReadOnlyDictionary<string, string> providerIds)
    {
        var candidates = providerIds.Where(pair => pair.Key.Equals("Imdb", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value?.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return candidates is [string id] && IsValid(id) ? new WikidataMovieId(id) : null;
    }

    internal static bool IsValid(string? value) => value is { Length: >= 9 and <= 14 }
        && value.StartsWith("tt", StringComparison.Ordinal) && value[2..].All(char.IsAsciiDigit);
}

internal sealed record WikidataDistributorEvidence(string Name, string EntityId, string AttributionUrl, DateTimeOffset ObservedAt,
    bool IsStreamingOutlet);

/// <summary>Bounded background cache of Wikidata distributor statements for exact movie IMDb IDs.</summary>
internal sealed class WikidataDistributorProvider : IDisposable
{
    private const int BatchSize = 32;
    private const int MaximumRows = 512;
    private const int MaximumCacheEntries = 20_000;
    private const int MaximumCacheBytes = 8 * 1024 * 1024;
    private const int MaximumResponseBytes = 512 * 1024;
    private const int MaximumDistributorsPerMovie = 32;
    private const string EntityPrefix = "http://www.wikidata.org/entity/";
    private static readonly Uri Endpoint = new("https://query.wikidata.org/sparql");
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 16 };
    private static readonly TimeSpan MaximumBackoff = TimeSpan.FromHours(24);
    private static readonly TimeSpan PositiveLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan NegativeLifetime = TimeSpan.FromDays(3);
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly string _cachePath;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly TimeSpan _requestSpacing;
    private CacheState _state;

    internal WikidataDistributorProvider(string cachePath, TimeProvider clock, HttpMessageHandler? handler = null,
        TimeSpan? requestSpacing = null)
    {
        _cachePath = cachePath;
        _clock = clock;
        _requestSpacing = requestSpacing ?? TimeSpan.FromMinutes(1);
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxConnectionsPerServer = 1
        });
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "PseudoTV-Live-for-Jellyfin/1.0 (https://github.com/travismills82/PseudoTV_Live_Jellyfin)");
        _client.DefaultRequestHeaders.Accept.ParseAdd("application/sparql-results+json");
        _state = ReadCache();
    }

    internal IReadOnlyList<WikidataDistributorEvidence> GetCached(WikidataMovieId id)
    {
        var state = Volatile.Read(ref _state);
        if (!state.Entries.TryGetValue(id.Imdb, out var found) || found.Work is not { } work
            || found.ExpiresAt <= _clock.GetUtcNow())
        {
            return [];
        }

        var link = "https://www.wikidata.org/wiki/" + work;
        return found.Distributors.Select(item =>
            new WikidataDistributorEvidence(item.Name, item.Id, link, found.ObservedAt, item.IsStreamingOutlet)).ToArray();
    }

    internal async Task<IReadOnlyList<WikidataMovieId>> RefreshAsync(IEnumerable<WikidataMovieId> requested,
        CancellationToken cancellationToken, Func<bool>? isAuthorized = null)
    {
        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (isAuthorized?.Invoke() == false)
            {
                return [];
            }

            var before = Volatile.Read(ref _state);
            var ids = requested.Distinct().ToArray();
            var now = _clock.GetUtcNow();
            var entries = before.Entries.Where(pair => pair.Value.ExpiresAt > now)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var missing = ids.Where(id => !entries.ContainsKey(id.Imdb))
                .OrderBy(id => StringComparer.Ordinal.Compare(id.Imdb, before.LastSearched) <= 0)
                .ThenBy(id => id.Imdb, StringComparer.Ordinal).Take(BatchSize).ToArray();
            var retry = before.NextRequest;
            var lastSearched = before.LastSearched;
            var attempted = missing.Length > 0 && now >= retry;
            if (attempted)
            {
                try
                {
                    var result = await Lookup(missing, cancellationToken, isAuthorized).ConfigureAwait(false);
                    retry = result.NextRequest;
                    if (result.Entries.Length > 0)
                    {
                        lastSearched = missing[^1].Imdb;
                    }
                    foreach (var entry in result.Entries)
                    {
                        entries[entry.Imdb] = entry;
                    }
                }
                catch (ProviderAuthorizationLost)
                {
                    return [];
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested
                    && (error is HttpRequestException or IOException or JsonException or OperationCanceledException))
                {
                    retry = _clock.GetUtcNow().AddMinutes(5);
                }
            }

            if (!attempted && entries.Count == before.Entries.Count)
            {
                return [];
            }

            var keep = entries.Values.OrderByDescending(entry => entry.ExpiresAt).ThenBy(entry => entry.Imdb, StringComparer.Ordinal)
                .Take(MaximumCacheEntries).ToArray();
            keep = await SaveCache(keep, retry, lastSearched, cancellationToken).ConfigureAwait(false);
            entries = keep.ToDictionary(entry => entry.Imdb, StringComparer.Ordinal);
            Volatile.Write(ref _state, new CacheState(entries, retry, lastSearched));
            return ids.Where(id => Changed(id.Imdb)).ToArray();

            bool Changed(string id)
            {
                before.Entries.TryGetValue(id, out var previous);
                entries.TryGetValue(id, out var current);
                return previous != current && (previous is { Distributors.Length: > 0 } || current is { Distributors.Length: > 0 });
            }
        }
        finally
        {
            _refresh.Release();
        }
    }

    private async Task<(CacheEntry[] Entries, DateTimeOffset NextRequest)> Lookup(WikidataMovieId[] ids,
        CancellationToken cancellationToken, Func<bool>? isAuthorized)
    {
        var values = string.Join(' ', ids.Select(id => "\"" + id.Imdb + "\""));
        var query = $$"""
            PREFIX wdt: <http://www.wikidata.org/prop/direct/>
            PREFIX wd: <http://www.wikidata.org/entity/>
            PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
            SELECT DISTINCT ?imdb ?work ?distributor ?name ?streamingClass WHERE {
              VALUES ?imdb { {{values}} }
              ?work wdt:P345 ?imdb .
              OPTIONAL {
                ?work wdt:P750 ?distributor .
                OPTIONAL { ?distributor rdfs:label ?name . FILTER(LANG(?name) = "en") }
                OPTIONAL { ?distributor wdt:P31 wd:Q59152282 . BIND(wd:Q59152282 AS ?streamingClass) }
              }
            }
            LIMIT {{MaximumRows + 1}}
            """;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var destination = new Uri(Endpoint + "?query=" + Uri.EscapeDataString(query) + "&format=json");
        if (isAuthorized?.Invoke() == false)
        {
            throw new ProviderAuthorizationLost();
        }

        using var response = await _client.GetAsync(destination, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            var wait = retry?.Delta ?? (retry?.Date - now) ?? TimeSpan.FromMinutes(5);
            return ([], now + TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, 60, MaximumBackoff.TotalSeconds)));
        }

        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new InvalidDataException("Wikidata response exceeded the size limit.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var payload = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (payload.Length + read > MaximumResponseBytes)
            {
                throw new InvalidDataException("Wikidata response exceeded the size limit.");
            }

            payload.Write(buffer, 0, read);
        }

        var document = JsonSerializer.Deserialize<ResponseDocument>(payload.GetBuffer().AsSpan(0, (int)payload.Length), JsonOptions);
        if (document?.Results?.Bindings is not { Length: <= MaximumRows } rows
            || rows.Any(row => row is not { Imdb.Type: "literal", Imdb.Value: not null, Work.Type: "uri" }
                || !WikidataMovieId.IsValid(row.Imdb.Value) || DecodeEntity(row.Work?.Value) is null))
        {
            throw new JsonException("Wikidata returned an incomplete movie response.");
        }

        var grouped = rows.ToLookup(row => row.Imdb!.Value, StringComparer.Ordinal);
        return (ids.Select(id => CreateEntry(id, grouped[id.Imdb], now)).ToArray(), now + _requestSpacing);
    }

    private static CacheEntry CreateEntry(WikidataMovieId id, IEnumerable<ResponseRow> rows, DateTimeOffset observedAt)
    {
        var matches = rows.GroupBy(row => DecodeEntity(row.Work!.Value), StringComparer.Ordinal).Take(2).ToArray();
        if (matches is [var match] && match.Key is { } work)
        {
            var distributors = match.Where(row => row is { Distributor.Type: "uri", Name.Type: "literal", Name.Value: not null })
                .Select(row => (Id: DecodeEntity(row.Distributor!.Value), Name: row.Name!.Value.Trim(),
                    IsStreamingOutlet: row.StreamingClass is { Type: "uri", Value: EntityPrefix + "Q59152282" }))
                .Where(item => item.Id is not null && ValidName(item.Name))
                .GroupBy(item => item.Id!, StringComparer.Ordinal)
                .Select(group => new Distributor(group.Key, group.Select(item => item.Name).Min(StringComparer.Ordinal)!,
                    group.Any(item => item.IsStreamingOutlet)))
                .OrderBy(item => item.Id, StringComparer.Ordinal).Take(MaximumDistributorsPerMovie + 1).ToArray();
            if (distributors.Length is > 0 and <= MaximumDistributorsPerMovie)
            {
                return new CacheEntry(id.Imdb, work, observedAt, observedAt + PositiveLifetime, distributors);
            }
        }

        return new CacheEntry(id.Imdb, null, observedAt, observedAt + NegativeLifetime, []);
    }

    private static string? DecodeEntity(string? uri) => uri is not null && uri.StartsWith(EntityPrefix, StringComparison.Ordinal)
        && ValidEntity(uri[EntityPrefix.Length..]) ? uri[EntityPrefix.Length..] : null;

    private static bool ValidEntity(string? id) => id is { Length: >= 2 and <= 16 } && id[0] == 'Q'
        && id[1] is >= '1' and <= '9' && id[1..].All(char.IsAsciiDigit);

    private static bool ValidName(string name) => name.Length is > 0 and <= 128 && !name.Any(char.IsControl);

    private CacheState ReadCache()
    {
        try
        {
            var file = new FileInfo(_cachePath);
            if (file.Exists && file.Length <= MaximumCacheBytes)
            {
                using var input = file.OpenRead();
                if (JsonSerializer.Deserialize<CacheDocument>(input, JsonOptions) is { Version: 1, Entries: not null } stored)
                {
                    var now = _clock.GetUtcNow();
                    var entries = stored.Entries.Where(entry => entry is { Distributors: not null }
                            && WikidataMovieId.IsValid(entry.Imdb)
                            && entry.ObservedAt <= now && entry.ExpiresAt > entry.ObservedAt
                            && entry.ExpiresAt - entry.ObservedAt <= PositiveLifetime
                            && entry.Distributors.Length <= MaximumDistributorsPerMovie
                            && (entry.Distributors.Length == 0 || ValidEntity(entry.Work))
                            && entry.Distributors.All(item => item is { Name: not null }
                                && ValidEntity(item.Id) && ValidName(item.Name)))
                        .DistinctBy(entry => entry.Imdb).Take(MaximumCacheEntries)
                        .ToDictionary(entry => entry.Imdb, StringComparer.Ordinal);
                    return new CacheState(entries, stored.NextRequest <= now + MaximumBackoff ? stored.NextRequest : now,
                        WikidataMovieId.IsValid(stored.LastSearched) ? stored.LastSearched : null);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A cache failure must leave classification from local metadata available.
        }

        return new CacheState([], DateTimeOffset.MinValue, null);
    }

    private async Task<CacheEntry[]> SaveCache(CacheEntry[] entries, DateTimeOffset nextRequest, string? lastSearched,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_cachePath)!;
        var pending = _cachePath + ".pending";
        try
        {
            Directory.CreateDirectory(directory);
            while (true)
            {
                await using var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None, 16384, true);
                await JsonSerializer.SerializeAsync(output, new CacheDocument(1, entries, nextRequest, lastSearched), JsonOptions,
                    cancellationToken).ConfigureAwait(false);
                if (output.Length <= MaximumCacheBytes)
                {
                    output.Flush(flushToDisk: true);
                    break;
                }

                entries = entries.Take(entries.Length / 2).ToArray();
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(pending, _cachePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Bounded memory remains available even if the cache cannot currently be persisted.
        }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        return entries;
    }

    public void Dispose()
    {
        _client.Dispose();
        _refresh.Dispose();
    }

    private sealed record CacheState(Dictionary<string, CacheEntry> Entries, DateTimeOffset NextRequest, string? LastSearched);
    private sealed record CacheDocument(int Version, CacheEntry[] Entries, DateTimeOffset NextRequest, string? LastSearched);
    private sealed record CacheEntry(string Imdb, string? Work, DateTimeOffset ObservedAt, DateTimeOffset ExpiresAt,
        Distributor[] Distributors);
    private sealed record Distributor(string Id, string Name, bool IsStreamingOutlet);
    private sealed record ResponseDocument([property: JsonPropertyName("results")] ResponseResults? Results);
    private sealed record ResponseResults([property: JsonPropertyName("bindings")] ResponseRow[]? Bindings);
    private sealed record ResponseRow([property: JsonPropertyName("imdb")] Binding? Imdb,
        [property: JsonPropertyName("work")] Binding? Work, [property: JsonPropertyName("distributor")] Binding? Distributor,
        [property: JsonPropertyName("name")] Binding? Name, [property: JsonPropertyName("streamingClass")] Binding? StreamingClass);
    private sealed record Binding([property: JsonPropertyName("type")] string? Type, [property: JsonPropertyName("value")] string Value);
    private sealed class ProviderAuthorizationLost : Exception;
}

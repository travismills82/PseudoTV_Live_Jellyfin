using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal sealed record TvMazeSeriesIds
{
    private TvMazeSeriesIds(int? tvMaze, string? imdb, int? tvdb)
        => (TvMaze, Imdb, Tvdb) = (tvMaze, imdb, tvdb);

    internal int? TvMaze { get; }
    internal string? Imdb { get; }
    internal int? Tvdb { get; }
    internal string Key => FormattableString.Invariant($"{TvMaze}:{Imdb}:{Tvdb}");

    internal static TvMazeSeriesIds? From(IReadOnlyDictionary<string, string> providerIds)
    {
        var tvMaze = Number(Find("TvMaze"));
        var tvdb = Number(Find("Tvdb"));
        var imdb = Find("Imdb")?.ToLowerInvariant();
        if (imdb is not { Length: >= 9 and <= 14 } || !imdb.StartsWith("tt", StringComparison.Ordinal)
            || !imdb[2..].All(char.IsAsciiDigit))
        {
            imdb = null;
        }

        return tvMaze is null && imdb is null && tvdb is null ? null : new TvMazeSeriesIds(tvMaze, imdb, tvdb);

        string? Find(string key)
        {
            var values = providerIds.Where(pair => key.Equals(pair.Key, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Value?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            return values.Length == 1 ? values[0] : null;
        }

        static int? Number(string? value)
            => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
    }
}

internal enum TvMazeNetworkScope { Series, Season }

internal sealed record TvMazeNetworkEvidence(string Name, bool IsStreaming, int EntityId, string? CountryCode,
    string AttributionUrl, TvMazeNetworkScope Scope, DateTimeOffset ObservedAt);

/// <summary>Bounded cache of original television affiliations from the opt-in, ID-only TVmaze lookup.</summary>
internal sealed class TvMazeNetworkProvider : IDisposable
{
    private const int MaximumShowsPerRun = 24;
    private const int MaximumCacheEntries = 5000;
    private const int MaximumSeasonsPerShow = 250;
    private const int MaximumResponseBytes = 512 * 1024;
    private const long MaximumCacheBytes = 12 * 1024 * 1024;
    private static readonly Uri ApiRoot = new("https://api.tvmaze.com/", UriKind.Absolute);
    private static readonly JsonSerializerOptions CacheOptions = new() { MaxDepth = 16 };
    private static readonly TimeSpan PositiveLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan NegativeLifetime = TimeSpan.FromDays(1);
    private static readonly TimeSpan ServiceBackoff = TimeSpan.FromMinutes(2);
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly string _cachePath;
    private readonly TimeSpan _requestSpacing;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private CacheState _state;
    private long? _lastRequest;

    internal TvMazeNetworkProvider(string cachePath, TimeProvider clock, HttpMessageHandler? handler = null,
        TimeSpan? requestSpacing = null)
    {
        _cachePath = cachePath;
        _clock = clock;
        _requestSpacing = requestSpacing ?? TimeSpan.FromMilliseconds(750);
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxConnectionsPerServer = 1,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30)
        }) { Timeout = TimeSpan.FromSeconds(10) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("PseudoTV-Live-for-Jellyfin/1.0");
        _state = ReadCache();
    }

    internal TvMazeNetworkEvidence? GetCached(TvMazeSeriesIds ids, int? seasonNumber)
    {
        var state = Volatile.Read(ref _state);
        if (!state.Entries.TryGetValue(ids.Key, out var cached) || cached.ExpiresAt <= _clock.GetUtcNow()
            || cached.ShowId is not int showId)
        {
            return null;
        }

        var season = cached.Seasons.FirstOrDefault(candidate => candidate.Number == seasonNumber);
        if (season is { Brand: not null, Ambiguous: false })
        {
            return Evidence(season.Brand, TvMazeNetworkScope.Season);
        }

        // TVmaze uses the latest outlet at show level. An unresolved numbered season must remain unclassified.
        if (seasonNumber.HasValue || cached.Show is not { } show || cached.Seasons.Length == 0
            || cached.Seasons.Any(item => item.Ambiguous || item.Brand is not { } brand
                || brand.Id != show.Id || brand.IsStreaming != show.IsStreaming || brand.CountryCode != show.CountryCode))
        {
            return null;
        }

        return Evidence(show, TvMazeNetworkScope.Series);

        TvMazeNetworkEvidence Evidence(Brand brand, TvMazeNetworkScope scope) =>
            new(brand.Name, brand.IsStreaming, brand.Id, brand.CountryCode,
                FormattableString.Invariant($"https://www.tvmaze.com/shows/{showId}"), scope, cached.ObservedAt);
    }

    internal async Task<IReadOnlyList<TvMazeSeriesIds>> RefreshAsync(IEnumerable<TvMazeSeriesIds> requests,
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
            var now = _clock.GetUtcNow();
            var distinct = requests.DistinctBy(ids => ids.Key).ToArray();
            var entries = before.Entries.Where(pair => pair.Value.ExpiresAt > now)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var changed = distinct.Where(ids => !entries.ContainsKey(ids.Key) && before.Entries.TryGetValue(ids.Key, out var old)
                && old.HasEvidence).ToHashSet();
            var retryAfter = before.RetryAfter;
            var lastSearched = before.LastSearched;
            var attempted = false;
            if (now >= retryAfter)
            {
                var pending = distinct.Where(ids => !entries.ContainsKey(ids.Key))
                    .OrderBy(ids => StringComparer.Ordinal.Compare(ids.Key, before.LastSearched) <= 0)
                    .ThenBy(ids => ids.Key, StringComparer.Ordinal).Take(MaximumShowsPerRun);
                foreach (var ids in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    attempted = true;
                    try
                    {
                        var found = await Lookup(ids, cancellationToken, isAuthorized).ConfigureAwait(false);
                        entries[ids.Key] = found;
                        lastSearched = ids.Key;
                        if (found.HasEvidence)
                        {
                            changed.Add(ids);
                        }
                    }
                    catch (ProviderBackoff backoff)
                    {
                        retryAfter = _clock.GetUtcNow() + backoff.Delay;
                        break;
                    }
                    catch (ProviderAuthorizationLost)
                    {
                        break;
                    }
                    catch (Exception error) when (!cancellationToken.IsCancellationRequested
                        && (error is HttpRequestException or IOException or JsonException or OperationCanceledException))
                    {
                        retryAfter = _clock.GetUtcNow() + ServiceBackoff;
                        break;
                    }
                }
            }

            if (attempted || entries.Count != before.Entries.Count)
            {
                var keep = entries.Values.OrderByDescending(entry => entry.ExpiresAt).ThenBy(entry => entry.Key, StringComparer.Ordinal)
                    .Take(MaximumCacheEntries).ToArray();
                keep = await SaveCache(keep, retryAfter, lastSearched, cancellationToken).ConfigureAwait(false);
                entries = keep.ToDictionary(entry => entry.Key, StringComparer.Ordinal);
                foreach (var ids in distinct)
                {
                    if (!entries.ContainsKey(ids.Key))
                    {
                        if (before.Entries.TryGetValue(ids.Key, out var old) && old.HasEvidence)
                        {
                            changed.Add(ids);
                        }
                        else
                        {
                            changed.Remove(ids);
                        }
                    }
                }

                Volatile.Write(ref _state, new CacheState(entries, retryAfter, lastSearched));
            }

            return changed.ToArray();
        }
        finally
        {
            _refresh.Release();
        }
    }

    private async Task<CacheEntry> Lookup(TvMazeSeriesIds ids, CancellationToken cancellationToken, Func<bool>? isAuthorized)
    {
        var expectedShowId = ids.TvMaze;
        if (expectedShowId is null && ids.Imdb is not null)
        {
            expectedShowId = await LookupShowId("imdb", ids.Imdb, cancellationToken, isAuthorized).ConfigureAwait(false);
        }

        if (expectedShowId is null && ids.Tvdb is int tvdb)
        {
            expectedShowId = await LookupShowId("thetvdb", tvdb.ToString(CultureInfo.InvariantCulture), cancellationToken, isAuthorized)
                .ConfigureAwait(false);
        }

        if (expectedShowId is not int showId)
        {
            return Negative(ids);
        }

        using var showResponse = await Send(FormattableString.Invariant($"shows/{showId}"), cancellationToken, isAuthorized)
            .ConfigureAwait(false);
        if (showResponse.StatusCode == HttpStatusCode.NotFound)
        {
            return Negative(ids);
        }

        var show = await ReadJson<ShowDocument>(showResponse, cancellationToken).ConfigureAwait(false);
        if (show.Id != showId || (ids.Imdb is not null && show.Externals?.Imdb is { } imdb
                && !ids.Imdb.Equals(imdb, StringComparison.OrdinalIgnoreCase))
            || (ids.Tvdb is int expectedTvdb && show.Externals?.TheTvdb is int tvdbId && tvdbId != expectedTvdb))
        {
            return Negative(ids);
        }

        using var seasonResponse = await Send(FormattableString.Invariant($"shows/{showId}/seasons"), cancellationToken, isAuthorized)
            .ConfigureAwait(false);
        var seasons = await ReadJson<SeasonDocument[]>(seasonResponse, cancellationToken).ConfigureAwait(false);
        if (seasons.Length > MaximumSeasonsPerShow || seasons.Any(season => season is null))
        {
            return Negative(ids);
        }

        var (brand, _) = Identify(show.Network, show.WebChannel);
        var observed = seasons.Where(season => season.Number is > 0 and <= 10000)
            .GroupBy(season => season.Number)
            .Select(group =>
            {
                var choices = group.Select(season => Identify(season.Network, season.WebChannel)).Distinct().Take(2).ToArray();
                return choices.Length == 1 ? new SeasonBrand(group.Key, choices[0].Brand, choices[0].Ambiguous)
                    : new SeasonBrand(group.Key, null, true);
            }).OrderBy(season => season.Number).ToArray();
        var positive = observed.Any(season => season.Brand is not null);
        var now = _clock.GetUtcNow();
        return new CacheEntry(ids.Key, showId, now, now + (positive ? PositiveLifetime : NegativeLifetime),
            positive ? brand : null, observed);
    }

    private async Task<int?> LookupShowId(string provider, string id, CancellationToken cancellationToken, Func<bool>? isAuthorized)
    {
        using var lookup = await Send($"lookup/shows?{provider}={Uri.EscapeDataString(id)}", cancellationToken, isAuthorized)
            .ConfigureAwait(false);
        if (lookup.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var destination = lookup.Headers.Location;
        if (lookup.StatusCode != HttpStatusCode.MovedPermanently || destination is null
            || !Uri.TryCreate(ApiRoot, destination, out var resolved)
            || resolved.Scheme != Uri.UriSchemeHttps || !resolved.Host.Equals(ApiRoot.Host, StringComparison.OrdinalIgnoreCase)
            || !resolved.IsDefaultPort || resolved.UserInfo.Length > 0 || resolved.Query.Length > 0 || resolved.Fragment.Length > 0
            || !resolved.AbsolutePath.StartsWith("/shows/", StringComparison.Ordinal)
            || !int.TryParse(resolved.AbsolutePath.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out var showId)
            || showId <= 0)
        {
            throw new HttpRequestException("TVmaze did not return a supported show redirect.");
        }

        return showId;
    }

    private async Task<HttpResponseMessage> Send(string relative, CancellationToken cancellationToken, Func<bool>? isAuthorized)
    {
        if (_lastRequest is long previous)
        {
            var delay = _requestSpacing - _clock.GetElapsedTime(previous);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, _clock, cancellationToken).ConfigureAwait(false);
            }
        }

        if (isAuthorized?.Invoke() == false)
        {
            throw new ProviderAuthorizationLost();
        }

        _lastRequest = _clock.GetTimestamp();
        var response = await _client.GetAsync(new Uri(ApiRoot, relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            using (response)
            {
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? (retry?.Date - _clock.GetUtcNow()) ?? ServiceBackoff;
                throw new ProviderBackoff(TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 10, 1800)));
            }
        }

        return response;
    }

    private static async Task<T> ReadJson<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new InvalidDataException("TVmaze response exceeds the size limit.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var payload = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (payload.Length + read > MaximumResponseBytes)
            {
                throw new InvalidDataException("TVmaze response exceeds the size limit.");
            }

            payload.Write(buffer, 0, read);
        }

        return JsonSerializer.Deserialize<T>(payload.GetBuffer().AsSpan(0, (int)payload.Length), CacheOptions)
            ?? throw new JsonException("TVmaze returned an empty metadata object.");
    }

    private CacheEntry Negative(TvMazeSeriesIds ids)
    {
        var now = _clock.GetUtcNow();
        return new CacheEntry(ids.Key, null, now, now + NegativeLifetime, null, []);
    }

    private static (Brand? Brand, bool Ambiguous) Identify(ChannelDocument? network, ChannelDocument? web)
    {
        if (network is not null && web is not null)
        {
            return (null, true);
        }

        var channel = network ?? web;
        if (channel is not { Id: > 0, Name: { Length: > 0 and <= 128 } name }
            || string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
        {
            return (null, channel is not null);
        }

        var country = channel.Country?.Code?.ToUpperInvariant();
        return (new Brand(channel.Id, name.Trim(), web is not null,
            country is { Length: 2 } && country.All(char.IsAsciiLetter) ? country : null), false);
    }

    private CacheState ReadCache()
    {
        try
        {
            var file = new FileInfo(_cachePath);
            if (file.Exists && file.Length <= MaximumCacheBytes)
            {
                using var input = file.OpenRead();
                if (JsonSerializer.Deserialize<CacheDocument>(input, CacheOptions) is { Version: 1 } document)
                {
                    var now = _clock.GetUtcNow();
                    var entries = (document.Entries ?? []).Where(entry =>
                            entry is { Key.Length: > 0 and <= 64, Seasons: not null, ShowId: null or > 0 }
                            && entry.ObservedAt <= now && entry.ExpiresAt > entry.ObservedAt
                            && entry.ExpiresAt - entry.ObservedAt <= PositiveLifetime
                            && entry.Seasons.Length <= MaximumSeasonsPerShow && ValidBrand(entry.Show)
                            && entry.Seasons.All(season => season is { Number: > 0 and <= 10000 } && ValidBrand(season.Brand)))
                        .Take(MaximumCacheEntries).DistinctBy(entry => entry.Key)
                        .ToDictionary(entry => entry.Key, StringComparer.Ordinal);
                    return new CacheState(entries, document.RetryAfter <= now.AddMinutes(30) ? document.RetryAfter : now,
                        document.LastSearched is { Length: <= 64 } lastSearched ? lastSearched : null);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged or inaccessible cache can be regenerated independently of the local lineup.
        }

        return new CacheState([], DateTimeOffset.MinValue, null);

        static bool ValidBrand(Brand? brand) => brand is null || brand is { Id: > 0, Name.Length: > 0 and <= 128 }
            && !string.IsNullOrWhiteSpace(brand.Name) && !brand.Name.Any(char.IsControl)
            && (brand.CountryCode is null || brand.CountryCode is { Length: 2 } country && country.All(char.IsAsciiLetter));
    }

    private async Task<CacheEntry[]> SaveCache(CacheEntry[] entries, DateTimeOffset retryAfter, string? lastSearched,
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
                await JsonSerializer.SerializeAsync(output, new CacheDocument(1, entries, retryAfter, lastSearched), CacheOptions,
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
            // Keep the bounded in-memory cache usable when persistence is temporarily unavailable.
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

    private sealed record Brand(int Id, string Name, bool IsStreaming, string? CountryCode);
    private sealed record SeasonBrand(int Number, Brand? Brand, bool Ambiguous);
    private sealed record CacheEntry(string Key, int? ShowId, DateTimeOffset ObservedAt, DateTimeOffset ExpiresAt, Brand? Show,
        SeasonBrand[] Seasons)
    {
        [JsonIgnore]
        internal bool HasEvidence => Show is not null || Seasons.Any(season => season.Brand is not null);
    }
    private sealed record CacheDocument(int Version, CacheEntry[] Entries, DateTimeOffset RetryAfter, string? LastSearched);
    private sealed record CacheState(Dictionary<string, CacheEntry> Entries, DateTimeOffset RetryAfter, string? LastSearched);
    private sealed record CountryDocument([property: JsonPropertyName("code")] string? Code);
    private sealed record ChannelDocument([property: JsonPropertyName("id")] int Id, [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("country")] CountryDocument? Country);
    private sealed record ExternalDocument([property: JsonPropertyName("imdb")] string? Imdb,
        [property: JsonPropertyName("thetvdb")] int? TheTvdb);
    private sealed record ShowDocument([property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("network")] ChannelDocument? Network, [property: JsonPropertyName("webChannel")] ChannelDocument? WebChannel,
        [property: JsonPropertyName("externals")] ExternalDocument? Externals);
    private sealed record SeasonDocument([property: JsonPropertyName("number")] int Number,
        [property: JsonPropertyName("network")] ChannelDocument? Network, [property: JsonPropertyName("webChannel")] ChannelDocument? WebChannel);

    private sealed class ProviderBackoff(TimeSpan delay) : Exception
    {
        internal TimeSpan Delay { get; } = delay;
    }

    private sealed class ProviderAuthorizationLost : Exception;
}

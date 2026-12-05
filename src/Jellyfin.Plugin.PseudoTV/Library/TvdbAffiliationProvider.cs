using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal readonly record struct TvdbTitle(MediaKind Kind, int Id)
{
    internal string Route => Kind == MediaKind.Movie ? "movies" : "series";
    internal string Key => FormattableString.Invariant($"{Route}:{Id}");
    internal bool Valid => Id > 0 && Kind is MediaKind.Episode or MediaKind.Movie;

    internal static TvdbTitle? From(MediaItem item) => From(item.Kind,
        item.Kind == MediaKind.Episode ? item.SeriesProviderIds : item.ProviderIds);

    internal static TvdbTitle? From(MediaKind kind, IReadOnlyDictionary<string, string> ids)
    {
        var values = ids.Where(pair => pair.Key.Equals("tvdb", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value?.Trim()).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return values is [string value] && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && new TvdbTitle(kind, id) is { Valid: true } title ? title : null;
    }
}

/// <summary>Opt-in authenticated TheTVDB lookups and a bounded cache of typed affiliation evidence.</summary>
internal sealed class TvdbAffiliationProvider : IDisposable
{
    private const int MaximumRequestsPerRun = 24;
    private const int MaximumCacheEntries = 2500;
    private const int MaximumCacheBytes = 16 * 1024 * 1024;
    private const int MaximumResponseBytes = 2 * 1024 * 1024;
    private const int MaximumClaimsPerRole = 12;
    private static readonly Uri Api = new("https://api4.thetvdb.com/v4/");
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions CacheOptions = new()
    {
        MaxDepth = 16,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    private readonly string _cachePath;
    private readonly string? _apiKey;
    private readonly string? _pin;
    private readonly TimeProvider _clock;
    private readonly HttpClient _client;
    private readonly TimeSpan _requestSpacing;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private Dictionary<TvdbTitle, Entry> _entries;
    private string? _token;
    private DateTimeOffset _tokenExpires;
    private DateTimeOffset _retryAfter;
    private string? _lastSearched;
    private long? _lastRequest;

    internal TvdbAffiliationProvider(string cachePath, TimeProvider clock, string? apiKey, string? pin,
        HttpMessageHandler? handler = null, TimeSpan? requestSpacing = null)
    {
        _cachePath = cachePath;
        _clock = clock;
        _apiKey = ValidCredential(apiKey) ? apiKey : null;
        _pin = ValidCredential(pin) && !string.IsNullOrEmpty(pin) ? pin : null;
        Configured = _apiKey is not null && ValidCredential(pin, optional: true);
        _requestSpacing = requestSpacing ?? TimeSpan.FromSeconds(1);
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxConnectionsPerServer = 1,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30)
        });
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("PseudoTV-Live-for-Jellyfin/1.0");
        _client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        _entries = LoadCache();
    }

    internal bool Configured { get; }

    internal MediaAffiliation[] GetCached(TvdbTitle title)
        => Configured && Volatile.Read(ref _entries).TryGetValue(title, out var entry) && entry.ExpiresAt > _clock.GetUtcNow()
            ? entry.Claims : [];

    internal async Task<IReadOnlySet<TvdbTitle>> RefreshAsync(IEnumerable<TvdbTitle> requested,
        CancellationToken cancellationToken, Func<bool> isAuthorized)
    {
        if (!Configured)
        {
            return new HashSet<TvdbTitle>();
        }

        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changed = new HashSet<TvdbTitle>();
            if (!isAuthorized())
            {
                return changed;
            }

            var before = Volatile.Read(ref _entries);
            var now = _clock.GetUtcNow();
            var titles = requested.Where(title => title.Valid).ToHashSet();
            var entries = before.Where(pair => pair.Value.ExpiresAt > now).ToDictionary();
            var pending = titles.Where(title => !entries.ContainsKey(title))
                .OrderBy(title => StringComparer.Ordinal.Compare(title.Key, _lastSearched) <= 0)
                .ThenBy(title => title.Key, StringComparer.Ordinal).Take(MaximumRequestsPerRun);
            if (now >= _retryAfter)
            {
                foreach (var title in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var claims = await Lookup(title, isAuthorized, cancellationToken).ConfigureAwait(false);
                        entries[title] = new Entry(title, now + (claims.Length == 0 ? TimeSpan.FromDays(1) : Lifetime), claims);
                        _lastSearched = title.Key;
                    }
                    catch (LookupStopped)
                    {
                        return changed;
                    }
                    catch (Exception error) when (!cancellationToken.IsCancellationRequested
                        && error is HttpRequestException or JsonException or IOException or OperationCanceledException)
                    {
                        if (error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                        {
                            _token = null;
                        }

                        _retryAfter = Max(_retryAfter, _clock.GetUtcNow().AddMinutes(5));
                        break;
                    }
                }
            }

            if (!isAuthorized())
            {
                return changed;
            }

            var retained = entries.Values.OrderByDescending(entry => entry.ExpiresAt).ThenBy(entry => entry.Title.Key, StringComparer.Ordinal)
                .Take(MaximumCacheEntries).ToDictionary(entry => entry.Title);
            if (retained.Count != before.Count || retained.Any(pair => !before.TryGetValue(pair.Key, out var old) || old != pair.Value))
            {
                await SaveCache(retained.Values.ToArray(), cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _entries, retained);
                foreach (var title in titles)
                {
                    var old = before.GetValueOrDefault(title);
                    var current = retained.GetValueOrDefault(title);
                    if (old != current && (old is { Claims.Length: > 0 } || current is { Claims.Length: > 0 }))
                    {
                        changed.Add(title);
                    }
                }
            }

            return changed;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private async Task<MediaAffiliation[]> Lookup(TvdbTitle title, Func<bool> isAuthorized, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        if (_token is null || _tokenExpires <= now)
        {
            using var login = new HttpRequestMessage(HttpMethod.Post, new Uri(Api, "login"));
            login.Content = _pin is null ? JsonContent.Create(new { apikey = _apiKey }) : JsonContent.Create(new { apikey = _apiKey, pin = _pin });
            using var authorization = await Send(login, isAuthorized, cancellationToken).ConfigureAwait(false);
            _token = authorization?.RootElement.Field("data").Text("token");
            if (_token is not { Length: > 0 and <= 4096 } || _token.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')))
            {
                _token = null;
                throw new JsonException("TheTVDB returned an invalid session token.");
            }

            _tokenExpires = now.AddDays(20);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Api, FormattableString.Invariant($"{title.Route}/{title.Id}/extended")));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        using var response = await Send(request, isAuthorized, cancellationToken).ConfigureAwait(false);
        return response is null ? [] : Parse(title, response.RootElement.Field("data"), now);
    }

    private async Task<JsonDocument?> Send(HttpRequestMessage request, Func<bool> isAuthorized, CancellationToken cancellationToken)
    {
        if (_lastRequest is long previous && _requestSpacing - _clock.GetElapsedTime(previous) is { Ticks: > 0 } wait)
        {
            await Task.Delay(wait, _clock, cancellationToken).ConfigureAwait(false);
        }

        if (!isAuthorized())
        {
            throw new LookupStopped();
        }

        _lastRequest = _clock.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var now = _clock.GetUtcNow();
            var retry = response.Headers.RetryAfter;
            var backoff = retry?.Delta ?? (retry?.Date - now) ?? TimeSpan.FromMinutes(5);
            _retryAfter = now.AddSeconds(Math.Clamp(backoff.TotalSeconds, 60, 86400));
        }

        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, deadline.Token).ConfigureAwait(false);
        await using var body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = 32 }, deadline.Token).ConfigureAwait(false);
    }

    internal static MediaAffiliation[] Parse(TvdbTitle title, JsonElement data, DateTimeOffset now)
    {
        if (data.Number("id") != title.Id)
        {
            throw new JsonException("TheTVDB returned a different title ID.");
        }

        if (title.Kind == MediaKind.Episode)
        {
            var original = data.Field("originalNetwork");
            var networkId = original.Number("id");
            var latest = data.Field("latestNetwork").Number("id");
            // These are series-level claims. A known network change needs season-specific evidence.
            if (latest > 0 && latest != networkId || data.Rows("companies").Any(row => row.Number("id") != networkId
                && string.Equals(row.Field("companyType").Text("companyTypeName"), "Network", StringComparison.OrdinalIgnoreCase)))
            {
                return [];
            }

            return NetworkOrCompany(original, MediaAffiliationKind.OriginalNetwork) is { } network ? [network] : [];
        }

        var companies = data.Field("companies");
        return companies.Rows("studio").Concat(companies.Rows("production"))
            .Select(company => NetworkOrCompany(company, MediaAffiliationKind.ProductionStudio)).OfType<MediaAffiliation>()
            .DistinctBy(claim => claim.EntityId).Take(MaximumClaimsPerRole)
            .Concat(companies.Rows("distributor").Select(company => NetworkOrCompany(company, MediaAffiliationKind.Distributor))
                .OfType<MediaAffiliation>().DistinctBy(claim => claim.EntityId).Take(MaximumClaimsPerRole)).ToArray();

        MediaAffiliation? NetworkOrCompany(JsonElement company, MediaAffiliationKind role)
        {
            var name = company.Text("name")?.Trim();
            var id = company.Number("id");
            if (id <= 0 || !AffiliationNames.IsValid(name))
            {
                return null;
            }

            var country = role == MediaAffiliationKind.OriginalNetwork ? CountryCode(company.Text("country")) : null;
            var tab = title.Kind == MediaKind.Movie ? "movie" : "series";
            return new MediaAffiliation
            {
                Kind = role, Name = name!, EntityId = FormattableString.Invariant($"thetvdb:company:{id}"),
                Service = "TheTVDB", SourceId = FormattableString.Invariant($"https://thetvdb.com/?tab={tab}&id={title.Id}"),
                Granularity = title.Kind == MediaKind.Movie ? MediaAffiliationGranularity.Movie : MediaAffiliationGranularity.Series,
                Confidence = MediaAffiliationConfidence.Verified, ObservedAt = now, CountryCode = country,
                Scope = country is null ? MediaAffiliationScope.Unknown : MediaAffiliationScope.Country
            };
        }
    }

    private static readonly Lazy<Dictionary<string, string>> Iso3Countries = new(() => CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(culture => new RegionInfo(culture.Name)).GroupBy(region => region.ThreeLetterISORegionName, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First().TwoLetterISORegionName, StringComparer.OrdinalIgnoreCase));

    private static string? CountryCode(string? value) => MediaAffiliations.IsCountryCode(value) ? value!.ToUpperInvariant()
        : value is { Length: 3 } ? Iso3Countries.Value.GetValueOrDefault(value) : null;

    private Dictionary<TvdbTitle, Entry> LoadCache()
    {
        try
        {
            using var input = MetadataCacheFiles.OpenExisting(_cachePath);
            if (input is not null && input.Length <= MaximumCacheBytes
                && JsonSerializer.Deserialize<Entry[]>(input, CacheOptions) is { } entries)
            {
                var now = _clock.GetUtcNow();
                return entries.Where(entry => entry is { Title.Valid: true, Claims.Length: <= MaximumClaimsPerRole * 2 }
                        && entry.ExpiresAt <= now + Lifetime && entry.Claims.All(claim => claim is { Service: "TheTVDB" }
                            && MediaAffiliations.IsVerified(claim)))
                    .DistinctBy(entry => entry.Title).Take(MaximumCacheEntries).ToDictionary(entry => entry.Title);
            }
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return [];
    }

    private async Task SaveCache(Entry[] entries, CancellationToken cancellationToken)
    {
        var pending = _cachePath + ".pending";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            await using (var output = MetadataCacheFiles.CreatePending(pending))
            {
                await JsonSerializer.SerializeAsync(output, entries, CacheOptions, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (new FileInfo(pending).Length <= MaximumCacheBytes)
            {
                File.Move(pending, _cachePath, overwrite: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            try { File.Delete(pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool ValidCredential(string? value, bool optional = false) =>
        optional && string.IsNullOrEmpty(value)
        || value is { Length: > 0 and <= 256 } && value.All(character => character is >= '!' and <= '~');

    private static DateTimeOffset Max(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    public void Dispose()
    {
        _client.Dispose();
        _refresh.Dispose();
    }

    private sealed record Entry(TvdbTitle Title, DateTimeOffset ExpiresAt, MediaAffiliation[] Claims);
    private sealed class LookupStopped : Exception;
}

using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Library;

/// <summary>Indexes the credits of eligible IMDb IDs from an administrator's licensed local JSON Lines export.</summary>
internal sealed class ImdbCompanyProvider(string path, ILogger<ImdbCompanyProvider> logger) : IDisposable
{
    private const long MaximumFileBytes = 512L * 1024 * 1024;
    private const int MaximumRecordBytes = 1024 * 1024;
    private const int MaximumTitles = 25_000;
    private const int MaximumCreditsPerRole = 12;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private Cache _cache = new(null, [], []);

    internal bool Configured => ReadStamp() is not null;

    internal MediaAffiliation[] GetCached(ImdbTitleId id) => Volatile.Read(ref _cache).Claims.GetValueOrDefault(id) ?? [];

    internal async Task<IReadOnlySet<ImdbTitleId>> RefreshAsync(IEnumerable<ImdbTitleId> requested,
        CancellationToken cancellationToken, Func<bool> isAuthorized)
    {
        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!isAuthorized())
            {
                return new HashSet<ImdbTitleId>();
            }

            var titles = requested.Distinct().Take(MaximumTitles).ToHashSet();
            var stamp = ReadStamp();
            var before = Volatile.Read(ref _cache);
            if (stamp == before.Stamp && titles.SetEquals(before.Titles))
            {
                return new HashSet<ImdbTitleId>();
            }

            Dictionary<ImdbTitleId, MediaAffiliation[]> claims = [];
            if (stamp is { } current && titles.Count > 0)
            {
                try
                {
                    claims = await ReadClaims(titles, current, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception error) when (error is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Unable to read the local IMDb company-credits export ({ErrorType}).", error.GetType().Name);
                    return new HashSet<ImdbTitleId>();
                }
            }

            if (!isAuthorized() || ReadStamp() != stamp)
            {
                return new HashSet<ImdbTitleId>();
            }

            var changed = before.Claims.Keys.Concat(claims.Keys).Where(id =>
                !(before.Claims.GetValueOrDefault(id) ?? []).AsSpan().SequenceEqual(claims.GetValueOrDefault(id) ?? [])).ToHashSet();
            Volatile.Write(ref _cache, new Cache(stamp, titles, claims));
            return changed;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private FileStamp? ReadStamp()
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.LinkTarget is null && file.Length is > 0 and <= MaximumFileBytes
                ? new FileStamp(file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<Dictionary<ImdbTitleId, MediaAffiliation[]>> ReadClaims(HashSet<ImdbTitleId> titles, FileStamp stamp,
        CancellationToken cancellationToken)
    {
        var claims = new Dictionary<ImdbTitleId, MediaAffiliation[]>();
        var byId = titles.ToDictionary(title => title.Imdb, StringComparer.Ordinal);
        var seen = new HashSet<ImdbTitleId>();
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var reader = PipeReader.Create(file);
        long bytesRead = 0;
        try
        {
            while (true)
            {
                var result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                var buffer = result.Buffer;
                while (buffer.PositionOf((byte)'\n') is { } newline)
                {
                    ReadRecord(buffer.Slice(0, newline));
                    buffer = buffer.Slice(buffer.GetPosition(1, newline));
                }

                if (buffer.Length > MaximumRecordBytes)
                {
                    throw new InvalidDataException("IMDb export contains an oversized record.");
                }

                if (result.IsCompleted)
                {
                    ReadRecord(buffer);
                    return claims;
                }

                reader.AdvanceTo(buffer.Start, buffer.End);
            }
        }
        finally
        {
            await reader.CompleteAsync().ConfigureAwait(false);
        }

        void ReadRecord(ReadOnlySequence<byte> record)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytesRead += record.Length + 1;
            if (record.Length > MaximumRecordBytes || bytesRead > MaximumFileBytes + 1)
            {
                throw new InvalidDataException("IMDb export exceeded its input limit.");
            }

            if (record.IsEmpty || record.Length == 1 && record.FirstSpan[0] == '\r')
            {
                return;
            }

            using var document = JsonDocument.Parse(record, new JsonDocumentOptions { MaxDepth = 32 });
            var data = document.RootElement;
            if (data.Text("titleId") is not { } key || !byId.TryGetValue(key, out var id))
            {
                return;
            }

            if (!seen.Add(id))
            {
                claims.Remove(id);
                return;
            }

            var memberships = Parse(id, data, stamp.Modified);
            if (memberships.Length > 0)
            {
                claims.Add(id, memberships);
            }
        }
    }

    internal static MediaAffiliation[] Parse(ImdbTitleId id, JsonElement title, DateTimeOffset observed)
    {
        var companies = title.Field("companies");
        return ReadRole("production", MediaAffiliationKind.ProductionStudio)
            .Concat(ReadRole("distribution", MediaAffiliationKind.Distributor)).ToArray();

        IEnumerable<MediaAffiliation> ReadRole(string property, MediaAffiliationKind kind) => companies.Rows(property)
            .Where(row => row.Field("isUncredited").ValueKind != JsonValueKind.True)
            .Select(row => row.Field("company"))
            .Select(company => (Id: company.Text("id"), Name: company.Text("name")?.Trim()))
            .Where(company => company.Id is { Length: >= 9 and <= 14 } identifier && identifier.StartsWith("co", StringComparison.Ordinal)
                && identifier[2..].All(char.IsAsciiDigit) && AffiliationNames.IsValid(company.Name))
            .DistinctBy(company => company.Id).Take(MaximumCreditsPerRole)
            .Select(company => new MediaAffiliation
            {
                Kind = kind, Name = company.Name!, EntityId = "imdb:" + company.Id, Service = "IMDb",
                SourceId = $"https://www.imdb.com/title/{id.Imdb}/companycredits/",
                Confidence = MediaAffiliationConfidence.Verified, ObservedAt = observed
            });
    }

    public void Dispose() => _refresh.Dispose();

    private sealed record FileStamp(long Bytes, DateTimeOffset Modified);
    private sealed record Cache(FileStamp? Stamp, HashSet<ImdbTitleId> Titles, Dictionary<ImdbTitleId, MediaAffiliation[]> Claims);
}

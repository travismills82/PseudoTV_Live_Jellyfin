using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Owns viewer-bound HLS workers and their rolling cache lifecycle.</summary>
public sealed class PseudoTvHlsManager(
    IApplicationPaths paths,
    IPseudoTvLineup lineup,
    PseudoTvBroadcast broadcast,
    SharedTvAccess access,
    FfmpegChannelStreamFactory streams,
    TimeProvider clock,
    ILogger<PseudoTvHlsManager> logger) : BackgroundService
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, HlsSession> _sessions = [];
    private readonly Lazy<HlsCache> _cache = new(() => new HlsCache(paths.CachePath));
    private long _workerFailures;

    internal HlsSession? TryStart(FfmpegChannelStream source)
    {
        lock (_gate)
        {
            var options = lineup.Options;
            if (!options.Enabled || !options.Hls.Enabled || !source.Profile.Hls.Enabled || !source.CanUseCurrentRequest
                || broadcast.GetChannel(source.ChannelId) is null)
            {
                return null;
            }

            var current = _sessions.Values.FirstOrDefault(session => session.Source == source);
            if (current is not null)
            {
                return Authorizes(current) ? current : null;
            }

            try
            {
                var cache = _cache.Value;
                var limits = options.Hls;
                var reservation = EstimateCache(source.Profile, limits);
                var globalReserve = _sessions.Values.Sum(session => session.ReservedBytes);
                var channelReserve = _sessions.Values.Where(session => session.Source.ChannelId == source.ChannelId)
                    .Sum(session => session.ReservedBytes);
                var statistics = cache.GetStatistics();
                var diskReserve = Math.Max(0L, globalReserve - statistics.Bytes);
                if (globalReserve + reservation > limits.MaximumTotalMiB * HlsCacheOptions.MiB
                    || channelReserve + reservation > limits.MaximumChannelMiB * HlsCacheOptions.MiB
                    || !cache.HasRoom(source.ChannelId, reservation, limits, clock.GetUtcNow(), diskReserve))
                {
                    return null;
                }

                var next = new HlsSession(source, cache, lineup, clock, reservation);
                var input = source.OpenHlsTransport(next.MarkSource, out var lifetime);
                if (input is null)
                {
                    next.Dispose();
                    return null;
                }

                next.AttachLifetime(lifetime);
                _sessions.Add(next.Id, next);
                next.Worker = Work(next, input);
                return next;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFailure(ex);
                return null;
            }
        }
    }

    internal HlsSession? Find(Guid sessionId)
    {
        lock (_gate)
        {
            return _sessions.TryGetValue(sessionId, out var session) && Authorizes(session) ? session : null;
        }
    }

    public HlsStreamingDiagnostics GetDiagnostics()
    {
        lock (_gate)
        {
            try
            {
                return new HlsStreamingDiagnostics(_sessions.Count, _cache.Value.GetStatistics(), Interlocked.Read(ref _workerFailures));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new HlsStreamingDiagnostics(_sessions.Count, null, Interlocked.Read(ref _workerFailures));
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        HlsSession[] draining;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var interval = 2;
                try
                {
                    var limits = lineup.Options.Hls;
                    interval = Math.Clamp(limits.CleanupIntervalSeconds, 1, 30);
                    Sweep(limits);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogFailure(ex);
                }

                await Task.Delay(TimeSpan.FromSeconds(interval), clock, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            lock (_gate)
            {
                draining = _sessions.Values.ToArray();
            }

            foreach (var session in draining)
            {
                session.Dispose();
            }

            await Task.WhenAll(draining.Select(session => session.Worker)).ConfigureAwait(false);
        }
    }

    private bool Authorizes(HlsSession session)
    {
        if (!session.Source.CanUseCurrentRequest)
        {
            return false;
        }

        var options = lineup.Options;
        try
        {
            if (options is { Enabled: true, Hls.Enabled: true }
                && !session.Cancellation.IsCancellationRequested
                && broadcast.GetChannel(session.Source.ChannelId) is not null
                && session.RecentSources().All(id => access.FindShared(id) is not null))
            {
                session.Touch();
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailure(ex);
        }

        session.Dispose();
        return false;
    }

    private async Task Work(HlsSession session, Stream input)
    {
        await Task.Yield();
        try
        {
            await using (input.ConfigureAwait(false))
            {
                await streams.RemuxHls(input, session.Initialize, session.Publish, session.Cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (session.Cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogFailure(ex);
        }
        finally
        {
            session.Dispose();
            try
            {
                _cache.Value.Revoke(session.Id, clock.GetUtcNow());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFailure(ex);
            }

            lock (_gate)
            {
                _sessions.Remove(session.Id);
            }
        }
    }

    private static long EstimateCache(NativeTvOptions profile, HlsCacheOptions limits)
    {
        // Reserve working space for one ordinary rolling window plus grace storage.
        // Actual writes still enforce hard byte and free-space limits before each file.
        var bytesPerSecond = (profile.VideoBitrateKbps + profile.AudioBitrateKbps) * 125L;
        return HlsCacheOptions.MiB + (2 * bytesPerSecond * (limits.PlaylistSegments + limits.RetentionSeconds + 8));
    }

    private void Sweep(HlsCacheOptions limits)
    {
        try
        {
            var now = clock.GetUtcNow();
            var idle = TimeSpan.FromSeconds(limits.IdleTimeoutSeconds);
            lock (_gate)
            {
                foreach (var session in _sessions.Values)
                {
                    if (session.IsIdle(now, idle))
                    {
                        session.Dispose();
                    }
                }
            }

            _cache.Value.Sweep(now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailure(ex);
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        if (_cache.IsValueCreated)
        {
            _cache.Value.Dispose();
        }
    }

    private void LogFailure(Exception ex)
    {
        Interlocked.Increment(ref _workerFailures);
        logger.LogWarning("A PseudoTV HLS cache or worker operation ended with {ErrorType}.", ex.GetType().Name);
    }
}

public sealed record HlsStreamingDiagnostics(int ActivePlaylists, HlsCacheStatistics? Cache, long WorkerFailures);

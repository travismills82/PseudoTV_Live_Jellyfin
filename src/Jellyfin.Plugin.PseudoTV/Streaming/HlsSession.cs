using System.Globalization;
using System.Text;
using Jellyfin.Plugin.PseudoTV.LiveTv;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

internal sealed class HlsSession : IDisposable
{
    public const string MediaType = "application/vnd.apple.mpegurl";
    public const long Initialization = -1;
    private const int TargetDuration = 2;

    private readonly object _gate = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly HlsCache _cache;
    private readonly IPseudoTvLineup _lineup;
    private readonly TimeProvider _clock;
    private readonly Queue<PlaylistSegment> _window = [];
    private readonly Dictionary<Guid, double> _sources = [];
    private readonly TaskCompletionSource<string?> _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset _lastAccess;
    private long _sequence;
    private long _discontinuities;
    private bool _disposed;
    private bool _attached;
    private CancellationTokenRegistration _lifetime;

    public HlsSession(FfmpegChannelStream source, HlsCache cache, IPseudoTvLineup lineup, TimeProvider clock, long reservedBytes)
    {
        Source = source;
        ReservedBytes = reservedBytes;
        Cancellation = _closed.Token;
        _cache = cache;
        _lineup = lineup;
        _clock = clock;
        _lastAccess = clock.GetUtcNow();
    }

    public Guid Id { get; } = Guid.NewGuid();
    public FfmpegChannelStream Source { get; }
    public long ReservedBytes { get; }
    public CancellationToken Cancellation { get; }
    public Task Worker { get; set; } = Task.CompletedTask;

    public void AttachLifetime(CancellationToken lifetime)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _attached = true;
                _lifetime = lifetime.Register(_closed.Cancel);
            }
        }
    }

    public bool Initialize(byte[] bytes, string codec)
    {
        lock (_gate)
        {
            var stored = !_disposed && !_closed.IsCancellationRequested
                && _cache.Store(Source.ChannelId, Id, Initialization, bytes, null, _lineup.Options.Hls, _clock.GetUtcNow());
            _initialized.TrySetResult(stored ? codec : null);
            return stored;
        }
    }

    public bool Publish(MediaFragment fragment)
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var limits = _lineup.Options.Hls;
            if (_disposed || _closed.IsCancellationRequested || !limits.Enabled
                || !_cache.Store(Source.ChannelId, Id, _sequence, fragment.Bytes, fragment.Start, limits, now))
            {
                return false;
            }

            _window.Enqueue(new PlaylistSegment(_sequence++, fragment.Duration, fragment.Discontinuity));
            var duration = _window.Sum(segment => segment.Duration);
            while (_window.Count > limits.PlaylistSegments &&
                   duration - _window.Peek().Duration >= TargetDuration * 3)
            {
                var expired = _window.Dequeue();
                duration -= expired.Duration;
                _cache.Expire(Id, expired.Sequence, now.AddSeconds(limits.RetentionSeconds));
                _discontinuities += expired.Discontinuity ? 1 : 0;
            }

            // A malformed stream cannot pin an unlimited number of unusually short fragments.
            if (_window.Count > limits.PlaylistSegments + 24)
            {
                return false;
            }

            if (duration >= TargetDuration * 3)
            {
                _ready.TrySetResult();
            }

            return true;
        }
    }

    public HlsFragmentLease? Open(long sequence)
        => _cache.Open(Id, sequence, _clock.GetUtcNow());

    public async Task<string?> CreateMaster(string mediaPath, CancellationToken requestAborted)
    {
        string? codec;
        try
        {
            codec = await _initialized.Task.WaitAsync(TimeSpan.FromSeconds(15), requestAborted).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        if (codec is null || Cancellation.IsCancellationRequested)
        {
            return null;
        }

        var profile = Source.Profile;
        return FormattableString.Invariant(
            $"#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS\n#EXT-X-STREAM-INF:BANDWIDTH={(profile.VideoBitrateKbps + profile.AudioBitrateKbps) * 1100},RESOLUTION={profile.Width}x{profile.Height},CODECS=\"{codec},mp4a.40.2\"\n{mediaPath}\n");
    }

    public async Task<string?> CreateMedia(string query, CancellationToken requestAborted)
    {
        try
        {
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), requestAborted).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed || Cancellation.IsCancellationRequested || _window.Count == 0)
            {
                return null;
            }

            var result = new StringBuilder(512)
                .AppendLine("#EXTM3U")
                .AppendLine("#EXT-X-VERSION:7")
                .AppendLine("#EXT-X-INDEPENDENT-SEGMENTS")
                .Append(CultureInfo.InvariantCulture, $"#EXT-X-TARGETDURATION:{TargetDuration}\n")
                .Append(CultureInfo.InvariantCulture, $"#EXT-X-MEDIA-SEQUENCE:{_window.Peek().Sequence}\n")
                .Append(CultureInfo.InvariantCulture, $"#EXT-X-DISCONTINUITY-SEQUENCE:{_discontinuities}\n")
                .Append(CultureInfo.InvariantCulture, $"#EXT-X-MAP:URI=\"init.mp4{query}\"\n");
            foreach (var entry in _window)
            {
                if (entry.Discontinuity)
                {
                    result.AppendLine("#EXT-X-DISCONTINUITY");
                }

                result.Append(CultureInfo.InvariantCulture, $"#EXTINF:{entry.Duration:0.000},\nsegment/{entry.Sequence}.m4s{query}\n");
            }

            return result.ToString();
        }
    }

    public void MarkSource(Guid source, double sentUntil)
    {
        lock (_gate)
        {
            _sources[source] = sentUntil;
        }
    }

    public Guid[] RecentSources()
    {
        lock (_gate)
        {
            // The transport starts at one second and the muxed time base may shift slightly.
            // Keep conservative provenance for sources before the oldest still accessible fragment.
            var horizon = _cache.EarliestMediaTime(Id, _clock.GetUtcNow()) - 5;
            foreach (var (id, sentUntil) in _sources.ToArray())
            {
                if (sentUntil < horizon)
                {
                    _sources.Remove(id);
                }
            }

            return _sources.Keys.ToArray();
        }
    }

    public void Touch()
    {
        lock (_gate)
        {
            _lastAccess = _clock.GetUtcNow();
        }
    }

    public bool IsIdle(DateTimeOffset now, TimeSpan idle)
    {
        lock (_gate)
        {
            var startup = !_ready.Task.IsCompleted && idle < TimeSpan.FromSeconds(20);
            return now - _lastAccess >= (startup ? TimeSpan.FromSeconds(20) : idle);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _closed.Cancel();
            _initialized.TrySetResult(null);
            _ready.TrySetResult();
            _lifetime.Dispose();
            _closed.Dispose();
            if (_attached)
            {
                Source.Dispose();
            }
        }
    }

    private sealed record PlaylistSegment(long Sequence, double Duration, bool Discontinuity);
}

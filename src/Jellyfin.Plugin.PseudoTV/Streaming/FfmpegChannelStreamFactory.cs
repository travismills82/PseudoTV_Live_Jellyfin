using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using Jellyfin.Data.Events;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.PseudoTV.Artwork;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Owns bounded native tuner reservations and launches encoders only for active readers.</summary>
public sealed class FfmpegChannelStreamFactory : IDisposable
{
    private static readonly TimeSpan TransportStallTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HlsEncoderStartupTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HlsEncoderStallTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan HlsMuxerStallTimeout = TimeSpan.FromSeconds(30);

    private readonly IPseudoTvLineup _lineup;
    private readonly PseudoTvBroadcast _broadcast;
    private readonly SharedTvAccess _access;
    private readonly IServerApplicationHost _host;
    private readonly IUserManager _users;
    private readonly IMediaEncoder _encoder;
    private readonly IMediaSourceManager _mediaSources;
    private readonly IConfigurationManager _configuration;
    private readonly ILocalizationManager _languages;
    private readonly LiveSubtitleFiles _subtitleFiles;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly GraphicWatermarks _graphics;
    private readonly TimeProvider _time;
    private readonly ILogger<FfmpegChannelStreamFactory> _logger;
    private readonly ConcurrentDictionary<Guid, FfmpegChannelStream> _sessions = new();
    private readonly SemaphoreSlim _hardwareProbeLock = new(1);
    private readonly Dictionary<(string Ffmpeg, HardwareAcceleration Encoder, string Device), (bool Passed, DateTimeOffset Time)> _hardwareProbes = new();
    private readonly object _sessionLock = new();
    private int _processes;
    private int _readers;
    private string _runtimeAcceleration = "Not tested";

    public FfmpegChannelStreamFactory(
        IPseudoTvLineup lineup, PseudoTvBroadcast broadcast, SharedTvAccess access, IServerApplicationHost host,
        IUserManager users, IMediaEncoder encoder, IMediaSourceManager mediaSources,
        IConfigurationManager configuration, IApplicationPaths paths, ILocalizationManager languages,
        IHostApplicationLifetime lifetime, GraphicWatermarks graphics, TimeProvider time,
        ILogger<FfmpegChannelStreamFactory> logger)
    {
        _lineup = lineup;
        _broadcast = broadcast;
        _access = access;
        _host = host;
        _users = users;
        _encoder = encoder;
        _mediaSources = mediaSources;
        _configuration = configuration;
        _languages = languages;
        _subtitleFiles = new LiveSubtitleFiles(paths.CachePath);
        _lifetime = lifetime;
        _graphics = graphics;
        _time = time;
        _logger = logger;
        _users.OnUserUpdated += OnUserUpdated;
    }

    public StreamDiagnostics GetDiagnostics()
        => new(_sessions.Count, Volatile.Read(ref _readers), Volatile.Read(ref _processes), Volatile.Read(ref _runtimeAcceleration));

    internal FfmpegChannelStream Create(Guid channelId, string tunerId, Guid viewerId)
    {
        lock (_sessionLock)
        {
            var options = _lineup.Options;
            options.Validate();
            if (!options.Enabled || _sessions.Count >= options.MaximumStreams || _lifetime.ApplicationStopping.IsCancellationRequested)
            {
                throw new InvalidOperationException("No PseudoTV tuner is available.");
            }

            var id = Guid.NewGuid();
            var source = Describe(Guid.NewGuid().ToString("N"), options);
            var localBase = _host.GetLocalApiUrl(IPAddress.Loopback.ToString(), Uri.UriSchemeHttp, _host.HttpPort);
            source.Path = $"{localBase}/PseudoTv/Transport/{id:N}/stream.ts";
            var stream = new FfmpegChannelStream(this, _access, id, channelId, tunerId, viewerId, source, options, _lifetime.ApplicationStopping);
            if (!_sessions.TryAdd(id, stream))
            {
                stream.Dispose();
                throw new InvalidOperationException("Unable to reserve the PseudoTV tuner.");
            }

            return stream;
        }
    }

    internal MediaSourceInfo Describe(string id) => Describe(id, _lineup.Options);

    private static MediaSourceInfo Describe(string id, NativeTvOptions options)
        => new()
        {
            Id = id,
            Name = PseudoTvTuner.DisplayName,
            Protocol = MediaProtocol.Http,
            Container = "ts",
            IsInfiniteStream = true,
            RequiresOpening = true,
            RequiresClosing = true,
            SupportsDirectPlay = false,
            SupportsDirectStream = true,
            SupportsTranscoding = true,
            SupportsProbing = false,
            AnalyzeDurationMs = 1_000,
            BufferMs = 0,
            Bitrate = (options.VideoBitrateKbps + options.AudioBitrateKbps) * 1000,
            MediaStreams =
            [
                new MediaStream
                {
                    Index = 0, Type = MediaStreamType.Video, Codec = "h264", IsInterlaced = false,
                    Width = options.Width, Height = options.Height, AverageFrameRate = options.FramesPerSecond,
                    RealFrameRate = options.FramesPerSecond, BitRate = options.VideoBitrateKbps * 1000
                },
                new MediaStream
                {
                    Index = 1, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, ChannelLayout = "stereo",
                    SampleRate = 48000, BitRate = options.AudioBitrateKbps * 1000
                }
            ]
        };

    internal Stream? OpenTransport(Guid id)
        => _sessions.TryGetValue(id, out var stream) && stream.AllowNativeEncoder ? stream.OpenTransport() : null;

    internal FfmpegChannelStream? FindLiveStream(Guid channelId, string liveStreamId)
        => _sessions.Values.FirstOrDefault(stream => stream.ChannelId == channelId
            && string.Equals(stream.LiveStreamId, liveStreamId, StringComparison.Ordinal));

    internal void OnRemoved(Guid id, bool hadReader, string? liveStreamId)
    {
        _sessions.TryRemove(id, out _);
        if (hadReader)
        {
            Interlocked.Decrement(ref _readers);
        }

        if (!string.IsNullOrEmpty(liveStreamId) && !_lifetime.ApplicationStopping.IsCancellationRequested)
        {
            _ = CloseServerReservation(liveStreamId);
        }
    }

    private async Task CloseServerReservation(string liveStreamId)
    {
        try
        {
            await _mediaSources.CloseLiveStream(liveStreamId).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Unable to close a Jellyfin tuner reservation ({ErrorType}).", exception.GetType().Name);
        }
    }

    internal void OnReaderAttached() => Interlocked.Increment(ref _readers);

    internal async Task WriteChannel(
        Guid channelId, Guid viewerId, NativeTvOptions profile, System.IO.Pipelines.PipeWriter output,
        Action<Guid, double>? sourceTime, Action onAccessRevoked, CancellationToken cancellationToken)
    {
        var ffmpeg = _encoder.EncoderPath;
        if (string.IsNullOrWhiteSpace(ffmpeg) || !Path.IsPathFullyQualified(ffmpeg) || !File.Exists(ffmpeg))
        {
            throw new InvalidOperationException("Jellyfin FFmpeg is unavailable.");
        }

        var configuredDevice = _configuration.GetEncodingOptions().VaapiDevice;
        var renderDevice = string.IsNullOrWhiteSpace(configuredDevice) ? "/dev/dri/renderD128" : configuredDevice;
        var acceleration = await ChooseAcceleration(ffmpeg, profile.HardwareAcceleration, renderDevice, cancellationToken)
            .ConfigureAwait(false);
        var continuity = new MpegTsContinuity();
        var cursor = _time.GetUtcNow();
        var transportOffset = TimeSpan.FromSeconds(1);
        var frame = TimeSpan.FromSeconds(1d / profile.FramesPerSecond);
        var liveHls = sourceTime is not null;
        var viewer = viewerId == Guid.Empty ? null : _users.GetUserById(viewerId);
        var defaultSubtitles = profile.UseViewerSubtitlePreferences && viewerId != Guid.Empty
            ? new LiveSubtitleSettings { Mode = LiveSubtitleMode.ViewerPreference }
            : null;
        LiveSubtitleInput? lastSubtitle = null;
        var subtitleWriteTime = DateTime.MinValue;
        LiveSubtitleCues? cachedCues = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            if (_broadcast.GetChannel(channelId) is not { } channel || !_access.IsSessionAllowed(viewerId))
            {
                onAccessRevoked();
                return;
            }

            var now = _time.GetUtcNow();
            // Long-running FFmpeg segments are paced at input frame rate. Skip elapsed wall time after an abnormal delay.
            if (now - cursor > TimeSpan.FromSeconds(1))
            {
                cursor = now;
            }

            var programme = _broadcast.GetCurrent(channelId, cursor);
            var end = programme?.End ?? cursor.AddSeconds(3);
            var duration = end - cursor;
            var frames = Math.Round(duration.TotalSeconds * profile.FramesPerSecond);
            if (frames < 1)
            {
                cursor = end;
                continue;
            }

            duration = TimeSpan.FromSeconds(frames / profile.FramesPerSecond);
            var input = programme?.MediaId is { } itemId
                ? Resolve(itemId, programme.Kind == ProgrammeKind.Media ? channel.Subtitles ?? defaultSubtitles : null, viewer)
                : null;
            var seek = programme?.PositionAt(cursor) ?? TimeSpan.Zero;
            var sourceId = input is not null ? programme?.MediaId : null;
            if (sourceId.HasValue)
            {
                sourceTime?.Invoke(sourceId.Value, (transportOffset + duration).TotalSeconds);
            }

            var graphic = await _graphics.ForProgramme(channel, _lineup.Options.DefaultGraphicWatermarkId,
                programme?.Kind == ProgrammeKind.Filler, cancellationToken).ConfigureAwait(false);
            if (graphic?.SourceItemId is Guid artworkId)
            {
                sourceTime?.Invoke(artworkId, (transportOffset + duration).TotalSeconds);
            }

            var result = await RunAuthorized(channel, input, sourceId, acceleration, seek, duration, transportOffset, graphic)
                .ConfigureAwait(false);

            if (!result.Passed && acceleration != HardwareAcceleration.Software)
            {
                _logger.LogWarning("PseudoTV hardware processing failed. Switching this stream to software.");
                acceleration = HardwareAcceleration.Software;
                Volatile.Write(ref _runtimeAcceleration, "Software fallback");
                var rendered = AlignedElapsed(result.LastPcr, transportOffset, frame, duration);
                var remaining = duration - rendered;
                if (remaining >= frame && !(liveHls && result.Stalled))
                {
                    var backup = await RunAuthorized(channel, input, sourceId, acceleration, seek + rendered,
                        remaining, transportOffset + rendered, graphic).ConfigureAwait(false);
                    result = backup with
                    {
                        LastPcr = backup.LastPcr == TimeSpan.Zero ? result.LastPcr : backup.LastPcr,
                        SentPackets = result.SentPackets || backup.SentPackets
                    };
                }
            }

            if (result.Passed)
            {
                var fallback = acceleration == HardwareAcceleration.Software
                    && profile.HardwareAcceleration != HardwareAcceleration.Software;
                Volatile.Write(ref _runtimeAcceleration, fallback ? "Software fallback" : acceleration.ToString());
            }

            var complete = AlignedElapsed(result.LastPcr, transportOffset, frame, duration);
            if (complete < duration - TimeSpan.FromMilliseconds(180))
            {
                _logger.LogWarning("A PseudoTV programme ended early. Inserting a generated station slate.");
                var slate = await RunAuthorized(channel, null, null, HardwareAcceleration.Software, TimeSpan.Zero,
                    duration - complete, transportOffset + complete, graphic).ConfigureAwait(false);
                if (slate.LastPcr == TimeSpan.Zero)
                {
                    throw new IOException("PseudoTV could not produce a stream.");
                }
            }

            transportOffset += duration;
            cursor = end;
        }

        async Task<SegmentResult> RunAuthorized(ChannelDefinition channel, VideoInput? source, Guid? mediaId, HardwareAcceleration mode,
            TimeSpan offset, TimeSpan length, TimeSpan timestamp, GraphicOverlay? graphic)
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var guard = GuardSourceAccess(mediaId, graphic?.SourceItemId, lifetime);
            try
            {
                using var subtitles = await PrepareSubtitles(source?.Subtitle, offset, length, lifetime.Token).ConfigureAwait(false);
                var result = await RunSegment(ffmpeg, source, profile, mode, renderDevice, offset, length, timestamp, channel, graphic,
                    continuity, output, liveHls, lifetime.Token, subtitles).ConfigureAwait(false);
                if (subtitles is not null && !result.Passed && !result.SentPackets && !(liveHls && result.Stalled))
                {
                    _logger.LogWarning("PseudoTV could not render live subtitles. Playing this programme without captions.");
                    return await RunSegment(ffmpeg, source, profile, mode, renderDevice, offset, length, timestamp, channel, graphic,
                        continuity, output, liveHls, lifetime.Token).ConfigureAwait(false);
                }

                return result;
            }
            finally
            {
                lifetime.Cancel();
                await guard.ConfigureAwait(false);
            }
        }

        async Task<LiveSubtitleFiles.RenderFile?> PrepareSubtitles(
            LiveSubtitleInput? track, TimeSpan offset, TimeSpan duration, CancellationToken token)
        {
            if (track is null)
            {
                return null;
            }

            try
            {
                var writeTime = File.GetLastWriteTimeUtc(track.FilePath);
                if (track != lastSubtitle || subtitleWriteTime != writeTime)
                {
                    lastSubtitle = track;
                    subtitleWriteTime = writeTime;
                    cachedCues = null;
                    cachedCues = await ReadSubtitle(ffmpeg, track, token).ConfigureAwait(false);
                }

                var text = cachedCues?.ForSegment(offset, duration);
                return text is null ? null : _subtitleFiles.Create(text);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("PseudoTV could not prepare live subtitles ({ErrorType}).", exception.GetType().Name);
                return null;
            }
        }

        async Task GuardSourceAccess(Guid? mediaId, Guid? artworkId, CancellationTokenSource lifetime)
        {
            using var check = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
            try
            {
                while (!lifetime.IsCancellationRequested)
                {
                    if (_broadcast.GetChannel(channelId) is null || !_access.IsSessionAllowed(viewerId)
                        || (mediaId.HasValue && _access.FindShared(mediaId.Value) is null)
                        || (artworkId.HasValue && _access.FindShared(artworkId.Value) is null))
                    {
                        onAccessRevoked();
                        lifetime.Cancel();
                        return;
                    }

                    if (!await check.WaitForNextTickAsync(lifetime.Token).ConfigureAwait(false))
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
            catch
            {
                onAccessRevoked();
                lifetime.Cancel();
                throw;
            }
        }
    }

    internal async Task RemuxHls(Stream source, Func<byte[], string, bool> initialize, Func<MediaFragment, bool> publish,
        CancellationToken cancellationToken)
    {
        var ffmpeg = _encoder.EncoderPath;
        if (string.IsNullOrWhiteSpace(ffmpeg) || !Path.IsPathFullyQualified(ffmpeg) || !File.Exists(ffmpeg))
        {
            throw new InvalidOperationException("Jellyfin FFmpeg is unavailable.");
        }

        using var process = StartTracked(FfmpegArguments.FragmentedMp4(ffmpeg));
        using var stopping = cancellationToken.Register(static state => Kill((Process)state!), process);
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = PumpInput();
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, relay.Token);
        var output = new FragmentedMp4(process.StandardOutput.BaseStream);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            stall.CancelAfter(TransportStallTimeout);
            var initialization = await output.ReadInitializationAsync(stall.Token).ConfigureAwait(false);
            if (!initialize(initialization, output.VideoCodec))
            {
                return;
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                // Give the encoder time to replace a stalled programme input and emit a full fragment.
                stall.CancelAfter(HlsMuxerStallTimeout);
                if (!publish(await output.ReadFragmentAsync(stall.Token).ConfigureAwait(false)))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && stall.IsCancellationRequested)
        {
            throw new TimeoutException("The live HLS muxer stopped producing output.", exception);
        }
        finally
        {
            relay.Cancel();
            Kill(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            Interlocked.Decrement(ref _processes);
            try
            {
                await Task.WhenAll(pump, stderr).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // A cancelled input pipe or terminated muxer ends the pump.
            }
        }

        async Task PumpInput()
        {
            try
            {
                await source.CopyToAsync(process.StandardInput.BaseStream, 64 * 1024, relay.Token).ConfigureAwait(false);
            }
            finally
            {
                await process.StandardInput.BaseStream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private VideoInput? Resolve(Guid itemId, LiveSubtitleSettings? subtitles, User? viewer)
    {
        var item = _access.FindShared(itemId);
        if (item is not Video && item is not MediaBrowser.Controller.Entities.Audio.Audio)
        {
            return null;
        }

        var source = _mediaSources.GetStaticMediaSources(item, false)
            .FirstOrDefault(candidate => candidate.Protocol == MediaProtocol.File
                && string.Equals(candidate.Path, item.Path, StringComparison.Ordinal)
                && Path.IsPathFullyQualified(candidate.Path) && File.Exists(candidate.Path));
        if (source is null)
        {
            return null;
        }

        var audioTracks = source.MediaStreams
            .Where(track => track.Type == MediaStreamType.Audio && !track.IsExternal)
            .OrderBy(track => track.Index)
            .ToArray();
        var audioOrdinal = 0;
        if (audioTracks.Length > 1 && item is Video && viewer is not null)
        {
            _mediaSources.SetDefaultAudioAndSubtitleStreamIndices(item, source, viewer);
            // Jellyfin selects by its media stream index. FFmpeg maps by the embedded audio ordinal.
            audioOrdinal = Math.Max(0, Array.FindIndex(audioTracks, track => track.Index == source.DefaultAudioStreamIndex));
        }

        var subtitle = subtitles is { Mode: not LiveSubtitleMode.Off } && item is Video
            ? LiveSubtitleSource.Resolve(source, subtitles, viewer, _languages, audioTracks.ElementAtOrDefault(audioOrdinal)?.Language)
            : null;
        return new VideoInput(source.Path, item is Video,
            item is MediaBrowser.Controller.Entities.Audio.Audio || audioTracks.Length > 0,
            subtitle, audioOrdinal);
    }

    private async Task<LiveSubtitleCues?> ReadSubtitle(string ffmpeg, LiveSubtitleInput subtitle, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        using var process = StartTracked(FfmpegArguments.ExtractSubtitle(ffmpeg, subtitle));
        using var stopping = timeout.Token.Register(static state => Kill((Process)state!), process);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            using var extracted = new MemoryStream();
            var buffer = new byte[8192];
            var output = process.StandardOutput.BaseStream;
            while (true)
            {
                var count = await output.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                if (extracted.Length + count > LiveSubtitleCues.MaximumExtractedBytes)
                {
                    return null;
                }

                extracted.Write(buffer, 0, count);
            }

            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0
                ? LiveSubtitleCues.Read(Encoding.UTF8.GetString(extracted.GetBuffer(), 0, (int)extracted.Length))
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("PseudoTV subtitle extraction exceeded the playout startup limit.");
            return null;
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            Interlocked.Decrement(ref _processes);
            try
            {
                await stderr.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
            }
        }
    }

    private async Task<HardwareAcceleration> ChooseAcceleration(
        string ffmpeg, HardwareAcceleration requested, string renderDevice, CancellationToken cancellationToken)
    {
        if (requested == HardwareAcceleration.Software)
        {
            return requested;
        }

        await _hardwareProbeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var key = (ffmpeg, requested, renderDevice);
            var now = _time.GetUtcNow();
            if (!_hardwareProbes.TryGetValue(key, out var cached) || now - cached.Time > TimeSpan.FromMinutes(5))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var passed = false;
                try
                {
                    using var process = StartTracked(FfmpegArguments.Probe(ffmpeg, requested, renderDevice));
                    try
                    {
                        using var closeProcess = timeout.Token.Register(static state => Kill((Process)state!), process);
                        await Task.WhenAll(
                            process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                            process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                            process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
                        passed = process.ExitCode == 0;
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _processes);
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning("PseudoTV hardware encoder probe timed out.");
                }

                _hardwareProbes.Clear();
                cached = (passed, now);
                _hardwareProbes.Add(key, cached);
            }

            if (!cached.Passed)
            {
                Volatile.Write(ref _runtimeAcceleration, "Software fallback");
            }

            return cached.Passed ? requested : HardwareAcceleration.Software;
        }
        finally
        {
            _hardwareProbeLock.Release();
        }
    }

    private async Task<SegmentResult> RunSegment(
        string ffmpeg, VideoInput? input, NativeTvOptions profile, HardwareAcceleration acceleration, string renderDevice,
        TimeSpan seek, TimeSpan duration, TimeSpan transportOffset, ChannelDefinition channel, GraphicOverlay? graphic,
        MpegTsContinuity continuity, System.IO.Pipelines.PipeWriter output, bool liveHls,
        CancellationToken cancellationToken, LiveSubtitleFiles.RenderFile? subtitles = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = StartTracked(FfmpegArguments.Segment(ffmpeg, input, profile, acceleration, renderDevice,
            seek, duration, transportOffset, channel, graphic, subtitles));
        using var closeProcess = cancellationToken.Register(static state => Kill((Process)state!), process);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        var graphicWrite = graphic is null ? Task.CompletedTask : WriteGraphic();
        var latestPcr = TimeSpan.Zero;
        var sentPackets = false;
        var waitingOnReader = false;
        var encoderStallTimeout = liveHls ? HlsEncoderStallTimeout : TransportStallTimeout;
        // A new input can need more time for seeking and stream probing before emitting its first packet.
        var outputTimeout = liveHls ? HlsEncoderStartupTimeout : TransportStallTimeout;
        using var stallTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var packetCount = MpegTsContinuity.PacketSize * 7;
            var stdout = process.StandardOutput.BaseStream;
            while (true)
            {
                stallTimeout.CancelAfter(outputTimeout);
                var payload = output.GetMemory(packetCount)[..packetCount];
                var count = await stdout.ReadAtLeastAsync(payload, packetCount, false, stallTimeout.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                if (count % MpegTsContinuity.PacketSize != 0)
                {
                    throw new InvalidDataException("FFmpeg emitted a truncated transport packet.");
                }

                var lastPcr = continuity.Normalize(payload.Span[..count], transportOffset);
                if (lastPcr != TimeSpan.Zero)
                {
                    latestPcr = lastPcr;
                }

                output.Advance(count);
                sentPackets = true;
                outputTimeout = encoderStallTimeout;
                waitingOnReader = true;
                stallTimeout.CancelAfter(TransportStallTimeout);
                var flushed = await output.FlushAsync(stallTimeout.Token).ConfigureAwait(false);
                if (flushed.IsCanceled || flushed.IsCompleted)
                {
                    throw new OperationCanceledException("The PseudoTV stream reader disconnected.");
                }

                waitingOnReader = false;
            }

            outputTimeout = encoderStallTimeout;
            stallTimeout.CancelAfter(outputTimeout);
            await process.WaitForExitAsync(stallTimeout.Token).ConfigureAwait(false);
            await Task.WhenAll(stderr, graphicWrite).ConfigureAwait(false);
            return new SegmentResult(process.ExitCode == 0, latestPcr, sentPackets);
        }
        catch (OperationCanceledException) when (!waitingOnReader && !cancellationToken.IsCancellationRequested && stallTimeout.IsCancellationRequested)
        {
            _logger.LogWarning("A PseudoTV encoder stopped producing packets for {TimeoutSeconds} seconds.", outputTimeout.TotalSeconds);
            return new SegmentResult(false, latestPcr, sentPackets, Stalled: true);
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            Interlocked.Decrement(ref _processes);
            try
            {
                await graphicWrite.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The pipe was closed during shutdown.
            }
        }

        async Task WriteGraphic()
        {
            try
            {
                await using var inputPipe = process.StandardInput.BaseStream;
                await inputPipe.WriteAsync(graphic!.Image.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // A failed encoder can close the graphic pipe early. The process exit reports the failure.
            }
        }
    }

    private Process StartTracked(ProcessStartInfo startInfo)
    {
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Unable to start Jellyfin FFmpeg.");
        Interlocked.Increment(ref _processes);
        return process;
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between the state check and kill.
        }
    }

    private static TimeSpan AlignedElapsed(TimeSpan pcr, TimeSpan start, TimeSpan frame, TimeSpan duration)
    {
        if (pcr < start)
        {
            return TimeSpan.Zero;
        }

        var frames = Math.Floor((pcr - start).TotalSeconds / frame.TotalSeconds + 1.00001);
        return TimeSpan.FromTicks(Math.Min(duration.Ticks, (long)(frame.Ticks * frames)));
    }

    private void OnUserUpdated(object? sender, GenericEventArgs<User> args)
    {
        var viewer = args.Argument.Id;
        if (_access.IsViewerAllowed(viewer))
        {
            return;
        }

        foreach (var session in _sessions.Values.Where(session => session.ViewerId == viewer))
        {
            session.Revoke();
        }
    }

    public void Dispose()
    {
        _users.OnUserUpdated -= OnUserUpdated;
        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }

        _hardwareProbeLock.Dispose();
        _subtitleFiles.Dispose();
    }

    internal void LogStreamError(Guid channelId, Type errorType)
        => _logger.LogWarning("PseudoTV channel {ChannelId} ended with {ErrorType}.", channelId, errorType.Name);

    private sealed record SegmentResult(bool Passed, TimeSpan LastPcr, bool SentPackets, bool Stalled = false);
}

public sealed record StreamDiagnostics(int Reservations, int ActiveReaders, int FfmpegProcesses, string HardwareAcceleration);

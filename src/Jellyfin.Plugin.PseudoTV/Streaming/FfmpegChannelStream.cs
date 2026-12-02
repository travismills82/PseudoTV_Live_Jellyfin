using System.IO.Pipelines;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

internal sealed class FfmpegChannelStream(
    FfmpegChannelStreamFactory owner,
    SharedTvAccess access,
    Guid id,
    Guid channelId,
    string tunerId,
    Guid viewerId,
    MediaSourceInfo source,
    NativeTvOptions profile,
    CancellationToken stopping) : ILiveStream, IDirectStreamProvider
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _close = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    private bool _opened;
    private bool _disposed;
    private bool _hasReader;
    private int _authorizationRevoked;
    private MediaSourceInfo _source = source;

    internal Guid ChannelId => channelId;
    internal Guid ViewerId => viewerId;
    internal NativeTvOptions Profile => profile;
    internal bool AllowNativeEncoder => viewerId == Guid.Empty;
    internal string? LiveStreamId => _source.LiveStreamId;
    internal bool CanUseCurrentRequest => viewerId != Guid.Empty
        && access.TryAuthorizeRequest(out var requester) && requester == viewerId;

    internal Stream? OpenHlsTransport(Action<Guid, double> sourceTime, out CancellationToken lifetime)
    {
        lock (_gate)
        {
            lifetime = default;
            if (_disposed || !CanUseCurrentRequest)
            {
                return null;
            }

            lifetime = _close.Token;
            return OpenTransport(sourceTime);
        }
    }

    public int ConsumerCount { get; set; } = 1;
    public string OriginalStreamId { get; set; } = string.Empty;
    public string UniqueId => _source.Id;
    public string TunerHostId => tunerId;
    public bool EnableStreamSharing => false;
    public MediaSourceInfo MediaSource
    {
        get => access.RequestBelongsTo(viewerId) ? _source : throw new ResourceNotFoundException();
        set => _source = value;
    }

    public Task Open(CancellationToken openCancellationToken)
    {
        openCancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_opened)
            {
                _opened = true;
                _ = ExpireReservation(_close.Token);
            }
        }

        return Task.CompletedTask;
    }

    public Task Close()
    {
        Remove(closeServerReservation: false);
        return Task.CompletedTask;
    }

    public Stream GetStream()
    {
        if (!access.TryAuthorizeRequest(out var requestViewer) || requestViewer != viewerId)
        {
            return Stream.Null;
        }

        return OpenTransport(isDirectRequest: true) ?? Stream.Null;
    }

    internal Stream? OpenTransport(Action<Guid, double>? sourceTime = null, bool isDirectRequest = false)
    {
        lock (_gate)
        {
            if (!_opened || _disposed || _hasReader || (viewerId != Guid.Empty && !access.IsViewerAllowed(viewerId)))
            {
                return null;
            }

            _hasReader = true;
            owner.OnReaderAttached();
            var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 256 * 1024, resumeWriterThreshold: 128 * 1024));
            _ = Produce(pipe.Writer, sourceTime, isDirectRequest, _close.Token);
            return pipe.Reader.AsStream();
        }
    }

    private async Task Produce(PipeWriter writer, Action<Guid, double>? sourceTime, bool isDirectRequest,
        CancellationToken cancellationToken)
    {
        // The reader attaches while holding the session gate. The writer completes independently.
        await Task.Yield();
        try
        {
            await owner.WriteChannel(channelId, viewerId, profile, writer, sourceTime, MarkRevoked, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            owner.LogStreamError(channelId, ex.GetType());
        }
        finally
        {
            // Jellyfin's progressive reader retries an ordinary EOF.
            // Terminate that response promptly for a revoked direct request.
            var error = isDirectRequest && Volatile.Read(ref _authorizationRevoked) != 0
                ? new OperationCanceledException("Live TV access was revoked.")
                : null;
            await writer.CompleteAsync(error).ConfigureAwait(false);
            Dispose();
        }
    }

    private async Task ExpireReservation(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_gate)
        {
            if (!_hasReader)
            {
                Dispose();
            }
        }
    }

    private void MarkRevoked() => Volatile.Write(ref _authorizationRevoked, 1);

    internal void Revoke()
    {
        MarkRevoked();
        Dispose();
    }

    public void Dispose() => Remove(closeServerReservation: true);

    private void Remove(bool closeServerReservation)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _close.Cancel();
            _close.Dispose();
            owner.OnRemoved(id, _hasReader, closeServerReservation ? _source.LiveStreamId : null);
        }
    }
}

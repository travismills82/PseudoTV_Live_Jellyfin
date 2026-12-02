using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Publishes the virtual tuner as a native Jellyfin tuner host.</summary>
public sealed class PseudoTvTuner(PseudoTvBroadcast broadcast, SharedTvAccess access, FfmpegChannelStreamFactory streams) : ITunerHost
{
    public const string TunerType = "pseudotv-live";
    public const string DisplayName = "PseudoTV Live for Jellyfin";

    public string Name => DisplayName;
    public string Type => TunerType;
    public bool IsSupported => true;

    public Task<List<ChannelInfo>> GetChannels(bool enableCache, CancellationToken cancellationToken)
        => Task.FromResult(broadcast.GetChannels(cancellationToken));

    public Task<List<TunerHostInfo>> DiscoverDevices(int discoveryDurationMs, CancellationToken cancellationToken)
        => Task.FromResult<List<TunerHostInfo>>([]);

    public Task<List<MediaSourceInfo>> GetChannelStreamMediaSources(string channelId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!PseudoTvBroadcast.TryParseExternalId(channelId, out var id) || broadcast.GetChannel(id) is null
            || !access.TryAuthorizeRequest(out _))
        {
            throw new FileNotFoundException("PseudoTV channel is unavailable.");
        }

        return Task.FromResult<List<MediaSourceInfo>>([streams.Describe(id.ToString("N"))]);
    }

    public async Task<ILiveStream> GetChannelStream(
        string channelId, string streamId, IList<ILiveStream> currentLiveStreams, CancellationToken cancellationToken)
    {
        if (!PseudoTvBroadcast.TryParseExternalId(channelId, out var id) || broadcast.GetChannel(id) is null
            || broadcast.GetTuner() is not { } tuner || !access.TryAuthorizeRequest(out var viewerId))
        {
            throw new FileNotFoundException("PseudoTV channel is unavailable.");
        }

        var liveStream = streams.Create(id, tuner.Id, viewerId);
        try
        {
            await liveStream.Open(cancellationToken).ConfigureAwait(false);
            return liveStream;
        }
        catch
        {
            liveStream.Dispose();
            throw;
        }
    }
}

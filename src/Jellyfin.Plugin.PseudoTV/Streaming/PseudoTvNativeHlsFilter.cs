using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Routes PseudoTV's native playback negotiation into its bounded HLS output.</summary>
public sealed class PseudoTvNativeHlsFilter(
    ILibraryManager library,
    IPseudoTvLineup lineup,
    SharedTvAccess access,
    FfmpegChannelStreamFactory streams,
    PseudoTvHlsManager hls) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var values = context.RouteData.Values;
        if (!values.TryGetValue("controller", out var controller)
            || controller is not ("DynamicHls" or "HlsSegment")
            || !values.TryGetValue("itemId", out var item)
            || !Guid.TryParse(item?.ToString(), out var nativeId)
            || library.GetItemById<LiveTvChannel>(nativeId) is not { } native
            || !PseudoTvBroadcast.TryParseExternalId(native.ExternalId, out var channel))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "private, no-store";
        context.ActionDescriptor.RouteValues.TryGetValue("action", out var action);
        var options = lineup.Options;
        if (action is not ("GetMasterHlsVideoPlaylist" or "GetLiveHlsStream")
            || !options.Enabled || !options.Hls.Enabled
            || !access.TryAuthorizeRequest(out var viewer) || viewer == Guid.Empty
            || !http.Request.Query.TryGetValue("LiveStreamId", out var ids) || ids.Count != 1 || ids[0] is not { } liveId
            || liveId.Length > 256 || streams.FindLiveStream(channel, liveId) is not { CanUseCurrentRequest: true } source)
        {
            context.Result = new NotFoundResult();
            return;
        }

        if (HttpMethods.IsHead(http.Request.Method))
        {
            http.Response.ContentType = HlsSession.MediaType;
            context.Result = new OkResult();
            return;
        }

        var session = hls.TryStart(source);
        if (session is null)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status503ServiceUnavailable);
            return;
        }

        var path = http.Request.PathBase.Add(new PathString($"/PseudoTV/Hls/{session.Id:N}/media.m3u8")).ToUriComponent();
        var playlist = await session.CreateMaster(path + PseudoTvHlsController.AuthQuery(http), http.RequestAborted).ConfigureAwait(false);
        context.Result = playlist is not null && hls.Find(session.Id) is not null
            ? new ContentResult { ContentType = HlsSession.MediaType, Content = playlist }
            : new StatusCodeResult(StatusCodes.Status503ServiceUnavailable);
    }
}

using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Restricts client-initiated changes to the PseudoTV reservation owner.</summary>
public sealed class NativeStreamAccessFilter(IMediaSourceManager media) : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var route = context.ActionDescriptor.RouteValues;
        if (route.TryGetValue("controller", out var controller) && controller == "MediaInfo"
            && route.TryGetValue("action", out var action) && action == "CloseLiveStream"
            && context.ActionArguments.TryGetValue("liveStreamId", out var value)
            && value is string id && !string.IsNullOrWhiteSpace(id)
            && media.GetLiveStreamInfo(id) is FfmpegChannelStream stream && !stream.CanUseCurrentRequest)
        {
            context.Result = new NotFoundResult();
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}

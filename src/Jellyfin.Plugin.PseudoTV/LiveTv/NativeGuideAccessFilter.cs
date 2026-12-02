using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Applies Live TV entitlement to PseudoTV items surfaced by generic Jellyfin routes.</summary>
public sealed class NativeGuideAccessFilter(ILibraryManager library, SharedTvAccess access)
    : IActionFilter, IResultFilter
{
    private static readonly string[] GuideRouteKeys = ["itemId", "channelId", "programId"];

    public void OnActionExecuting(ActionExecutingContext context)
    {
        // The native image handler has its own viewer-bound policy for browser image requests.
        if (context.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller) && controller == "Image")
        {
            return;
        }

        foreach (var key in GuideRouteKeys)
        {
            if (context.RouteData.Values.TryGetValue(key, out var routeValue) && Guid.TryParse(routeValue?.ToString(), out var id)
                && IsOwned(library.GetItemById(id)) && !CanView())
            {
                context.Result = new NotFoundResult();
                return;
            }
        }
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not ObjectResult response)
        {
            return;
        }

        switch (response.Value)
        {
            case BaseItemDto item when IsLiveDto(item) && !CanView() && IsOwnedDto(item):
                context.Result = new NotFoundResult();
                break;
            case QueryResult<BaseItemDto> page when page.Items.Any(IsLiveDto) && !CanView():
                var before = page.Items.Count;
                page.Items = page.Items.Where(item => !IsOwnedDto(item)).ToArray();
                page.TotalRecordCount = Math.Max(0, page.TotalRecordCount - before + page.Items.Count);
                break;
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private bool CanView() => access.TryAuthorizeRequest(out var viewer) && viewer != Guid.Empty;

    private bool IsOwnedDto(BaseItemDto item) => IsLiveDto(item) && IsOwned(library.GetItemById(item.Id));

    private static bool IsLiveDto(BaseItemDto item) => item.Type is BaseItemKind.TvChannel or BaseItemKind.LiveTvChannel
        or BaseItemKind.Program or BaseItemKind.TvProgram or BaseItemKind.LiveTvProgram;

    private bool IsOwned(BaseItem? item) => item switch
    {
        LiveTvChannel channel => PseudoTvBroadcast.TryParseExternalId(channel.ExternalId, out _),
        LiveTvProgram programme => PseudoTvBroadcast.TryParseExternalId(
            library.GetItemById<LiveTvChannel>(programme.ChannelId)?.ExternalId, out _),
        _ => false
    };
}

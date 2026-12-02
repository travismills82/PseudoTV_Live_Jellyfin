using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Protects administrator-owned PseudoTV DVR jobs and their outputs on native Jellyfin routes.</summary>
public sealed class NativeRecordingAccessFilter(
    ILibraryManager library, ILiveTvManager liveTv, IRecordingsManager recordings,
    IAuthorizationService authorization, RecordingSecurity security, IPseudoTvLineup lineup)
    : IAsyncActionFilter, IAsyncResultFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var route = context.ActionDescriptor.RouteValues;
        route.TryGetValue("controller", out var controller);
        route.TryGetValue("action", out var action);
        var cancellationToken = context.HttpContext.RequestAborted;

        if (controller == "LiveTv")
        {
            var postedTimer = context.ActionArguments.Values.OfType<BaseTimerInfoDto>().FirstOrDefault();
            var ownsPostedTimer = postedTimer is not null && IsOwnedTimer(postedTimer);
            if (ownsPostedTimer && !(await CanAdminister(context)).Succeeded)
            {
                context.Result = new NotFoundResult();
                return;
            }

            if (ownsPostedTimer && (!security.CanStart(lineup.Options) || postedTimer is SeriesTimerInfoDto))
            {
                context.Result = new ConflictObjectResult("PseudoTV native DVR requires the dedicated recording root and an individual administrator timer.");
                return;
            }

            if (context.ActionArguments.TryGetValue("timerId", out var timerId) && timerId is string timer
                && !(await CanAdminister(context)).Succeeded
                && await liveTv.GetTimer(timer, cancellationToken).ConfigureAwait(false) is { } nativeTimer
                && IsOwnedTimer(nativeTimer))
            {
                context.Result = new NotFoundResult();
                return;
            }

            if (context.ActionArguments.TryGetValue("recordingId", out var recordingId) && recordingId is not null
                && (recordingId is string recording && security.OwnsPath(recordings.GetActiveRecordingPath(recording))
                    || IsProtectedItem(recordingId.ToString()))
                && !(await CanAdminister(context)).Succeeded)
            {
                context.Result = new NotFoundResult();
                return;
            }
        }

        if (security.Exists && context.RouteData.Values.TryGetValue("itemId", out var item) && IsProtectedItem(item?.ToString()))
        {
            var request = context.HttpContext.Request;
            var rawVideo = controller == "Videos" && action is "GetVideoStream" or "GetVideoStreamByContainer";
            if (!(await CanAdminister(context)).Succeeded
                || controller is "DynamicHls" or "HlsSegment" or "UniversalAudio"
                || (rawVideo && !string.Equals(request.Query["static"], "true", StringComparison.OrdinalIgnoreCase)))
            {
                context.Result = new NotFoundResult();
                return;
            }

            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
        }

        await next().ConfigureAwait(false);
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult response &&
            (response.Value is QueryResult<TimerInfoDto> || security.Exists && response.Value is BaseItemDto or QueryResult<BaseItemDto>)
            && !(await CanAdminister(context)).Succeeded)
        {
            switch (response.Value)
            {
                case BaseItemDto item when IsProtectedItem(item.Id):
                    context.Result = new NotFoundResult();
                    break;
                case QueryResult<BaseItemDto> page:
                    var originalCount = page.Items.Count;
                    page.Items = page.Items.Where(item => !IsProtectedItem(item.Id)).ToArray();
                    page.TotalRecordCount = Math.Max(0, page.TotalRecordCount - originalCount + page.Items.Count);
                    break;
                case QueryResult<TimerInfoDto> timers:
                    var timerCount = timers.Items.Count;
                    timers.Items = timers.Items.Where(timer => !IsOwnedTimer(timer)).ToArray();
                    timers.TotalRecordCount = Math.Max(0, timers.TotalRecordCount - timerCount + timers.Items.Count);
                    break;
            }
        }

        await next().ConfigureAwait(false);
    }

    private Task<AuthorizationResult> CanAdminister(FilterContext context)
        => authorization.AuthorizeAsync(context.HttpContext.User, Policies.RequiresElevation);

    private bool IsOwnedTimer(BaseTimerInfoDto timer)
    {
        if (PseudoTvBroadcast.TryParseExternalId(timer.ExternalChannelId, out _)
            || timer.ExternalProgramId?.StartsWith("pseudotv-slot-", StringComparison.Ordinal) == true)
        {
            return true;
        }

        if (Guid.TryParse(timer.ProgramId, out var programmeId)
            && library.GetItemById<LiveTvProgram>(programmeId) is { } programme
            && PseudoTvBroadcast.TryParseExternalId(library.GetItemById<LiveTvChannel>(programme.ChannelId)?.ExternalId, out _))
        {
            return true;
        }

        return timer.ChannelId != Guid.Empty
            && PseudoTvBroadcast.TryParseExternalId(library.GetItemById<LiveTvChannel>(timer.ChannelId)?.ExternalId, out _);
    }

    private bool IsProtectedItem(string? id) => Guid.TryParse(id, out var itemId) && IsProtectedItem(itemId);

    private bool IsProtectedItem(Guid id) => security.OwnsPath(library.GetItemById(id)?.Path);
}

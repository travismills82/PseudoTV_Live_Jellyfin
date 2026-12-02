using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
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
        var viewer = GetViewer(context);

        if (controller == "LiveTv")
        {
            var postedTimer = context.ActionArguments.Values.OfType<BaseTimerInfoDto>().FirstOrDefault();
            var existingId = context.ActionArguments.TryGetValue("timerId", out var timerId) ? timerId as string : null;
            if (postedTimer is not null || existingId is not null)
            {
                var isSeries = action is "GetSeriesTimer" or "UpdateSeriesTimer" or "CancelSeriesTimer" or "CreateSeriesTimer";
                var isProtectedTimer = (postedTimer is not null && IsOwnedTimer(postedTimer))
                    || await IsProtectedTimer(existingId, postedTimer, isSeries, cancellationToken).ConfigureAwait(false);
                if (isProtectedTimer)
                {
                    if (!await CanAccess(context, viewer).ConfigureAwait(false))
                    {
                        context.Result = new NotFoundResult();
                        return;
                    }

                    if (postedTimer is not null && (!security.CanStart(lineup.Options) || postedTimer is SeriesTimerInfoDto))
                    {
                        context.Result = new ConflictObjectResult("PseudoTV native DVR requires the dedicated recording root and an individual administrator timer.");
                        return;
                    }
                }
            }

            if (context.ActionArguments.TryGetValue("recordingId", out var recordingId) && recordingId is not null)
            {
                var active = recordingId is string activeId && security.OwnsPath(recordings.GetActiveRecordingPath(activeId));
                if (active || IsProtectedItem(recordingId.ToString()))
                {
                    if (!await CanAccess(context, viewer).ConfigureAwait(false)
                        || (active && !security.CanStart(lineup.Options)))
                    {
                        context.Result = new NotFoundResult();
                        return;
                    }

                    RegisterResponse(context, viewer, active);
                }
            }
        }

        if (security.Exists && controller == "Library" && action == "DeleteItems"
            && context.ActionArguments.TryGetValue("ids", out var selection) && selection is Guid[] ids
            && ids.Any(IsProtectedItem) && !await CanAccess(context, viewer).ConfigureAwait(false))
        {
            context.Result = new NotFoundResult();
            return;
        }

        if (security.Exists && context.RouteData.Values.TryGetValue("itemId", out var item) && IsProtectedItem(item?.ToString()))
        {
            var request = context.HttpContext.Request;
            var rawVideo = controller == "Videos" && action is "GetVideoStream" or "GetVideoStreamByContainer";
            if (!await CanAccess(context, viewer).ConfigureAwait(false)
                || controller is "DynamicHls" or "HlsSegment" or "UniversalAudio"
                || (rawVideo && !string.Equals(request.Query["static"], "true", StringComparison.OrdinalIgnoreCase)))
            {
                context.Result = new NotFoundResult();
                return;
            }

            RegisterResponse(context, viewer, false);
        }

        await next().ConfigureAwait(false);
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is FileResult
            && context.HttpContext.Items.TryGetValue(typeof(RecordingResponse), out var stored)
            && stored is RecordingResponse response)
        {
            if (!CanContinue(response))
            {
                if (context.Result is FileStreamResult stream)
                {
                    await stream.FileStream.DisposeAsync().ConfigureAwait(false);
                }

                context.Result = new NotFoundResult();
                await next().ConfigureAwait(false);
                return;
            }

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.HttpContext.RequestAborted);
            var guard = WatchResponse(context.HttpContext, response, lifetime.Token);
            try
            {
                await next().ConfigureAwait(false);
            }
            finally
            {
                lifetime.Cancel();
                await guard.ConfigureAwait(false);
            }

            return;
        }

        if (context.Result is ObjectResult result
            && (result.Value is QueryResult<TimerInfoDto> or QueryResult<SeriesTimerInfoDto>
                || security.Exists && result.Value is BaseItemDto or QueryResult<BaseItemDto>)
            && !await CanAccess(context, GetViewer(context)).ConfigureAwait(false))
        {
            switch (result.Value)
            {
                case BaseItemDto item when IsProtectedItem(item.Id):
                    context.Result = new NotFoundResult();
                    break;
                case QueryResult<BaseItemDto> page:
                    RemoveProtected(page, item => IsProtectedItem(item.Id));
                    break;
                case QueryResult<TimerInfoDto> timers:
                    RemoveProtected(timers, IsOwnedTimer);
                    break;
                case QueryResult<SeriesTimerInfoDto> series:
                    RemoveProtected(series, IsOwnedTimer);
                    break;
            }
        }

        await next().ConfigureAwait(false);
    }

    private static void RemoveProtected<T>(QueryResult<T> page, Func<T, bool> isProtected)
    {
        var originalCount = page.Items.Count;
        page.Items = page.Items.Where(item => !isProtected(item)).ToArray();
        page.TotalRecordCount = Math.Max(0, page.TotalRecordCount - originalCount + page.Items.Count);
    }

    private async Task<bool> IsProtectedTimer(string? routeId, BaseTimerInfoDto? posted, bool isSeries, CancellationToken cancellationToken)
    {
        if (routeId is not null)
        {
            if (isSeries ? await liveTv.GetSeriesTimer(routeId, cancellationToken).ConfigureAwait(false) is { } series && IsOwnedTimer(series)
                : await liveTv.GetTimer(routeId, cancellationToken).ConfigureAwait(false) is { } timer && IsOwnedTimer(timer))
            {
                return true;
            }
        }

        // Native updates resolve their record from body identifiers. Check the same stored job
        // as well as the route before applying permissions to an update.
        if (routeId is null || posted is null || (string.IsNullOrWhiteSpace(posted.Id) && string.IsNullOrWhiteSpace(posted.ExternalId)))
        {
            return false;
        }

        IEnumerable<BaseTimerInfoDto> candidates = isSeries
            ? (await liveTv.GetSeriesTimers(new SeriesTimerQuery(), cancellationToken).ConfigureAwait(false)).Items
            : (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items;
        return candidates.Any(candidate =>
            ((!string.IsNullOrWhiteSpace(posted.Id) && string.Equals(candidate.Id, posted.Id, StringComparison.OrdinalIgnoreCase))
             || (!string.IsNullOrWhiteSpace(posted.ExternalId) && string.Equals(candidate.ExternalId, posted.ExternalId, StringComparison.OrdinalIgnoreCase)))
            && IsOwnedTimer(candidate));
    }

    private async Task<bool> CanAccess(FilterContext context, Guid viewer)
        => security.CanRead(viewer)
            && (await authorization.AuthorizeAsync(context.HttpContext.User, Policies.RequiresElevation).ConfigureAwait(false)).Succeeded;

    private static Guid GetViewer(FilterContext context)
        => context.HttpContext.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.HttpContext.User.FindFirst("Jellyfin-UserId")?.Value, out var viewer)
            ? viewer : Guid.Empty;

    private static void RegisterResponse(FilterContext context, Guid viewer, bool active)
    {
        context.HttpContext.Response.Headers.CacheControl = "private, no-store";
        context.HttpContext.Items[typeof(RecordingResponse)] = new RecordingResponse(viewer, active);
    }

    private bool CanContinue(RecordingResponse response)
        => security.CanRead(response.Viewer)
            && (!response.Active || security.CanStart(lineup.Options));

    private async Task WatchResponse(HttpContext context, RecordingResponse response, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!CanContinue(response))
                {
                    context.Abort();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            context.Abort();
            throw;
        }
    }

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

    private sealed record RecordingResponse(Guid Viewer, bool Active);
}

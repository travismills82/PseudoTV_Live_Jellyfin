using System.Diagnostics.CodeAnalysis;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Extensions;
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

        if (security.Exists && context.RouteData.Values.TryGetValue("itemId", out var item)
            && GetProtectedItem(item?.ToString()) is { Path: { } recordingPath } recording)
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
            if (controller == "MediaInfo" && action == "GetPostedPlaybackInfo" && recording is Video video
                && string.Equals(Path.GetExtension(recordingPath), ".ts", StringComparison.OrdinalIgnoreCase)
                && recordings.GetActiveRecordingInfo(recordingPath) is null
                && context.ActionArguments.TryGetValue("playbackInfoDto", out var playbackInfo))
            {
                // Jellyfin.Api does not ship a plugin SDK package. Read the bound public
                // DTO's profile at this route and use the published Jellyfin.Model type.
                if (playbackInfo?.GetType().GetProperty(nameof(DeviceProfile))?.GetValue(playbackInfo) is DeviceProfile profile)
                {
                    NormalizeRecordingContainers(profile, video);
                }
            }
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

    private static void NormalizeRecordingContainers(DeviceProfile profile, Video recording)
    {
        // Jellyfin probes MPEG-TS as "ts". Keep the client's codec and condition
        // checks attached to their equivalent container name before native planning.
        foreach (var entry in profile.CodecProfiles ?? [])
        {
            entry.Container = NormalizeTransportContainer(entry.Container);
        }

        IReadOnlyList<MediaStream>? streams = null;
        foreach (var entry in profile.DirectPlayProfiles ?? [])
        {
            var normalized = NormalizeTransportContainer(entry.Container);
            if (entry.Type != DlnaProfileType.Video || string.Equals(normalized, entry.Container, StringComparison.Ordinal))
            {
                continue;
            }

            if (!entry.SupportsContainer("ts") && ContainerHelper.ContainsContainer(normalized, "ts"))
            {
                // Jellyfin may skip its audio codec check when TS audio tracks have no
                // default flag. Require support for all recorded audio before adding
                // eligibility, since the client can choose its own track on DirectPlay.
                streams ??= recording.GetMediaStreams();
                var primaryAudio = streams.FirstOrDefault(stream => stream.Type == MediaStreamType.Audio && !stream.IsExternal);
                if (!streams.Any(stream => stream.Type == MediaStreamType.Video && !string.IsNullOrEmpty(stream.Codec))
                    || streams.Any(stream => stream.Type == MediaStreamType.Audio
                        && !SupportsRecordingAudio(profile, entry, stream, primaryAudio?.Index)))
                {
                    continue;
                }
            }

            entry.Container = normalized;
        }

        foreach (var entry in profile.ContainerProfiles ?? [])
        {
            entry.Container = NormalizeTransportContainer(entry.Container);
        }

        foreach (var entry in profile.SubtitleProfiles ?? [])
        {
            entry.Container = NormalizeTransportContainer(entry.Container);
        }
    }

    private static bool SupportsRecordingAudio(DeviceProfile profile, DirectPlayProfile directPlay, MediaStream stream, int? primaryAudioIndex)
    {
        if (stream.IsExternal || string.IsNullOrEmpty(stream.Codec) || !directPlay.SupportsAudioCodec(stream.Codec))
        {
            return false;
        }

        bool Satisfies(ProfileCondition condition) => ConditionProcessor.IsVideoAudioConditionSatisfied(
            condition, stream.Channels, stream.BitRate, stream.SampleRate, stream.BitDepth, stream.Profile,
            primaryAudioIndex.HasValue ? stream.Index != primaryAudioIndex : null);

        try
        {
            return !(profile.CodecProfiles ?? []).Any(entry => entry.Type == CodecType.VideoAudio
                && entry.ContainsAnyCodec(stream.Codec, "ts")
                && entry.ApplyConditions.All(Satisfies)
                && !entry.Conditions.All(Satisfies));
        }
        catch (ArgumentException)
        {
            // Leave the client profile unexpanded when Jellyfin cannot evaluate its audio constraints.
            return false;
        }
    }

    [return: NotNullIfNotNull(nameof(containers))]
    private static string? NormalizeTransportContainer(string? containers)
    {
        if (containers?.Contains("mpegts", StringComparison.OrdinalIgnoreCase) != true)
        {
            return containers;
        }

        var exclude = containers.StartsWith('-');
        var entries = (exclude ? containers[1..] : containers).Split(',');
        for (var index = 0; index < entries.Length; index++)
        {
            if (string.Equals(entries[index], "mpegts", StringComparison.OrdinalIgnoreCase))
            {
                entries[index] = "ts";
            }
        }

        return (exclude ? "-" : string.Empty) + string.Join(',', entries);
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

    private bool IsProtectedItem(string? id) => GetProtectedItem(id) is not null;

    private bool IsProtectedItem(Guid id) => GetProtectedItem(id) is not null;

    private BaseItem? GetProtectedItem(string? id)
        => Guid.TryParse(id, out var itemId) ? GetProtectedItem(itemId) : null;

    private BaseItem? GetProtectedItem(Guid id)
    {
        var item = library.GetItemById(id);
        return security.OwnsPath(item?.Path) ? item : null;
    }

    private sealed record RecordingResponse(Guid Viewer, bool Active);
}

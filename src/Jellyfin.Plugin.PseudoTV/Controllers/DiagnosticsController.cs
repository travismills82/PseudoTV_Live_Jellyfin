using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.Services;
using Jellyfin.Plugin.PseudoTV.Storage;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PseudoTV.Controllers;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("PseudoTV/Diagnostics")]
public sealed class DiagnosticsController(
    IServerApplicationHost host,
    LineupCoordinator lineup,
    LibraryIndex library,
    LineupStore store,
    ITaskManager tasks,
    FfmpegChannelStreamFactory streams,
    PseudoTvHlsManager hls) : ControllerBase
{
    [HttpGet]
    public ActionResult Get()
    {
        var state = lineup.State;
        var channels = state.Configuration.Channels;
        var activeChannels = state.Configuration.ActiveChannels();
        var snapshot = library.Snapshot;
        return Ok(new
        {
            PluginVersion = typeof(Plugin).Assembly.GetName().Version?.ToString(),
            JellyfinVersion = host.ApplicationVersion.ToString(),
            ChannelCount = channels.Length,
            EnabledChannels = activeChannels.Count,
            AutomaticChannelsPausedByLimit = channels.Count(channel => channel.Enabled) - activeChannels.Count,
            ScheduledChannels = state.Schedules.Count,
            BroadcastEnabled = state.Configuration.Broadcast.Enabled,
            LibraryItemCount = snapshot.Items.Length,
            LibraryIndexRevision = snapshot.Revision,
            LibraryFullScan = snapshot.FullScan,
            LibraryItemsInspected = snapshot.ItemsInspected,
            LibraryGroupsInspected = snapshot.GroupsInspected,
            LibraryChangesPending = library.HasPendingChanges,
            LastLibraryRefresh = snapshot.RefreshedAt == DateTimeOffset.MinValue
                ? (DateTimeOffset?)null
                : snapshot.RefreshedAt,
            state.LastScheduleRefresh,
            StorageBytes = store.StorageBytes,
            Streaming = streams.GetDiagnostics(),
            Hls = hls.GetDiagnostics(),
            Tasks = tasks.ScheduledTasks.Where(worker => worker.ScheduledTask.Key is "RefreshGuide" or "PseudoTV.RefreshLineup")
                .Select(worker => new { worker.Name, worker.State, LastStatus = worker.LastExecutionResult?.Status })
        });
    }
}

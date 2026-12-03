using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.PseudoTV.Tasks;

public sealed class RefreshLineupTask(LineupCoordinator lineup, PseudoTvNativeRegistration registration, ITaskManager tasks,
    AffiliationStore affiliations) : IScheduledTask
{
    public string Name => "Update PseudoTV lineup";
    public string Key => "PseudoTV.RefreshLineup";
    public string Description => "Extend the rolling PseudoTV schedule and apply library changes.";
    public string Category => "Live TV";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(2).Ticks };
    }

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var before = lineup.State;
        var after = await lineup.Refresh(null, null, false, false, cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(before, after) && after.Configuration is { Broadcast.Enabled: true, PublishGuideOnLineupRefresh: true })
        {
            await registration.EnsureRegisteredAsync(cancellationToken).ConfigureAwait(false);
            NativeGuideRefresh.Queue(tasks);
        }

        await affiliations.FlushAuditAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }
}

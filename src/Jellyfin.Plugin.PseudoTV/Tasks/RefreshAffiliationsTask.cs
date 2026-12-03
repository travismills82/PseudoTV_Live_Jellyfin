using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.PseudoTV.Tasks;

public sealed class RefreshAffiliationsTask(LineupCoordinator lineup, LibraryIndex index, AffiliationStore affiliations,
    SharedTvAccess access, PseudoTvNativeRegistration registration, ITaskManager tasks) : IScheduledTask
{
    public string Name => "Enrich PseudoTV network and streaming metadata";
    public string Key => "PseudoTV.RefreshAffiliations";
    public string Description => "Refresh affiliations for shared media using the metadata providers enabled by an administrator.";
    public string Category => "Live TV";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(2).Ticks };
    }

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var settings = affiliations.State;
        if (settings.EnableTvMaze || settings.EnableWikidata)
        {
            var library = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
            var sharedLibraries = lineup.Options.SharedLibraryIds.ToHashSet();
            if (Authorized()
                && await index.RefreshExternalAffiliationsAsync(library, sharedLibraries, Authorized, cancellationToken)
                    .ConfigureAwait(false))
            {
                var before = lineup.State;
                var after = await lineup.Refresh(null, null, false, false, cancellationToken).ConfigureAwait(false);
                if (!ReferenceEquals(before, after) && after.Configuration is { Broadcast.Enabled: true, PublishGuideOnLineupRefresh: true })
                {
                    await registration.EnsureRegisteredAsync(cancellationToken).ConfigureAwait(false);
                    NativeGuideRefresh.Queue(tasks);
                }
            }

            await affiliations.FlushAuditAsync(cancellationToken).ConfigureAwait(false);

            bool Authorized()
            {
                var options = lineup.Options;
                return options.Enabled && sharedLibraries.SetEquals(options.SharedLibraryIds)
                    && SharedTvAccess.AudienceCoversLibraries(options, access.GetAudience());
            }
        }

        progress.Report(100);
    }
}

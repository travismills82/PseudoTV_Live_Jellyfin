using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

internal static class NativeGuideRefresh
{
    internal static bool Queue(ITaskManager tasks)
    {
        var task = tasks.ScheduledTasks.FirstOrDefault(worker => worker.ScheduledTask.Key == "RefreshGuide");
        if (task is null)
        {
            return false;
        }

        tasks.QueueScheduledTask(task.ScheduledTask, new TaskOptions());
        return true;
    }
}

using Jellyfin.Plugin.PseudoTV.Configuration;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.Migration;
using Jellyfin.Plugin.PseudoTV.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Controllers;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("PseudoTV")]
public sealed class LineupController(
    LineupCoordinator lineup,
    LibraryIndex library,
    PseudoTvNativeRegistration registration,
    ITaskManager tasks,
    TimeProvider clock) : ControllerBase
{
    [HttpGet("Configuration")]
    public ActionResult<LineupConfiguration> GetConfiguration() => lineup.State.Configuration;

    [HttpPut("Configuration")]
    [RequestSizeLimit(4 * 1024 * 1024)]
    public Task<ActionResult<LineupConfiguration>> SaveConfiguration(LineupConfiguration configuration, CancellationToken cancellationToken) =>
        Apply(configuration.Revision, (previous, snapshot) =>
        {
            configuration.Validate();
            if (configuration.Broadcast.SharedLibraryIds.Any(id =>
                    !snapshot.Sources.Any(source => source.Kind == "Library" && source.Id == id)))
            {
                throw new ArgumentException("Every shared source must identify a Jellyfin library.");
            }

            return configuration;
        }, false, true, cancellationToken);

    [HttpGet("Sources")]
    public async Task<ActionResult> GetSources(CancellationToken cancellationToken)
    {
        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        return Ok(new { snapshot.Sources, ItemCount = snapshot.Items.Length, snapshot.Truncated });
    }

    [HttpGet("Items")]
    public async Task<ActionResult> GetItems(string? search, Guid? libraryId, int offset, CancellationToken cancellationToken)
    {
        if (search?.Length > 128 || offset is < 0 or > 150_000)
        {
            return BadRequest("Invalid media search.");
        }

        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        var choices = snapshot.Items.Where(item =>
                (!libraryId.HasValue || libraryId.Value == item.LibraryId)
                && (string.IsNullOrWhiteSpace(search)
                    || item.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || item.SeriesTitle?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .Skip(offset)
            .Take(101)
            .Select(item => new { item.Id, item.Title, item.Kind, item.SeriesTitle, item.Year })
            .ToArray();
        return Ok(new { Items = choices.Take(100), HasMore = choices.Length > 100 });
    }

    [HttpPost("Autotune")]
    public Task<ActionResult<LineupConfiguration>> Autotune(long revision, CancellationToken cancellationToken) =>
        Apply(revision, (configuration, snapshot) =>
            LineupCoordinator.GenerateAutomatic(configuration, snapshot, clock.GetUtcNow()),
            false, false, cancellationToken);

    [HttpGet("Autotune/Preview")]
    public async Task<ActionResult> PreviewAutotune(long revision, CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
            var configuration = lineup.State.Configuration;
            if (configuration.Revision != revision)
            {
                return Conflict("The lineup changed. Reload it before previewing.");
            }

            var proposal = LineupCoordinator.PreviewAutomatic(configuration, snapshot, clock.GetUtcNow());
            return Ok(new { Revision = revision, proposal.Decisions, proposal.HasMoreDecisions });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    [HttpPost("Preview")]
    [RequestSizeLimit(256 * 1024)]
    public async Task<ActionResult> PreviewChanges(PreviewChannelRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
            var state = lineup.State;
            if (state.Configuration.Revision != request.Revision)
            {
                return Conflict("The lineup changed. Reload it before previewing.");
            }

            var channel = request.Channel;
            var configuration = state.Configuration with
            {
                Channels = [.. state.Configuration.Channels.Where(candidate => candidate.Id != channel.Id), channel]
            };
            configuration.Validate();
            var now = clock.GetUtcNow();
            var schedule = Scheduler.Extend(channel, configuration.Defaults, snapshot.Items,
                state.Schedules.GetValueOrDefault(channel.Id), configuration.Schedule with
                {
                    GuideDays = 1,
                    MaximumEntriesPerChannel = Math.Min(8192, configuration.Schedule.MaximumEntriesPerChannel)
                }, now, true, cancellationToken);
            return Ok(schedule.Between(now, now.AddHours(6)).Take(500).ToArray());
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    [HttpPost("Refresh")]
    public Task<ActionResult<LineupConfiguration>> Refresh(bool scanLibrary, bool regenerate, CancellationToken cancellationToken) =>
        Apply(null, null, scanLibrary, regenerate, cancellationToken);

    [HttpPost("Migration/Preview")]
    [RequestSizeLimit(2 * KodiMigration.MaximumInputBytes)]
    public async Task<ActionResult<KodiMigrationPreview>> PreviewMigration(
        KodiMigrationRequest input, CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
            if (snapshot.Truncated)
            {
                return Conflict("The media index is truncated. Migration requires an unambiguous source index.");
            }

            return KodiMigration.Preview(input.ChannelsJson, input.SettingsXml, input.Dialect,
                paths => library.ResolveKnownPaths(snapshot, paths, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    [HttpPost("RefreshGuide")]
    public ActionResult RefreshGuide()
    {
        var task = tasks.ScheduledTasks.FirstOrDefault(worker => worker.ScheduledTask.Key == "RefreshGuide");
        if (task is null)
        {
            return Problem("Jellyfin's guide refresh task is unavailable.", statusCode: 503);
        }

        tasks.QueueScheduledTask(task.ScheduledTask, new TaskOptions());
        return Accepted();
    }

    [HttpGet("Preview/{channelId:guid}")]
    public ActionResult Preview(Guid channelId, DateTimeOffset? start, int hours = 24)
    {
        if (hours is < 1 or > 168)
        {
            return BadRequest("Preview must cover between one and 168 hours.");
        }

        var now = clock.GetUtcNow();
        var from = (start ?? now).ToUniversalTime();
        if (from < now.AddDays(-3) || from > now.AddDays(31))
        {
            return BadRequest("Invalid guide preview start.");
        }

        var schedule = lineup.GetSchedule(channelId);
        return schedule is null ? NotFound() : Ok(schedule.Between(from, from.AddHours(hours)).Take(4096).ToArray());
    }

    private async Task<ActionResult<LineupConfiguration>> Apply(
        long? revision,
        Func<LineupConfiguration, Library.LibrarySnapshot, LineupConfiguration>? update,
        bool forceLibrary,
        bool regenerate,
        CancellationToken cancellationToken)
    {
        try
        {
            var state = await lineup.Refresh(revision, update, forceLibrary, regenerate, cancellationToken).ConfigureAwait(false);
            if (state.Configuration.Broadcast.Enabled)
            {
                await registration.EnsureRegisteredAsync(cancellationToken).ConfigureAwait(false);
            }

            return state.Configuration;
        }
        catch (LineupConflictException exception)
        {
            return Conflict(exception.Message);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }
}

public sealed record PreviewChannelRequest(long Revision, ChannelDefinition Channel);

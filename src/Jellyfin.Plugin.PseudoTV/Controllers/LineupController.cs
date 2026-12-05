using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.PseudoTV.Configuration;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.Migration;
using Jellyfin.Plugin.PseudoTV.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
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
    TimeProvider clock,
    IUserManager users) : ControllerBase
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
            lineup.GenerateAutomatic(configuration, snapshot, clock.GetUtcNow(), cancellationToken),
            false, false, cancellationToken, publishGuide: true);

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

            var proposal = lineup.PreviewAutomatic(configuration, snapshot, clock.GetUtcNow(), cancellationToken);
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
        Apply(null, null, scanLibrary, regenerate, cancellationToken, publishGuide: true);

    [HttpPost("Migration/Preview")]
    [RequestSizeLimit(2 * KodiMigration.MaximumInputBytes)]
    public async Task<ActionResult<KodiMigrationPreview>> PreviewMigration(
        KodiMigrationRequest input, CancellationToken cancellationToken)
    {
        if (MigrationUser() is not { } viewer)
        {
            return Forbid();
        }

        try
        {
            var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
            var state = lineup.State;
            return PrepareMigration(input, state.Configuration, snapshot, viewer, cancellationToken) with
            {
                CanRollback = state.KodiRollback?.AppliedBy == viewer.Id
            };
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

    [HttpPost("Migration/Apply")]
    [RequestSizeLimit(2 * KodiMigration.MaximumInputBytes)]
    public Task<ActionResult<LineupConfiguration>> ApplyMigration(KodiMigrationApplyRequest request, CancellationToken cancellationToken)
    {
        if (MigrationUser() is not { } viewer)
        {
            return Task.FromResult<ActionResult<LineupConfiguration>>(Forbid());
        }

        return Apply(request.Revision, (previous, snapshot) =>
        {
            var proposal = PrepareMigration(request.Input, previous, snapshot, viewer, cancellationToken);
            if (!string.Equals(request.PlanId, proposal.PlanId, StringComparison.Ordinal))
            {
                throw new LineupConflictException("The Kodi migration preview is stale. Preview the current sources before applying.");
            }

            var included = proposal.Decisions.Where(choice => choice.Action == KodiChannelAction.Add ||
                choice.Action == KodiChannelAction.Update && request.AllowUpdates).Select(choice => choice.Id!.Value).ToHashSet();
            if (included.Count == 0 && (!request.ApplySettings || !proposal.Settings.HasChanges))
            {
                throw new ArgumentException("The Kodi preview has no selected changes to apply.");
            }

            return previous with
            {
                Channels = [.. previous.Channels.Where(channel => !included.Contains(channel.Id)),
                    .. proposal.Channels.Where(channel => included.Contains(channel.Id))],
                Schedule = request.ApplySettings && proposal.Settings.GuideDays is int days
                    ? previous.Schedule with { GuideDays = days } : previous.Schedule,
                RefreshAutomaticChannels = request.ApplySettings && proposal.Settings.AutoTune is bool autoTune
                    ? autoTune : previous.RefreshAutomaticChannels,
                Defaults = request.ApplySettings ? previous.Defaults with
                {
                    Order = proposal.Settings.Defaults.Order ?? previous.Defaults.Order,
                    Fillers = proposal.Settings.Defaults.Fillers ?? previous.Defaults.Fillers
                } : previous.Defaults
            };
        }, false, true, cancellationToken, viewer.Id);
    }

    [HttpGet("Migration/Rollback")]
    public ActionResult GetMigrationRollback()
    {
        if (MigrationUser() is not { } viewer)
        {
            return Forbid();
        }

        var state = lineup.State;
        return Ok(new { state.Configuration.Revision, Available = state.KodiRollback?.AppliedBy == viewer.Id });
    }

    [HttpPost("Migration/Rollback")]
    public Task<ActionResult<LineupConfiguration>> RollbackMigration(KodiMigrationRollbackRequest request, CancellationToken cancellationToken) =>
        MigrationUser() is { } viewer
            ? Apply(request.Revision, null, false, true, cancellationToken, viewer.Id, rollbackKodiMigration: true)
            : Task.FromResult<ActionResult<LineupConfiguration>>(Forbid());

    private User? MigrationUser() => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) &&
        users.GetUserById(id) is { } user && !user.HasPermission(PermissionKind.IsDisabled) &&
        user.HasPermission(PermissionKind.IsAdministrator) ? user : null;

    private KodiMigrationPreview PrepareMigration(KodiMigrationRequest input, LineupConfiguration current, LibrarySnapshot snapshot,
        User viewer, CancellationToken cancellationToken)
    {
        if (snapshot.Truncated)
        {
            throw new LineupConflictException("The media index is truncated. Migration requires an unambiguous source index.");
        }

        var mapper = new KodiPathMapper(input.PathMappings, OperatingSystem.IsWindows());
        var preview = KodiMigration.Preview(input.ChannelsJson, input.SettingsXml, input.Dialect,
            paths => library.ResolveKnownPaths(snapshot, paths, viewer, mapper, cancellationToken), current.Channels) with
        {
            Revision = current.Revision
        };
        return preview with { PlanId = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(preview))) };
    }

    [HttpPost("RefreshGuide")]
    public ActionResult RefreshGuide()
    {
        if (!NativeGuideRefresh.Queue(tasks))
        {
            return Problem("Jellyfin's guide refresh task is unavailable.", statusCode: 503);
        }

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
        CancellationToken cancellationToken,
        Guid? kodiMigrationOwner = null,
        bool rollbackKodiMigration = false,
        bool publishGuide = false)
    {
        try
        {
            var before = lineup.State;
            var state = await lineup.Refresh(revision, update, forceLibrary, regenerate, cancellationToken,
                kodiMigrationOwner, rollbackKodiMigration).ConfigureAwait(false);
            if (state.Configuration.Broadcast.Enabled)
            {
                await registration.EnsureRegisteredAsync(cancellationToken).ConfigureAwait(false);
                var guideSettingsChanged = before.Configuration.Broadcast.PublishedGuideDays != state.Configuration.Broadcast.PublishedGuideDays
                    || before.Configuration.AutoTune.MaximumChannels != state.Configuration.AutoTune.MaximumChannels;
                if (guideSettingsChanged ||
                    (publishGuide && state.Configuration.PublishGuideOnLineupRefresh && !ReferenceEquals(before, state)))
                {
                    NativeGuideRefresh.Queue(tasks);
                }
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

public sealed record KodiMigrationApplyRequest(long Revision, string PlanId, KodiMigrationRequest Input,
    bool AllowUpdates, bool ApplySettings);

public sealed record KodiMigrationRollbackRequest(long Revision);

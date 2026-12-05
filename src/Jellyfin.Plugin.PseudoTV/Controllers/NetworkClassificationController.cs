using Jellyfin.Plugin.PseudoTV.Library;
using Jellyfin.Plugin.PseudoTV.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Controllers;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("PseudoTV/Networks")]
public sealed class NetworkClassificationController(LineupCoordinator lineup, AffiliationStore store, LibraryIndex index, TimeProvider clock)
    : ControllerBase
{
    [HttpGet("Settings")]
    public ActionResult GetSettings() => Ok(SettingsView(store.State));

    [HttpPut("Settings")]
    [RequestSizeLimit(256 * 1024)]
    public Task<ActionResult> SaveSettings(NetworkProviderRequest request, CancellationToken cancellationToken)
    {
        var previous = store.State;
        return Save(previous with
        {
            Revision = request.Revision,
            EnableTvMaze = request.EnableTvMaze,
            EnableWikidata = request.EnableWikidata,
            EnableTheTvdb = request.EnableTheTvdb ?? previous.EnableTheTvdb,
            EnableImdb = request.EnableImdb ?? previous.EnableImdb,
            Aliases = request.Aliases
        }, cancellationToken);
    }

    [HttpGet("Items/{id:guid}")]
    public async Task<ActionResult> GetItem(Guid id, CancellationToken cancellationToken)
    {
        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        if (snapshot.Items.FirstOrDefault(item => item.Id == id) is not { } item)
        {
            return NotFound();
        }

        var state = lineup.State;
        var now = clock.GetUtcNow();
        var assigned = state.Configuration.Channels.Where(channel =>
        {
            var rules = channel.Rules.Inherit(state.Configuration.Defaults);
            return Select(channel.Sources, rules, [item], now).Any() ||
                channel.Blocks.Any(block => Select(block.Sources ?? channel.Sources, block.Rules.Inherit(rules), [item], now).Any());
        }).OrderBy(channel => channel.Number).Select(channel => new { channel.Id, channel.Name, channel.Number, channel.Enabled });
        var audited = store.Audit.Items.GetValueOrDefault(id);
        var scopeIds = new[] { (Guid?)id, item.SeasonId, item.SeriesId }.OfType<Guid>().ToHashSet();
        var overrides = store.State.Overrides.Where(entry => scopeIds.Contains(entry.ItemId));
        return Ok(new { item.Id, item.Title, item.Kind, item.SeriesTitle, item.SeasonId, item.SeriesId, item.Year, item.ProviderIds,
            item.SeriesProviderIds, Affiliations = item.Affiliations.Select(evidence => new { Evidence = evidence, Identity = MediaAffiliations.Identity(evidence) }), Conflicts = audited?.Conflicts ?? [], Overrides = overrides, AssignedChannels = assigned,
            store.Audit.LastRefresh });
    }

    [HttpGet("Review")]
    public async Task<ActionResult> Review(int offset, CancellationToken cancellationToken)
    {
        if (offset is < 0 or > 150_000)
        {
            return BadRequest("Invalid review offset.");
        }

        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        var audit = store.Audit;
        var results = snapshot.Items.Where(item => item.Kind is MediaKind.Movie or MediaKind.Episode)
            .Select(item => (Item: item, Conflicts: audit.Items.GetValueOrDefault(item.Id)?.Conflicts ?? []))
            .Where(row => row.Conflicts.Length > 0 || !HasReleaseEvidence(row.Item))
            .Skip(offset).Take(51)
            .Select(row => new { row.Item.Id, row.Item.Title, row.Item.SeriesTitle, row.Item.Kind, row.Item.Year,
                Unresolved = !HasReleaseEvidence(row.Item), ConflictRoles = row.Conflicts.Select(conflict => conflict.Kind) })
            .ToArray();
        return Ok(new { Items = results.Take(50), HasMore = results.Length > 50, audit.LastRefresh, audit.Truncated });
    }

    [HttpPut("Override")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult> UpdateOverride(NetworkOverrideRequest request, CancellationToken cancellationToken)
    {
        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        if (snapshot.Items.FirstOrDefault(item => item.Id == request.ItemId) is not { } item)
        {
            return NotFound();
        }

        if (!Enum.IsDefined(request.Kind) || !Enum.IsDefined(request.Scope) || !Enum.IsDefined(request.Mode))
        {
            return BadRequest("Invalid override role, scope or action.");
        }

        var target = request.Scope switch
        {
            NetworkOverrideScope.Series => item.SeriesId,
            NetworkOverrideScope.Season => item.SeasonId,
            _ => item.Id
        };
        if (target is not Guid targetId)
        {
            return BadRequest("This item has no indexed record for the selected scope.");
        }

        var name = request.Name?.Trim();
        var country = string.IsNullOrWhiteSpace(request.CountryCode) ? null : request.CountryCode.Trim().ToUpperInvariant();
        if (request.Mode == NetworkOverrideMode.Assign && (string.IsNullOrWhiteSpace(name)
            || (country is not null && !MediaAffiliations.IsCountryCode(country))
            || (request.Kind == MediaAffiliationKind.CurrentAvailability && country is null)))
        {
            return BadRequest("Enter a name and a valid two-letter country when this relationship requires one.");
        }

        var settings = store.State;
        var old = settings.Overrides.FirstOrDefault(entry => entry.ItemId == targetId);
        var roles = (old?.Roles ?? []).Where(role => role != request.Kind).ToList();
        var values = (old?.Values ?? []).Where(value => value.Kind != request.Kind).ToList();
        if (request.Mode != NetworkOverrideMode.RemoveOverride)
        {
            roles.Add(request.Kind);
        }

        if (request.Mode == NetworkOverrideMode.Assign)
        {
            values.Add(new MediaAffiliation
            {
                Kind = request.Kind, Name = name!, CountryCode = country, Service = "Administrator",
                Confidence = MediaAffiliationConfidence.Verified,
                Scope = country is null ? MediaAffiliationScope.Unknown : MediaAffiliationScope.Country,
                Granularity = request.Scope switch
                {
                    NetworkOverrideScope.Series => MediaAffiliationGranularity.Series,
                    NetworkOverrideScope.Season => MediaAffiliationGranularity.Season,
                    _ => item.Kind == MediaKind.Movie ? MediaAffiliationGranularity.Movie : MediaAffiliationGranularity.Episode
                }
            });
        }

        var changes = settings.Overrides.Where(entry => entry.ItemId != targetId).ToList();
        if (roles.Count > 0)
        {
            changes.Add(new AffiliationOverride(targetId, roles.ToArray(), values.ToArray()));
        }

        return await Save(settings with { Revision = request.Revision, Overrides = changes.ToArray() }, cancellationToken)
            .ConfigureAwait(false);
    }

    [HttpGet("Preview")]
    public async Task<ActionResult> Preview(long revision, CancellationToken cancellationToken)
    {
        var snapshot = await lineup.GetLibrary(cancellationToken).ConfigureAwait(false);
        var configuration = lineup.State.Configuration;
        if (revision != configuration.Revision)
        {
            return Conflict("The lineup changed. Reload it before previewing.");
        }

        try
        {
            var now = clock.GetUtcNow();
            var eligible = lineup.EligibleAffiliations(configuration, snapshot, cancellationToken);
            var proposal = lineup.PreviewAutomatic(configuration, snapshot, now, cancellationToken, eligible);
            var existing = configuration.Channels.Select(channel => channel.Id).ToHashSet();
            var decisions = proposal.Decisions.Where(decision => decision.Disposition == "Create" && decision.Number.HasValue)
                .ToDictionary(decision => decision.Number!.Value);
            var channels = new List<object>();
            foreach (var channel in proposal.Channels.Where(channel => !existing.Contains(channel.Id) && channel.Sources.Affiliations.Length > 0))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var matches = Select(channel.Sources, channel.Rules.Inherit(configuration.Defaults), eligible, now).ToArray();
                var representative = matches.Select(item => item.SeriesTitle ?? item.Title)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Take(5);
                channels.Add(new { channel.Number, channel.Name, channel.Group, Category = decisions.GetValueOrDefault(channel.Number)?.Category,
                    UniqueMovies = matches.Count(item => item.Kind == MediaKind.Movie),
                    UniqueSeries = matches.Select(item => item.SeriesId).OfType<Guid>().Distinct().Count(),
                    Episodes = matches.Count(item => item.Kind == MediaKind.Episode),
                    ProgrammingHours = Math.Round(matches.Sum(item => item.Duration.TotalHours), 1),
                    Confidence = MediaAffiliationConfidence.Verified, RepresentativeTitles = representative });
            }

            return Ok(new { Revision = revision, Channels = channels, ExistingChannels = existing.Count, proposal.HasMoreDecisions });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    private async Task<ActionResult> Save(AffiliationSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            var saved = await store.UpdateAsync(settings, cancellationToken).ConfigureAwait(false);
            return Ok(SettingsView(saved));
        }
        catch (AffiliationConflictException exception)
        {
            return Conflict(exception.Message);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    private object SettingsView(AffiliationSettings settings) => new
    {
        settings.Revision, settings.EnableTvMaze, settings.EnableWikidata, settings.EnableTheTvdb, settings.EnableImdb,
        TheTvdbConfigured = index.TheTvdbConfigured, ImdbConfigured = index.ImdbConfigured,
        settings.Aliases, OverrideCount = settings.Overrides.Length
    };

    private static bool HasReleaseEvidence(MediaItem item) => item.Affiliations.Any(evidence => MediaAffiliations.IsVerified(evidence)
        && evidence.Kind is MediaAffiliationKind.OriginalNetwork or MediaAffiliationKind.OriginalStreamingService
            or MediaAffiliationKind.OriginalMovieNetwork or MediaAffiliationKind.Distributor);

    private static IEnumerable<MediaItem> Select(MediaFilter sources, ChannelRules rules, IReadOnlyList<MediaItem> items, DateTimeOffset now)
    {
        var eligible = sources.Select(items, now);
        return rules.Filter?.Select(eligible, now) ?? eligible;
    }
}

public enum NetworkOverrideScope { Item, Season, Series }

public enum NetworkOverrideMode { Assign, Suppress, RemoveOverride }

public sealed record NetworkProviderRequest(long Revision, bool EnableTvMaze, bool EnableWikidata, MediaAffiliationAlias[] Aliases,
    bool? EnableTheTvdb = null, bool? EnableImdb = null);

public sealed record NetworkOverrideRequest(long Revision, Guid ItemId, NetworkOverrideScope Scope, MediaAffiliationKind Kind,
    NetworkOverrideMode Mode, string? Name, string? CountryCode);

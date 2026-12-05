using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Projects schedule snapshots into Jellyfin guide objects.</summary>
public sealed class PseudoTvBroadcast(
    IPseudoTvLineup lineup, SharedTvAccess access, IConfigurationManager configuration)
{
    internal const string ChannelPrefix = "pseudotv-";
    internal const string NeutralProgrammeTitle = "Scheduled programming";

    internal static string NeutralChannelName(int number) => FormattableString.Invariant($"PseudoTV {number}");

    internal static string ExternalId(Guid id) => ChannelPrefix + id.ToString("N");

    internal static bool TryParseExternalId(string? id, out Guid channelId)
    {
        channelId = default;
        return id?.StartsWith(ChannelPrefix, StringComparison.Ordinal) == true
            && Guid.TryParseExact(id.AsSpan(ChannelPrefix.Length), "N", out channelId);
    }

    internal TunerHostInfo? GetTuner()
        => PseudoTvNativeRegistration.FindTuner((LiveTvOptions)configuration.GetConfiguration(PseudoTvNativeRegistration.ConfigurationKey));

    internal List<ChannelInfo> GetChannels(CancellationToken cancellationToken)
    {
        var options = lineup.Options;
        var response = new List<ChannelInfo>();
        if (!options.Enabled || GetTuner() is not { } tuner)
        {
            return response;
        }

        var audience = access.GetAudience();
        var accessCache = new Dictionary<Guid, BaseItem?>();
        foreach (var channel in lineup.GetChannels().Values.Where(candidate => candidate.ShowInGuide))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var schedule = lineup.GetSchedule(channel.Id);
            if (schedule is null || !schedule.Programmes.Any(programme => programme.MediaId is { } itemId && FindShared(itemId) is not null))
            {
                continue;
            }

            var externalId = ExternalId(channel.Id);
            response.Add(new ChannelInfo
            {
                Id = externalId,
                TunerChannelId = externalId,
                TunerHostId = tuner.Id,
                ChannelType = ChannelType.TV,
                Number = channel.Number.ToString(CultureInfo.InvariantCulture),
                Name = NeutralChannelName(channel.Number)
            });
        }

        return response;

        BaseItem? FindShared(Guid id)
        {
            if (!accessCache.TryGetValue(id, out var item))
            {
                item = access.FindShared(id, options.SharedLibraryIds, audience);
                accessCache.Add(id, item);
            }

            return item;
        }
    }

    internal ChannelDefinition? GetChannel(Guid id)
        => lineup.Options.Enabled && GetTuner() is not null &&
           lineup.GetChannels().TryGetValue(id, out var channel) && channel.ShowInGuide ? channel : null;

    internal Programme? GetCurrent(Guid channelId, DateTimeOffset time)
        => GetChannel(channelId) is null ? null : lineup.GetSchedule(channelId)?.At(time);

    internal IEnumerable<ProgramInfo> GetProgrammes(Guid channelId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        if (GetChannel(channelId) is null || lineup.GetSchedule(channelId) is not { } schedule)
        {
            yield break;
        }

        var nativeWindowEnd = start.AddDays(lineup.Options.PublishedGuideDays);
        foreach (var programme in schedule.Between(start, end < nativeWindowEnd ? end : nativeWindowEnd))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ProgramInfo
            {
                Id = "pseudotv-slot-" + programme.Id.ToString("N"),
                ChannelId = ExternalId(channelId),
                Name = NeutralProgrammeTitle,
                StartDate = programme.Start.UtcDateTime,
                EndDate = programme.End.UtcDateTime
            };
        }
    }
}

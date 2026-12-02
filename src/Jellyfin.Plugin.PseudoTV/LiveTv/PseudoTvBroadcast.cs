using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.LiveTv;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Projects schedule snapshots into Jellyfin guide objects.</summary>
public sealed class PseudoTvBroadcast(
    IPseudoTvLineup lineup, SharedTvAccess access, IConfigurationManager configuration)
{
    internal const string ChannelPrefix = "pseudotv-";

    internal static string ExternalId(Guid id) => ChannelPrefix + id.ToString("N");

    internal static bool TryParseExternalId(string id, out Guid channelId)
    {
        channelId = default;
        return id.StartsWith(ChannelPrefix, StringComparison.Ordinal)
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
        var displayDetails = access.MayPublishMetadata(options, audience);
        var accessCache = new Dictionary<Guid, BaseItem?>();
        foreach (var channel in lineup.GetChannels().Where(candidate => candidate.Enabled && candidate.ShowInGuide))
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
                Name = displayDetails ? channel.Name : $"PseudoTV {channel.Number}",
                ChannelGroup = displayDetails ? channel.Group : null,
                Tags = displayDetails && !string.IsNullOrWhiteSpace(channel.Group) ? [channel.Group] : [],
                ImagePath = displayDetails && channel.LogoItemId is { } logoId ? LocalArtwork(FindShared(logoId)) : null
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
        => lineup.Options.Enabled && GetTuner() is not null
            ? lineup.GetChannels().FirstOrDefault(channel => channel.Id == id && channel.Enabled && channel.ShowInGuide)
            : null;

    internal Programme? GetCurrent(Guid channelId, DateTimeOffset time)
        => GetChannel(channelId) is null ? null : lineup.GetSchedule(channelId)?.At(time);

    internal IEnumerable<ProgramInfo> GetProgrammes(Guid channelId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var options = lineup.Options;
        if (GetChannel(channelId) is null || lineup.GetSchedule(channelId) is not { } schedule)
        {
            yield break;
        }

        var audience = access.GetAudience();
        var displayDetails = access.MayPublishMetadata(options, audience);
        var accessCache = new Dictionary<Guid, BaseItem?>();
        foreach (var programme in schedule.Between(start, end))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = programme.MediaId is { } id && displayDetails ? FindShared(id) : null;
            var visible = item is not null;
            var series = visible && item is MediaBrowser.Controller.Entities.TV.Episode;
            var image = visible && programme.ArtworkItemId is { } artworkId ? FindShared(artworkId) ?? item : item;
            yield return new ProgramInfo
            {
                Id = (visible ? "pseudotv-details-" : "pseudotv-slot-") + programme.Id.ToString("N"),
                ChannelId = ExternalId(channelId),
                Name = visible ? programme.SeriesTitle ?? programme.Title : "Scheduled programming",
                EpisodeTitle = series ? programme.Title : null,
                Overview = visible ? programme.Description : null,
                Genres = visible ? programme.Genres.ToList() : [],
                StartDate = programme.Start.UtcDateTime,
                EndDate = programme.End.UtcDateTime,
                OfficialRating = visible ? programme.Rating : null,
                OriginalAirDate = visible ? programme.PremiereDate?.UtcDateTime : null,
                ProductionYear = visible ? programme.Year : null,
                SeasonNumber = visible ? programme.SeasonNumber : null,
                EpisodeNumber = visible ? programme.EpisodeNumber : null,
                IsMovie = item is MediaBrowser.Controller.Entities.Movies.Movie,
                IsSeries = series,
                SeriesId = (item as MediaBrowser.Controller.Entities.TV.Episode)?.SeriesId.ToString("N"),
                IsRepeat = visible && programme.IsRepeat,
                ImagePath = LocalArtwork(image)
            };
        }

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

    private static string? LocalArtwork(BaseItem? item)
    {
        var path = item?.GetImagePath(ImageType.Primary, 0);
        return path is not null && Path.IsPathFullyQualified(path) && File.Exists(path) ? path : null;
    }
}

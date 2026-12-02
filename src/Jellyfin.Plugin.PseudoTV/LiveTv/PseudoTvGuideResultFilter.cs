using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Enriches guide DTOs after authorization while Jellyfin's materialized guide stays neutral.</summary>
public sealed class PseudoTvGuideResultFilter(
    IPseudoTvLineup lineup, PseudoTvBroadcast broadcast, SharedTvAccess access, ILibraryManager library) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!context.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller) ||
            !string.Equals(controller, "LiveTv", StringComparison.Ordinal) ||
            context.Result is not ObjectResult result || lineup.Options is not { Enabled: true, PublishProgrammeMetadata: true } options ||
            !access.TryAuthorizeRequest(out var viewer) || viewer == Guid.Empty)
        {
            return;
        }

        IEnumerable<BaseItemDto>? items = result.Value switch
        {
            QueryResult<BaseItemDto> query => query.Items,
            BaseItemDto item => [item],
            _ => null
        };
        if (items is null)
        {
            return;
        }

        var audience = access.GetAudience();
        if (!access.MayPublishMetadata(options, audience))
        {
            return;
        }

        var channels = new Dictionary<Guid, ChannelDefinition?>();
        var sources = new Dictionary<Guid, BaseItem?>();
        var present = false;
        foreach (var item in items)
        {
            if (item.Type is BaseItemKind.TvChannel or BaseItemKind.LiveTvChannel && FindChannel(item.Id) is { } channel)
            {
                EnrichChannel(item, channel);
                if (item.CurrentProgram is { } current)
                {
                    EnrichProgramme(current, channel);
                }
            }
            else if (item.Type is BaseItemKind.Program or BaseItemKind.TvProgram or BaseItemKind.LiveTvProgram
                     && item.ChannelId is { } channelId && FindChannel(channelId) is { } programmeChannel)
            {
                EnrichProgramme(item, programmeChannel);
            }
        }

        if (present)
        {
            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
        }

        ChannelDefinition? FindChannel(Guid id)
        {
            if (!channels.TryGetValue(id, out var channel))
            {
                channel = library.GetItemById<LiveTvChannel>(id) is { } native
                    && PseudoTvBroadcast.TryParseExternalId(native.ExternalId, out var channelId)
                    ? broadcast.GetChannel(channelId) : null;
                channels.Add(id, channel);
            }

            return channel;
        }

        BaseItem? FindShared(Guid id)
        {
            if (!sources.TryGetValue(id, out var source))
            {
                source = access.FindShared(id, options.SharedLibraryIds, audience);
                sources.Add(id, source);
            }

            return source;
        }

        void EnrichChannel(BaseItemDto item, ChannelDefinition channel)
        {
            if (lineup.GetSchedule(channel.Id) is not { } schedule ||
                !schedule.Programmes.Any(programme => programme.MediaId is Guid id && FindShared(id) is not null))
            {
                return;
            }

            item.Name = channel.Name;
            item.Tags = channel.Group is { } group ? [group] : [];
            present = true;
        }

        void EnrichProgramme(BaseItemDto item, ChannelDefinition channel)
        {
            if (item.StartDate is not { } start ||
                lineup.GetSchedule(channel.Id)?.At(new DateTimeOffset(DateTime.SpecifyKind(start, DateTimeKind.Utc))) is not { } programme ||
                programme.Start.UtcDateTime != start || programme.MediaId is not { } mediaId ||
                FindShared(mediaId) is not { } media)
            {
                return;
            }

            var series = media is Episode;
            item.ChannelName = channel.Name;
            item.Name = series ? programme.SeriesTitle ?? programme.Title : programme.Title;
            item.OriginalTitle = programme.OriginalTitle;
            item.EpisodeTitle = series ? programme.Title : null;
            item.Overview = programme.Description;
            item.Genres = programme.Genres;
            item.PremiereDate = programme.PremiereDate?.UtcDateTime;
            item.ProductionYear = programme.Year;
            item.OfficialRating = programme.Rating;
            item.ParentIndexNumber = programme.SeasonNumber;
            item.IndexNumber = programme.EpisodeNumber;
            item.IsMovie = media is Movie;
            item.IsSeries = series;
            item.IsRepeat = programme.IsRepeat;
            present = true;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

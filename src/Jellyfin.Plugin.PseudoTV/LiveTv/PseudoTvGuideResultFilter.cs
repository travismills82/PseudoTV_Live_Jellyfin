using Jellyfin.Data.Enums;
using Jellyfin.Plugin.PseudoTV.Artwork;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Enriches guide DTOs after authorization while Jellyfin's materialized guide stays neutral.</summary>
public sealed class PseudoTvGuideResultFilter(
    IPseudoTvLineup lineup, PseudoTvBroadcast broadcast, SharedTvAccess access, ILibraryManager library,
    PseudoTvArtwork artwork, PseudoTvArtworkSessions artworkSessions) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!context.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller) ||
            !(controller == "LiveTv" || controller is "Items" or "UserLibrary" &&
                context.ActionDescriptor.RouteValues.TryGetValue("action", out var action) && action is "GetItem" or "GetItemLegacy") ||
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
        var channelArtwork = new Dictionary<Guid, PseudoTvArtwork.Asset?>();
        var programmeArtwork = new Dictionary<(Guid Media, Guid? Configured, ImageType Type), PseudoTvArtwork.Asset?>();
        var includeArtwork = !bool.TryParse(context.HttpContext.Request.Query["EnableImages"], out var requestedImages) || requestedImages;
        var present = false;
        var artworkSessionIssued = false;
        string? artworkGrant = null;
        foreach (var item in items)
        {
            if (item.Type is BaseItemKind.TvChannel or BaseItemKind.LiveTvChannel && FindChannel(item.Id) is { } channel)
            {
                EnrichChannel(item, channel);
                if (item.CurrentProgram is { } current)
                {
                    EnrichProgramme(current, channel, item.Id);
                }
            }
            else if (item.Type is BaseItemKind.Program or BaseItemKind.TvProgram or BaseItemKind.LiveTvProgram
                     && item.ChannelId is { } channelId && FindChannel(channelId) is { } programmeChannel)
            {
                EnrichProgramme(item, programmeChannel, channelId);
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
            if (includeArtwork && GetChannelArtwork(channel) is { } logo)
            {
                SetImageTag(item, ImageType.Primary, logo);
                SetImageTag(item, ImageType.Logo, logo);
            }

            present = true;
        }

        void EnrichProgramme(BaseItemDto item, ChannelDefinition channel, Guid nativeChannelId)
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
            if (includeArtwork)
            {
                SetImageTag(item, ImageType.Primary, GetProgrammeArtwork(programme, media, ImageType.Primary) ?? PseudoTvArtwork.Fallback(channel));
                foreach (var type in new[] { ImageType.Thumb, ImageType.Logo, ImageType.Backdrop })
                {
                    if (GetProgrammeArtwork(programme, media, type) is { } picture)
                    {
                        SetImageTag(item, type, picture);
                    }
                }

                if (GetChannelArtwork(channel) is { } logo)
                {
                    item.ChannelPrimaryImageTag = ImageTag(nativeChannelId, logo);
                }
            }

            present = true;
        }

        PseudoTvArtwork.Asset? GetProgrammeArtwork(Programme programme, BaseItem media, ImageType type)
        {
            var key = (media.Id, programme.ArtworkItemId, type);
            if (!programmeArtwork.TryGetValue(key, out var asset))
            {
                asset = artwork.ForProgramme(programme, media, type, FindShared);
                programmeArtwork.Add(key, asset);
            }

            return asset;
        }

        PseudoTvArtwork.Asset? GetChannelArtwork(ChannelDefinition channel)
        {
            if (!channelArtwork.TryGetValue(channel.Id, out var asset))
            {
                asset = artwork.ForChannel(channel, ImageType.Primary, FindShared, audience);
                channelArtwork.Add(channel.Id, asset);
            }

            return asset;
        }

        void SetImageTag(BaseItemDto item, ImageType type, PseudoTvArtwork.Asset asset)
        {
            var tag = ImageTag(item.Id, asset);
            if (type == ImageType.Backdrop)
            {
                item.BackdropImageTags = [tag];
                return;
            }

            item.ImageTags ??= [];
            item.ImageTags[type] = tag;
        }

        string ImageTag(Guid itemId, PseudoTvArtwork.Asset asset)
        {
            if (!artworkSessionIssued)
            {
                artworkGrant = artworkSessions.Issue(context.HttpContext, viewer);
                artworkSessionIssued = true;
            }

            return PseudoTvArtworkSessions.Tag(artworkGrant, itemId, asset.Stamp);
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

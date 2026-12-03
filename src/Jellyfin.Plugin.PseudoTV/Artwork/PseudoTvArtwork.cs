using System.Globalization;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Resolves artwork through live lineup permissions without persisting library art on guide items.</summary>
public sealed class PseudoTvArtwork(IPseudoTvLineup lineup, PseudoTvBroadcast broadcast, ILibraryManager library, IImageProcessor images)
    : IDisposable
{
    private const string ProgrammePrefix = "pseudotv-slot-";
    private const int MaximumImageBytes = 16 * 1024 * 1024;
    private const int MaximumSourceDimension = 5000;
    private const int MaximumPlaylistArtworkMembers = 128;
    private readonly SemaphoreSlim _imageProcessors = new(2);
    private readonly MemoryCache _stationLogos = new(new MemoryCacheOptions { SizeLimit = 1024 * 1024 });

    internal bool IsNativeItem(BaseItem item) => item switch
    {
        LiveTvChannel => PseudoTvBroadcast.TryParseExternalId(item.ExternalId, out _),
        LiveTvProgram => item.ExternalId?.StartsWith(ProgrammePrefix, StringComparison.Ordinal) == true &&
            library.GetItemById<LiveTvChannel>(item.ChannelId) is { } channel &&
            PseudoTvBroadcast.TryParseExternalId(channel.ExternalId, out _),
        _ => false
    };

    internal (ChannelDefinition Channel, Programme? Programme)? FindNativeItem(BaseItem native)
    {
        var nativeChannel = native as LiveTvChannel ?? library.GetItemById<LiveTvChannel>(native.ChannelId);
        if (nativeChannel is null || !PseudoTvBroadcast.TryParseExternalId(nativeChannel.ExternalId, out var channelId) ||
            broadcast.GetChannel(channelId) is not { } channel)
        {
            return null;
        }

        if (native is LiveTvChannel)
        {
            return (channel, null);
        }

        if (native is not LiveTvProgram programme ||
            lineup.GetSchedule(channelId)?.At(new DateTimeOffset(DateTime.SpecifyKind(programme.StartDate, DateTimeKind.Utc))) is not { } slot ||
            slot.Start.UtcDateTime != programme.StartDate ||
            !string.Equals(programme.ExternalId, ProgrammePrefix + slot.Id.ToString("N") + "_" + nativeChannel.ExternalId, StringComparison.Ordinal))
        {
            return null;
        }

        return (channel, slot);
    }

    internal Asset? ForChannel(ChannelDefinition channel, ImageType requested, Func<Guid, BaseItem?> shared,
        IReadOnlyList<User> audience)
    {
        if (requested is not (ImageType.Primary or ImageType.Logo) ||
            lineup.GetSchedule(channel.Id)?.Programmes.Any(entry => entry.MediaId is Guid id && shared(id) is not null) != true)
        {
            return null;
        }

        var sources = channel.Sources.CollectionIds.Concat(channel.Sources.PlaylistIds).Concat(channel.Sources.SeriesIds).Take(2).ToArray();
        Guid[] candidates = channel.AutoKey is null && sources.Length == 1 ? sources : [];
        if (channel.LogoItemId is Guid explicitId && !candidates.Contains(explicitId))
        {
            candidates = [explicitId, .. candidates];
        }

        foreach (var candidate in candidates)
        {
            var item = channel.Sources.PlaylistIds.Contains(candidate)
                ? FindSharedPlaylist(candidate, shared, audience)
                : shared(candidate);
            if (Select(item, ImageType.Logo, ImageType.Primary, ImageType.Thumb) is { } image)
            {
                return image;
            }
        }

        return Fallback(channel);
    }

    private Playlist? FindSharedPlaylist(Guid id, Func<Guid, BaseItem?> shared, IReadOnlyList<User> audience)
    {
        if (library.GetItemById<Playlist>(id) is not { OpenAccess: true, IsFile: false } playlist ||
            !audience.Any(user => user.Id == playlist.OwnerUserId) ||
            !audience.All(playlist.IsVisibleStandalone) ||
            playlist.LinkedChildren.Length is 0 or > MaximumPlaylistArtworkMembers ||
            !playlist.LinkedChildren.All(link => link.ItemId is Guid member && shared(member) is { IsFolder: false }))
        {
            return null;
        }

        return playlist;
    }

    internal Asset? ForProgramme(Programme programme, BaseItem? media, ImageType requested, Func<Guid, BaseItem?> shared)
    {
        if (media is null)
        {
            return null;
        }

        var series = media is Episode episode ? shared(episode.SeriesId) : null;
        var configured = programme.ArtworkItemId is Guid artworkId && artworkId != media.Id ? shared(artworkId) : null;
        return requested switch
        {
            ImageType.Primary when media is Episode => Select(configured, ImageType.Thumb, ImageType.Primary)
                ?? Select(media, ImageType.Thumb, ImageType.Primary) ?? Select(series, ImageType.Thumb, ImageType.Primary),
            ImageType.Primary => Select(configured, ImageType.Primary) ?? Select(media, ImageType.Primary, ImageType.Thumb),
            ImageType.Thumb => Select(configured, ImageType.Thumb)
                ?? Select(media, ImageType.Thumb) ?? Select(series, ImageType.Thumb),
            ImageType.Backdrop => Select(configured, ImageType.Backdrop)
                ?? Select(media, ImageType.Backdrop) ?? Select(series, ImageType.Backdrop),
            ImageType.Logo => Select(media, ImageType.Logo) ?? Select(series, ImageType.Logo),
            _ => null
        };
    }

    internal Asset ForProgrammePrimary(ChannelDefinition channel, Programme programme, BaseItem media, Func<Guid, BaseItem?> shared) =>
        ForProgramme(programme, media, ImageType.Primary, shared) ?? Fallback(channel);

    internal async Task<IActionResult> OpenAsync(Asset asset, ImageType requested, CancellationToken cancellationToken)
    {
        if (asset is { Number: int number })
        {
            var png = _stationLogos.GetOrCreate(asset.Stamp, entry =>
            {
                var rendered = GeneratedChannelLogo.Draw(number, asset.Colored, asset.Label, asset.Palette);
                entry.Size = rendered.Length;
                return rendered;
            });
            return new FileContentResult(png!, "image/png");
        }

        if (!await _imageProcessors.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false))
        {
            return new StatusCodeResult(StatusCodes.Status429TooManyRequests);
        }

        try
        {
            var source = asset.Image!;
            var dimensions = images.GetImageDimensions(source.Path);
            if (dimensions.Width is <= 0 or > MaximumSourceDimension || dimensions.Height is <= 0 or > MaximumSourceDimension)
            {
                return new NotFoundResult();
            }

            var (path, mime, _) = await images.ProcessImage(new ImageProcessingOptions
            {
                Item = asset.Item!,
                ItemId = asset.Item!.Id,
                Image = source,
                Quality = 85,
                MaxWidth = requested == ImageType.Backdrop ? 768 : 480,
                MaxHeight = requested == ImageType.Backdrop ? 432 : 480,
                SupportedOutputFormats = [ImageFormat.Png, ImageFormat.Jpg, ImageFormat.Webp]
            }).ConfigureAwait(false);
            if (mime is not ("image/png" or "image/jpeg" or "image/webp"))
            {
                return new NotFoundResult();
            }

            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 16384, FileOptions.Asynchronous);
            return new FileStreamResult(file, mime);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            return new NotFoundResult();
        }
        finally
        {
            _imageProcessors.Release();
        }
    }

    internal static Asset? ForWatermark(BaseItem item) => Select(item, ImageType.Logo, ImageType.Primary);

    internal static Asset Fallback(ChannelDefinition channel)
    {
        var colored = channel.Sources.IncludeGenres.Length > 0;
        var palette = channel.Sources.Affiliations.Length == 0 ? StationPalette.Default : channel.Group switch
        {
            "Streaming movies" or "Original movie networks" or "Distributors" => StationPalette.Movies,
            "Production studios" => StationPalette.Studio,
            "International networks" => StationPalette.International,
            _ => StationPalette.Television
        };
        return new Asset(null, null, channel.Number, colored,
            FormattableString.Invariant($"station-v3-{channel.Number}-{colored}-{palette}-{channel.Name}"), channel.Name, palette);
    }

    private static Asset? Select(BaseItem? item, params ImageType[] types)
    {
        if (item is null)
        {
            return null;
        }

        foreach (var type in types)
        {
            var image = item.GetImageInfo(type, 0);
            if (image is null || !image.IsLocalFile || !Path.IsPathFullyQualified(image.Path) ||
                Path.GetExtension(image.Path).ToUpperInvariant() is not (".PNG" or ".JPG" or ".JPEG" or ".WEBP"))
            {
                continue;
            }

            try
            {
                var file = new FileInfo(image.Path);
                if (!file.Exists || file.Length is <= 0 or > MaximumImageBytes)
                {
                    continue;
                }

                var info = new ItemImageInfo
                {
                    Path = image.Path,
                    Type = image.Type,
                    DateModified = file.LastWriteTimeUtc,
                    Width = image.Width,
                    Height = image.Height
                };
                var stamp = string.Create(CultureInfo.InvariantCulture,
                    $"{item.Id:N}:{type}:{image.Path}:{file.LastWriteTimeUtc.Ticks}:{file.Length}");
                return new Asset(item, info, null, false, stamp);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An item or its image was removed during metadata refresh.
            }
        }

        return null;
    }

    internal sealed record Asset(BaseItem? Item, ItemImageInfo? Image, int? Number, bool Colored, string Stamp,
        string? Label = null, StationPalette Palette = StationPalette.Default);

    public void Dispose() => _stationLogos.Dispose();
}

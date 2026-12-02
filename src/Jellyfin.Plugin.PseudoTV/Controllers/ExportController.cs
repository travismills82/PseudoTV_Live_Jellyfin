using System.Text;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Controllers;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("PseudoTV/Export")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ExportController(
    LineupCoordinator lineup, PseudoTvBroadcast broadcast, SharedTvAccess access,
    FfmpegChannelStreamFactory streams, IApplicationPaths paths, TimeProvider clock) : ControllerBase
{
    private static readonly SemaphoreSlim XmlExportSlot = new(1);
    private const int MaximumGuideEntries = 250_000;

    [HttpGet("M3u")]
    public IActionResult M3u(CancellationToken cancellationToken)
    {
        if (!ExportEnabled())
        {
            return NotFound();
        }

        var origin = GetOrigin();
        using var output = new StringWriter();
        var options = lineup.Options;
        var audience = access.GetAudience();
        var details = access.MayPublishMetadata(options, audience);
        GuideExports.WriteM3u(output, Channels(options, audience, details, cancellationToken),
            channel => new Uri(origin, $"PseudoTV/Export/Stream/{channel.Id:N}/stream.ts"),
            id => ArtworkUri(origin, id), new Uri(origin, "PseudoTV/Export/Xmltv"), includeChannelDetails: details);
        return File(Encoding.UTF8.GetBytes(output.ToString()), "audio/x-mpegurl", "pseudotv.m3u");
    }

    [HttpGet("Xmltv")]
    public IActionResult XmlTv(CancellationToken cancellationToken)
    {
        if (!ExportEnabled())
        {
            return NotFound();
        }

        if (!XmlExportSlot.Wait(0, cancellationToken))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        FileStream? output = null;
        var handedOff = false;
        try
        {
            var start = clock.GetUtcNow();
            var end = start.AddDays(lineup.State.Configuration.Schedule.GuideDays);
            var schedules = new Dictionary<Guid, ChannelSchedule>();
            var entries = 0;
            var options = lineup.Options;
            var audience = access.GetAudience();
            var cache = new Dictionary<Guid, bool>();
            var details = access.MayPublishMetadata(options, audience);
            var channels = Channels(options, audience, details, cancellationToken);
            foreach (var channel in GuideExports.GetListedChannels(channels))
            {
                if (lineup.GetSchedule(channel.Id) is not { } schedule)
                {
                    continue;
                }

                var guide = new List<Programme>();
                foreach (var programme in schedule.Between(start, end))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++entries > MaximumGuideEntries)
                    {
                        return UnprocessableEntity("The export exceeds the programme limit. Reduce the number of channels or guide days.");
                    }

                    guide.Add(details && programme.MediaId is Guid id && IsShared(id)
                        ? programme with
                        {
                            ArtworkItemId = programme.ArtworkItemId is Guid art && IsShared(art) ? art : null
                        }
                        : Redact(programme));
                }

                schedules[channel.Id] = schedule with { Programmes = guide.ToArray() };
            }

            var directory = Path.Combine(paths.CachePath, "pseudotv");
            Directory.CreateDirectory(directory);
            output = new FileStream(Path.Combine(directory, $"{Guid.NewGuid():N}.xml"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
            var origin = GetOrigin();
            GuideExports.WriteXmlTv(output, channels, schedules, start, end, id => ArtworkUri(origin, id), cancellationToken,
                includeChannelDetails: details);
            output.Position = 0;
            var file = File(output, "application/xml", "pseudotv.xml");
            HttpContext.Response.RegisterForDispose(new ExportLease());
            handedOff = true;
            output = null;
            return file;

            bool IsShared(Guid id)
            {
                if (!cache.TryGetValue(id, out var visible))
                {
                    visible = access.FindShared(id, options.SharedLibraryIds, audience) is not null;
                    cache.Add(id, visible);
                }

                return visible;
            }
        }
        finally
        {
            output?.Dispose();
            if (!handedOff)
            {
                XmlExportSlot.Release();
            }
        }
    }

    [HttpGet("Stream/{channelId:guid}/stream.ts")]
    public async Task<IActionResult> Stream(Guid channelId, CancellationToken cancellationToken)
    {
        if (!ExportEnabled() || !access.TryAuthorizeRequest(out var viewerId) || viewerId == Guid.Empty ||
            broadcast.GetChannel(channelId) is null || broadcast.GetTuner() is not { } tuner)
        {
            return NotFound();
        }

        var reservation = streams.Create(channelId, tuner.Id, viewerId);
        HttpContext.Response.RegisterForDispose(reservation);
        await reservation.Open(cancellationToken).ConfigureAwait(false);
        return File(reservation.GetStream(), "video/mp2t");
    }

    [HttpGet("Artwork/{itemId:guid}")]
    public IActionResult Artwork(Guid itemId)
    {
        var options = lineup.Options;
        var audience = access.GetAudience();
        if (!ExportEnabled() || !access.MayPublishMetadata(options, audience) ||
            !access.TryAuthorizeRequest(out var viewerId) || viewerId == Guid.Empty ||
            GetArtworkPath(itemId, options, audience) is not { } image)
        {
            return NotFound();
        }

        return PhysicalFile(image.Path, image.ContentType);
    }

    private bool ExportEnabled() => lineup.Options is { Enabled: true, EnableAuthenticatedExports: true };

    private ChannelDefinition[] Channels(NativeTvOptions options, IReadOnlyList<Jellyfin.Database.Implementations.Entities.User> audience,
        bool allowDetails, CancellationToken cancellationToken)
    {
        return broadcast.GetChannels(cancellationToken).Select(channel =>
        {
            PseudoTvBroadcast.TryParseExternalId(channel.Id, out var id);
            var definition = broadcast.GetChannel(id);
            return new ChannelDefinition
            {
                Id = id,
                Name = allowDetails ? definition?.Name ?? channel.Name : channel.Name,
                Group = definition?.Group,
                ExportRules = definition?.ExportRules,
                LogoItemId = allowDetails && definition?.LogoItemId is Guid logo && GetArtworkPath(logo, options, audience) is not null
                    ? logo : null,
                Number = int.Parse(channel.Number, System.Globalization.CultureInfo.InvariantCulture)
            };
        }).ToArray();
    }

    private Uri GetOrigin() => new UriBuilder(Request.Scheme, Request.Host.Host, Request.Host.Port ?? -1,
        (Request.PathBase.Value ?? string.Empty).TrimEnd('/') + "/").Uri;

    private static Uri ArtworkUri(Uri origin, Guid itemId) => new(origin, $"PseudoTV/Export/Artwork/{itemId:N}");

    private (string Path, string ContentType)? GetArtworkPath(Guid id, NativeTvOptions options,
        IReadOnlyList<Jellyfin.Database.Implementations.Entities.User> audience)
    {
        var path = access.FindShared(id, options.SharedLibraryIds, audience)?.GetImagePath(ImageType.Primary, 0);
        if (path is null || !Path.IsPathFullyQualified(path) || !System.IO.File.Exists(path))
        {
            return null;
        }

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => (path, "image/jpeg"),
            ".png" => (path, "image/png"),
            ".webp" => (path, "image/webp"),
            _ => null
        };
    }

    private static Programme Redact(Programme programme) => new()
    {
        Id = programme.Id,
        Kind = programme.Kind,
        Title = "Scheduled programming",
        Start = programme.Start,
        End = programme.End
    };

    private sealed class ExportLease : IDisposable
    {
        public void Dispose() => XmlExportSlot.Release();
    }
}

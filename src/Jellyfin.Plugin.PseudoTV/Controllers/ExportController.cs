using System.Text;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Services;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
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

        var origin = new UriBuilder(Request.Scheme, Request.Host.Host, Request.Host.Port ?? -1,
            (Request.PathBase.Value ?? string.Empty).TrimEnd('/') + "/").Uri;
        using var output = new StringWriter();
        GuideExports.WriteM3u(output, Channels(cancellationToken),
            channel => new Uri(origin, $"PseudoTV/Export/Stream/{channel.Id:N}/stream.ts"),
            guideUri: new Uri(origin, "PseudoTV/Export/Xmltv"));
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
            var channels = Channels(cancellationToken);
            var start = clock.GetUtcNow();
            var end = start.AddDays(lineup.State.Configuration.Schedule.GuideDays);
            var schedules = new Dictionary<Guid, ChannelSchedule>();
            var entries = 0;
            var options = lineup.Options;
            var audience = access.GetAudience();
            var cache = new Dictionary<Guid, bool>();
            var details = access.MayPublishMetadata(options, audience);
            foreach (var channel in channels)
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

                    guide.Add(details && programme.MediaId is Guid id && IsShared(id) ? programme : Redact(programme));
                }

                schedules[channel.Id] = schedule with { Programmes = guide.ToArray() };
            }

            var directory = Path.Combine(paths.CachePath, "pseudotv");
            Directory.CreateDirectory(directory);
            output = new FileStream(Path.Combine(directory, $"{Guid.NewGuid():N}.xml"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
            GuideExports.WriteXmlTv(output, channels, schedules, start, end, cancellationToken: cancellationToken);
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

    private bool ExportEnabled() => lineup.Options is { Enabled: true, EnableAuthenticatedExports: true };

    private ChannelDefinition[] Channels(CancellationToken cancellationToken) =>
        broadcast.GetChannels(cancellationToken).Select(channel =>
        {
            PseudoTvBroadcast.TryParseExternalId(channel.Id, out var id);
            return new ChannelDefinition
            {
                Id = id,
                Name = channel.Name,
                Group = channel.ChannelGroup,
                Number = int.Parse(channel.Number, System.Globalization.CultureInfo.InvariantCulture)
            };
        }).ToArray();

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

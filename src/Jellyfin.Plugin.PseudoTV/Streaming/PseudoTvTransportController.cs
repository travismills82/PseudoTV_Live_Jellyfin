using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Feeds the built-in Jellyfin FFmpeg process from a reserved tuner on the server loopback.</summary>
[ApiController]
[Route("PseudoTv/Transport")]
public sealed class PseudoTvTransportController(FfmpegChannelStreamFactory streams) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("{id:guid}/stream.ts")]
    public IActionResult Read(Guid id)
    {
        var connection = HttpContext.Connection;
        if (!IsLoopback(connection.RemoteIpAddress) || !IsLoopback(connection.LocalIpAddress)
            || !IPAddress.TryParse(Request.Host.Host, out var host) || !IsLoopback(host)
            || Request.Headers.ContainsKey("Forwarded") || Request.Headers.ContainsKey("X-Forwarded-For")
            || Request.Headers.ContainsKey("X-Forwarded-Host") || Request.Headers.ContainsKey("X-Original-For"))
        {
            return NotFound();
        }

        var stream = streams.OpenTransport(id);
        return stream is null ? NotFound() : File(stream, "video/mp2t");
    }

    private static bool IsLoopback(IPAddress? address)
        => address is not null && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}

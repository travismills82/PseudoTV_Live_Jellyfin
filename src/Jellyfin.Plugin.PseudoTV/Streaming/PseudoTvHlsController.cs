using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

[ApiController]
[Authorize(Policy = Policies.LiveTvAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("PseudoTV/Hls/{sessionId:guid}")]
public sealed class PseudoTvHlsController(PseudoTvHlsManager hls) : ControllerBase
{
    [HttpGet("media.m3u8")]
    public async Task<IActionResult> Media(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = hls.Find(sessionId);
        if (session is null)
        {
            return NotFound();
        }

        var playlist = await session.CreateMedia(AuthQuery(HttpContext), cancellationToken).ConfigureAwait(false);
        if (hls.Find(sessionId) is null)
        {
            return NotFound();
        }

        return playlist is null
            ? StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Content(playlist, HlsSession.MediaType);
    }

    [HttpGet("init.mp4")]
    [HttpHead("init.mp4")]
    public IActionResult Initialization(Guid sessionId) => ReadFragment(sessionId, HlsSession.Initialization);

    [HttpGet("segment/{sequence:long:min(0)}.m4s")]
    [HttpHead("segment/{sequence:long:min(0)}.m4s")]
    public IActionResult Segment(Guid sessionId, long sequence) => ReadFragment(sessionId, sequence);

    private IActionResult ReadFragment(Guid sessionId, long sequence)
    {
        var session = hls.Find(sessionId);
        var lease = session?.Open(sequence);
        if (session is null || lease is null)
        {
            return NotFound();
        }

        Response.RegisterForDispose(lease);
        Response.RegisterForDispose(session.Cancellation.Register(HttpContext.Abort));
        return File(lease.Input, "video/mp4", enableRangeProcessing: true);
    }

    // Jellyfin already places the authenticated viewer's access token in native
    // playback URLs so clients can fetch child HLS URLs without custom headers.
    internal static string AuthQuery(HttpContext context)
        => context.User.FindFirst("Jellyfin-Token")?.Value is { Length: > 0 and <= 256 } token
            ? QueryString.Create("ApiKey", token).Value!
            : string.Empty;
}

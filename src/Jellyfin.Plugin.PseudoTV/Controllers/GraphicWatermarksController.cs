using Jellyfin.Plugin.PseudoTV.Artwork;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Controllers;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("PseudoTV/Watermarks")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GraphicWatermarksController(GraphicWatermarks graphics) : ControllerBase
{
    [HttpGet]
    public IActionResult List() => Ok(graphics.List());

    [HttpPost]
    [RequestSizeLimit(GraphicWatermarks.MaximumUploadBytes)]
    public async Task<IActionResult> Upload(CancellationToken cancellationToken)
    {
        if (Request.ContentLength > GraphicWatermarks.MaximumUploadBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            var saved = await graphics.Upload(Request.Body, cancellationToken).ConfigureAwait(false);
            return CreatedAtAction(nameof(Read), new { id = saved.Id }, saved);
        }
        catch (InvalidDataException error)
        {
            return BadRequest(error.Message);
        }
        catch (GraphicUploadLimitException error)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Unable to store the image.");
        }
    }

    [HttpGet("{id:guid}")]
    public IActionResult Read(Guid id)
    {
        var image = graphics.Read(id);
        return image is null ? NotFound() : File(image, "image/png");
    }

    [HttpDelete("{id:guid}")]
    public IActionResult Delete(Guid id) => graphics.Delete(id) ? NoContent() : NotFound();

    [HttpGet("ChannelArtwork")]
    public async Task<IActionResult> ReadChannelArtwork(Guid? itemId, int number, CancellationToken cancellationToken)
    {
        if (number is < 1 or > ConfigurationValidation.MaximumChannelNumber)
        {
            return BadRequest("Invalid channel number.");
        }

        try
        {
            var image = itemId.HasValue ? await graphics.ReadChannelArtwork(itemId.Value, cancellationToken).ConfigureAwait(false)
                : GeneratedChannelLogo.Draw(number, false);
            return image is null ? NotFound() : File(image, "image/png");
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return NotFound();
        }
    }
}

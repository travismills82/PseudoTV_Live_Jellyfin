using Jellyfin.Plugin.PseudoTV.LiveTv;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Serves PseudoTV image tags on Jellyfin's stock item image routes with live checks.</summary>
public sealed class PseudoTvArtworkFilter(
    PseudoTvArtwork artwork,
    PseudoTvArtworkSessions sessions,
    IPseudoTvLineup lineup,
    SharedTvAccess access,
    ILibraryManager library,
    IUserManager users,
    IAuthService authentication,
    IAuthorizationService authorization) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var route = context.ActionDescriptor.RouteValues;
        if (!route.TryGetValue("controller", out var controller) || controller != "Image" ||
            !route.TryGetValue("action", out var action) || action is not ("GetItemImage" or "GetItemImageByIndex" or "GetItemImage2") ||
            !context.ActionArguments.TryGetValue("itemId", out var rawId) || rawId is not Guid id ||
            library.GetItemById(id) is not { } native || !artwork.IsNativeItem(native))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Pragma = "no-cache";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Result = new NotFoundResult();

        if (!context.ActionArguments.TryGetValue("imageType", out var rawType) || rawType is not ImageType type ||
            context.ActionArguments.TryGetValue("imageIndex", out var rawIndex) && rawIndex is int index && index != 0)
        {
            return;
        }

        var (viewer, grant) = await sessions.AuthorizeAsync(http, users, authentication, authorization).ConfigureAwait(false);
        if (viewer == Guid.Empty || Resolve() is not { } asset)
        {
            return;
        }

        var tag = context.ActionArguments.TryGetValue("tag", out var rawTag) && rawTag is string boundTag
            ? boundTag : http.Request.Query["tag"].ToString();
        if (grant is not null && !string.Equals(tag, PseudoTvArtworkSessions.Tag(grant, id, asset.Stamp), StringComparison.Ordinal))
        {
            return;
        }

        var response = await artwork.OpenAsync(asset, type, http.RequestAborted).ConfigureAwait(false);
        if (response is NotFoundResult && type is ImageType.Primary or ImageType.Logo &&
            artwork.FindNativeItem(native) is { } item)
        {
            response = await artwork.OpenAsync(PseudoTvArtwork.Fallback(item.Channel), type, http.RequestAborted).ConfigureAwait(false);
        }

        if (response is FileResult)
        {
            var current = await sessions.AuthorizeAsync(http, users, authentication, authorization).ConfigureAwait(false);
            if (current.Viewer != viewer || current.Grant != grant || Resolve()?.Stamp != asset.Stamp)
            {
                (response as FileStreamResult)?.FileStream.Dispose();
                return;
            }
        }

        context.Result = response;

        PseudoTvArtwork.Asset? Resolve()
        {
            var options = lineup.Options;
            var audience = access.GetAudience();
            if (!options.Enabled || !access.MayPublishMetadata(options, audience) || artwork.FindNativeItem(native) is not { } item)
            {
                return null;
            }

            var validated = new Dictionary<Guid, BaseItem?>();
            return item.Programme is { } programme
                ? programme.MediaId is Guid source && Shared(source) is { } media
                    ? type == ImageType.Primary
                        ? artwork.ForProgrammePrimary(item.Channel, programme, media, Shared)
                        : artwork.ForProgramme(programme, media, type, Shared)
                    : null
                : artwork.ForChannel(item.Channel, type, Shared, audience);

            BaseItem? Shared(Guid source)
            {
                if (!validated.TryGetValue(source, out var found))
                {
                    found = access.FindShared(source, options.SharedLibraryIds, audience);
                    validated[source] = found;
                }

                return found;
            }
        }
    }
}

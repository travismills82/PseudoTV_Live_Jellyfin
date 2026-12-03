using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Applies Jellyfin library and parental checks to the entire shared native TV audience.</summary>
public sealed class SharedTvAccess(
    IPseudoTvLineup lineup, IUserManager users, ILibraryManager library, IHttpContextAccessor request, RecordingSecurity recordings)
{
    internal User[] GetAudience() => GetAudience(users);

    internal static User[] GetAudience(IUserManager users) => users.GetUsers()
        .Where(user => !user.HasPermission(PermissionKind.IsDisabled))
        .ToArray();

    internal BaseItem? FindShared(Guid id, IReadOnlyCollection<Guid> sharedLibraries, IReadOnlyList<User> audience)
        => FindShared(library, id, sharedLibraries, audience);

    internal static BaseItem? FindShared(ILibraryManager library, Guid id, IReadOnlyCollection<Guid> sharedLibraries,
        IReadOnlyList<User> audience)
    {
        if (sharedLibraries.Count == 0 || audience.Count == 0)
        {
            return null;
        }

        var item = library.GetItemById(id);
        if (item is null || !library.GetCollectionFolders(item).Any(folder => sharedLibraries.Contains(folder.Id)))
        {
            return null;
        }

        return audience.All(item.IsVisibleStandalone) ? item : null;
    }

    internal BaseItem? FindShared(Guid id)
    {
        var options = lineup.Options;
        return options.Enabled ? FindShared(id, options.SharedLibraryIds, GetAudience()) : null;
    }

    internal bool MayPublishMetadata(NativeTvOptions options, IReadOnlyList<User> audience)
        => options.PublishProgrammeMetadata && AudienceCoversLibraries(options, audience);

    internal static bool AudienceCoversLibraries(NativeTvOptions options, IReadOnlyList<User> audience)
        => audience.Count > 0 && options.SharedLibraryIds.Length > 0
            && audience.All(user => !user.HasContentRestrictions() || HasMatchingFolderAllowlist(user, options.SharedLibraryIds));

    private static bool HasMatchingFolderAllowlist(User user, Guid[] sharedLibraries)
    {
        // Each programme and its artwork still require a current shared-item check.
        // A folder allowlist may qualify only when it covers the entire broadcast source set.
        if (user.HasPermission(PermissionKind.EnableAllFolders)
            || user.MaxParentalRatingScore.HasValue
            || user.GetPreference(PreferenceKind.BlockedMediaFolders).Length > 0
            || user.GetPreference(PreferenceKind.BlockedTags).Length > 0
            || user.GetPreference(PreferenceKind.AllowedTags).Length > 0
            || user.GetPreference(PreferenceKind.BlockUnratedItems).Length > 0)
        {
            return false;
        }

        var allowedFolders = user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders);
        return sharedLibraries.All(allowedFolders.Contains);
    }

    internal bool TryAuthorizeRequest(out Guid viewerId)
    {
        viewerId = Guid.Empty;
        var context = request.HttpContext;
        if (context is null)
        {
            // The built-in recorder opens tuner streams in a server-side background job.
            return recordings.CanStart(lineup.Options);
        }

        return context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.User.FindFirst("Jellyfin-UserId")?.Value, out viewerId)
            && IsViewerAllowed(viewerId);
    }

    internal bool IsSessionAllowed(Guid viewerId)
        => viewerId == Guid.Empty ? recordings.CanStart(lineup.Options) : IsViewerAllowed(viewerId);

    internal bool IsViewerAllowed(Guid userId)
    {
        var user = userId == Guid.Empty ? null : users.GetUserById(userId);
        return user is not null && !user.HasPermission(PermissionKind.IsDisabled)
            && user.HasPermission(PermissionKind.EnableLiveTvAccess)
            && user.HasPermission(PermissionKind.EnableMediaPlayback);
    }

    internal bool RequestBelongsTo(Guid viewerId)
        => request.HttpContext is null || TryAuthorizeRequest(out var requester) && requester == viewerId;
}

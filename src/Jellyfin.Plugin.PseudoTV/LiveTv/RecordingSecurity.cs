using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.LiveTv;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Defines the dedicated native DVR location used for PseudoTV recordings.</summary>
public sealed class RecordingSecurity(IApplicationPaths paths, IConfigurationManager configuration,
    ILibraryManager library, IUserManager users)
{
    private readonly string _root = Path.GetFullPath(Path.Combine(paths.DataPath, "pseudotv-recordings"));

    internal bool Exists => Directory.Exists(_root);

    internal bool CanRead(Guid viewer) => viewer != Guid.Empty && users.GetUserById(viewer) is { } user
        && CanReadRecording(user);

    internal bool CanStart(NativeTvOptions options)
    {
        if (!options.Enabled || !options.AllowNativeRecordings ||
            configuration.GetConfiguration(PseudoTvNativeRegistration.ConfigurationKey) is not LiveTvOptions native ||
            !IsRoot(native.RecordingPath) ||
            (!string.IsNullOrEmpty(native.MovieRecordingPath) && !IsRoot(native.MovieRecordingPath)) ||
            (!string.IsNullOrEmpty(native.SeriesRecordingPath) && !IsRoot(native.SeriesRecordingPath)))
        {
            return false;
        }

        for (var directory = new DirectoryInfo(_root); directory is not null; directory = directory.Parent)
        {
            if (directory.LinkTarget is not null)
            {
                return false;
            }
        }

        var enabledUsers = users.GetUsers().Where(user => !user.HasPermission(PermissionKind.IsDisabled)).ToArray();
        if (!enabledUsers.Any(CanReadRecording))
        {
            return false;
        }

        var viewers = enabledUsers.Where(user => !user.HasPermission(PermissionKind.IsAdministrator)).ToArray();
        if (viewers.Length == 0)
        {
            return true;
        }

        var folders = library.GetVirtualFolders().Where(folder => folder.Locations.Any(OverlapsRoot)).ToArray();
        var folderIds = folders.Select(folder => Guid.TryParse(folder.ItemId, out var id) ? id : Guid.Empty).ToArray();
        return folders.Any(folder => folder.Locations.Any(IsRoot)) && !folderIds.Contains(Guid.Empty)
            && viewers.All(user => folderIds.All(id => !CanViewFolder(user, id)));
    }

    // Native DVR output has no durable mapping back to the permissions of all sources
    // mixed into it, so a library- or parental-restricted administrator cannot read it.
    private static bool CanReadRecording(User user) => user.HasPermission(PermissionKind.IsAdministrator)
        && !user.HasPermission(PermissionKind.IsDisabled)
        && user.HasPermission(PermissionKind.EnableLiveTvAccess)
        && user.HasPermission(PermissionKind.EnableMediaPlayback)
        && user.HasPermission(PermissionKind.EnableAllChannels)
        && user.GetPreference(PreferenceKind.BlockedChannels).Length == 0
        && !user.HasContentRestrictions() && user.IsParentalScheduleAllowed();

    private static bool CanViewFolder(User user, Guid id)
    {
        var blocked = user.GetPreferenceValues<Guid>(PreferenceKind.BlockedMediaFolders);
        return blocked.Length > 0 ? !blocked.Contains(id) :
            user.HasPermission(PermissionKind.EnableAllFolders) || user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders).Contains(id);
    }

    private bool OverlapsRoot(string path) => TryNormalize(path, out var fullPath) &&
        (OwnsPath(fullPath) || _root.StartsWith(Path.EndsInDirectorySeparator(fullPath) ? fullPath :
            fullPath + Path.DirectorySeparatorChar, Comparison));

    internal bool OwnsPath(string? path) => TryNormalize(path, out var fullPath)
        && (string.Equals(fullPath, _root, Comparison)
            || fullPath.StartsWith(_root + Path.DirectorySeparatorChar, Comparison));

    private bool IsRoot(string? path) => TryNormalize(path, out var fullPath)
        && string.Equals(fullPath, _root, Comparison);

    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool TryNormalize(string? path, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

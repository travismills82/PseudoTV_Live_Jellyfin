namespace Jellyfin.Plugin.PseudoTV.Library;

internal static class MetadataCacheFiles
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    internal static FileStream? OpenExisting(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null)
        {
            return null;
        }

        var stream = file.OpenRead();
        try
        {
            if (OperatingSystem.IsLinux() && File.GetUnixFileMode(stream.SafeFileHandle) != OwnerOnly)
            {
                File.SetUnixFileMode(stream.SafeFileHandle, OwnerOnly);
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static FileStream CreatePending(string path)
    {
        File.Delete(path);
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
            BufferSize = 16384
        };
        if (OperatingSystem.IsLinux())
        {
            options.UnixCreateMode = OwnerOnly;
        }

        return new FileStream(path, options);
    }
}

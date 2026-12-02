using System.Text;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Supplies local, filter-safe render files without exposing paths to clients.</summary>
internal sealed class LiveSubtitleFiles : IDisposable
{
    internal const int MaximumRenderFiles = 32;
    private readonly Lazy<CacheDirectory> _cache;
    private readonly object _admission = new();

    internal LiveSubtitleFiles(string cachePath) => _cache = new(() => PrepareCache(cachePath));

    internal RenderFile? Create(string content)
    {
        if (Encoding.UTF8.GetByteCount(content) > LiveSubtitleCues.MaximumExtractedBytes)
        {
            return null;
        }

        var directory = _cache.Value.Path;
        var file = new RenderFile(directory, $"caption-{Guid.NewGuid():N}.srt");
        var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        FileStream stream;
        lock (_admission)
        {
            if (RecognizedFiles(directory).Take(MaximumRenderFiles).Count() == MaximumRenderFiles)
            {
                return null;
            }

            stream = new FileStream(file.Path, options);
        }

        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(content);
            }

            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static CacheDirectory PrepareCache(string cachePath)
    {
        var directory = Path.Combine(Path.GetFullPath(cachePath), "pseudotv-subtitles-v1");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The PseudoTV subtitle cache must be a local directory.");
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var ownership = Path.Combine(directory, "owner.lock");
        if (new FileInfo(ownership).LinkTarget is not null)
        {
            throw new IOException("The PseudoTV subtitle cache owner lock must be a local file.");
        }

        var owner = new FileStream(ownership, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-2);
            foreach (var path in RecognizedFiles(directory))
            {
                if (File.GetLastWriteTimeUtc(path) < cutoff)
                {
                    Delete(path);
                }
            }

            return new CacheDirectory(directory, owner);
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    private static IEnumerable<string> RecognizedFiles(string directory)
    {
        foreach (var path in Directory.EnumerateFiles(directory, "caption-*.srt"))
        {
            var name = Path.GetFileName(path);
            if (name.Length == 44 && Guid.TryParseExact(name.AsSpan(8, 32), "N", out _))
            {
                yield return path;
            }
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cache directory is private. A failed deletion is eligible for a later startup cleanup.
        }
    }

    public void Dispose()
    {
        if (_cache.IsValueCreated)
        {
            _cache.Value.Ownership.Dispose();
        }
    }

    private sealed record CacheDirectory(string Path, FileStream Ownership);

    internal sealed record RenderFile(string Directory, string Name) : IDisposable
    {
        internal string Path => System.IO.Path.Combine(Directory, Name);

        public void Dispose() => Delete(Path);
    }
}

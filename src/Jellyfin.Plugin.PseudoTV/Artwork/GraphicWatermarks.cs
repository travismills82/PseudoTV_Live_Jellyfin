using System.Buffers;
using System.Diagnostics;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Streaming;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Owns the bounded station graphic store and makes safe overlay bytes available to the playout worker.</summary>
public sealed class GraphicWatermarks(IApplicationPaths paths, IMediaEncoder encoder, SharedTvAccess access)
{
    internal const int MaximumUploadBytes = 2 * 1024 * 1024;
    private const int MaximumPngBytes = 1100 * 1024;
    private const int MaximumStorageBytes = 32 * 1024 * 1024;
    private const int MaximumUploads = 64;
    private const int MaximumCachedImages = 8;
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    private readonly string _directory = Path.Combine(Path.GetFullPath(paths.DataPath), "pseudotv-watermarks-v1");
    private readonly object _storeGate = new();
    private readonly SemaphoreSlim _decoders = new(2);
    private readonly Dictionary<string, byte[]> _artworkCache = new(StringComparer.Ordinal);

    internal IReadOnlyList<GraphicUpload> List()
    {
        lock (_storeGate)
        {
            return OwnedFiles().Select(file => new GraphicUpload(Guid.ParseExact(Path.GetFileNameWithoutExtension(file.Name), "N"),
                file.Length)).ToArray();
        }
    }

    internal async Task<GraphicUpload> Upload(Stream body, CancellationToken cancellationToken)
    {
        if (!await _decoders.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
        {
            throw new GraphicUploadLimitException("Image processors are busy. Try again.");
        }

        byte[] png;
        try
        {
            var data = await ReadBounded(body, MaximumUploadBytes, cancellationToken).ConfigureAwait(false);
            png = await Normalize(data, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _decoders.Release();
        }

        lock (_storeGate)
        {
            // Keep incomplete writes invisible, and reclaim the prior staged file after an interrupted write.
            EnsureDirectory();
            var pending = Path.Combine(_directory, "upload.pending");
            var uploads = OwnedFiles();
            if (uploads.Count >= MaximumUploads || uploads.Sum(file => file.Length) + png.Length > MaximumStorageBytes)
            {
                throw new GraphicUploadLimitException("The station graphic store is full.");
            }

            var id = Guid.NewGuid();
            File.Delete(pending);
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                using (var file = new FileStream(pending, options))
                {
                    file.Write(png);
                    file.Flush(flushToDisk: true);
                }

                File.Move(pending, PathFor(id));
                return new GraphicUpload(id, png.Length);
            }
            finally
            {
                File.Delete(pending);
            }
        }
    }

    internal byte[]? Read(Guid id)
    {
        lock (_storeGate)
        {
            if (id == Guid.Empty || !Directory.Exists(_directory))
            {
                return null;
            }

            EnsureDirectory();
            var file = new FileInfo(PathFor(id));
            if (!IsOwnedImage(file))
            {
                return null;
            }

            using var input = file.OpenRead();
            if (input.Length is <= 0 or > MaximumPngBytes)
            {
                return null;
            }

            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            return bytes.AsSpan().StartsWith(PngSignature) ? bytes : null;
        }
    }

    internal bool Delete(Guid id)
    {
        lock (_storeGate)
        {
            if (id == Guid.Empty || !Directory.Exists(_directory))
            {
                return false;
            }

            EnsureDirectory();
            var file = new FileInfo(PathFor(id));
            if (!IsOwnedImage(file))
            {
                return false;
            }

            file.Delete();
            return true;
        }
    }

    internal async Task<GraphicOverlay?> ForProgramme(ChannelDefinition channel, Guid? defaultUpload, bool isFiller,
        CancellationToken cancellationToken)
    {
        if (channel.GraphicWatermark is not { Enabled: true } settings || (isFiller && settings.SuppressFillers))
        {
            return null;
        }

        try
        {
            if (settings.UseChannelArtwork)
            {
                if (channel.LogoItemId is not Guid artwork)
                {
                    return new GraphicOverlay(GeneratedChannelLogo.Draw(channel.Number, false), settings);
                }

                var png = await ReadChannelArtwork(artwork, cancellationToken).ConfigureAwait(false);
                return png is null ? null : new GraphicOverlay(png, settings, artwork);
            }

            return (settings.UploadId ?? defaultUpload) is Guid id && Read(id) is { } graphic
                ? new GraphicOverlay(graphic, settings) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or GraphicUploadLimitException)
        {
            // A removed asset or unavailable renderer must not stop video playout.
            return null;
        }
    }

    internal async Task<byte[]?> ReadChannelArtwork(Guid id, CancellationToken cancellationToken)
    {
        if (access.FindShared(id) is not { } item || PseudoTvArtwork.ForWatermark(item) is not { Image: { } image } asset)
        {
            return null;
        }

        lock (_storeGate)
        {
            if (_artworkCache.TryGetValue(asset.Stamp, out var cached))
            {
                return cached;
            }
        }

        if (!await _decoders.WaitAsync(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            await using var input = File.OpenRead(image.Path);
            if (input.Length is <= 0 or > MaximumUploadBytes)
            {
                return null;
            }

            var data = await ReadBounded(input, MaximumUploadBytes, cancellationToken).ConfigureAwait(false);
            var png = await Normalize(data, cancellationToken).ConfigureAwait(false);
            lock (_storeGate)
            {
                if (_artworkCache.Count >= MaximumCachedImages)
                {
                    _artworkCache.Remove(_artworkCache.Keys.First());
                }

                _artworkCache[asset.Stamp] = png;
            }

            return png;
        }
        finally
        {
            _decoders.Release();
        }
    }

    private async Task<byte[]> Normalize(byte[] bytes, CancellationToken cancellationToken)
    {
        var decoder = Decoder(bytes);
        var path = encoder.EncoderPath;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new InvalidOperationException("Jellyfin FFmpeg is unavailable.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var arguments = new ProcessStartInfo(path)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-nostdin", "-hide_banner", "-loglevel", "error", "-xerror", "-protocol_whitelist", "pipe",
            "-f", decoder.Format, "-c:v", decoder.Codec, "-threads", "1", "-max_pixels", "4194304", "-i", "pipe:0",
            "-map", "0:v:0", "-frames:v", "1", "-filter_threads", "1",
            "-vf", "scale=w='min(512,iw)':h='min(512,ih)':force_original_aspect_ratio=decrease,format=rgba",
            "-c:v", "png", "-threads:v", "1", "-map_metadata", "-1", "-f", "image2pipe", "pipe:1"
        })
        {
            arguments.ArgumentList.Add(argument);
        }

        using var process = Process.Start(arguments) ?? throw new InvalidOperationException("Jellyfin FFmpeg is unavailable.");
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        var send = SendInput();
        try
        {
            var png = await ReadBounded(process.StandardOutput.BaseStream, MaximumPngBytes, timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0 || !png.AsSpan().StartsWith(PngSignature))
            {
                throw new InvalidDataException("The graphic could not be decoded within the image size limit.");
            }

            return png;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidDataException("The graphic could not be decoded within the time limit.");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // The decoder exited before it could be terminated.
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(send, stderr).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                // A rejected image can close the pipe before the write completes.
            }
        }

        async Task SendInput()
        {
            await using var input = process.StandardInput.BaseStream;
            await input.WriteAsync(bytes.AsMemory(), timeout.Token).ConfigureAwait(false);
        }
    }

    private static (string Format, string Codec) Decoder(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(PngSignature))
        {
            return ("png_pipe", "png");
        }

        if (bytes.StartsWith(new byte[] { 255, 216, 255 }))
        {
            return ("jpeg_pipe", "mjpeg");
        }

        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
        {
            return ("webp_pipe", "webp");
        }

        throw new InvalidDataException("Upload a PNG, JPEG or WebP image.");
    }

    private static async Task<byte[]> ReadBounded(Stream input, int limit, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, 16384), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > limit)
                {
                    throw new InvalidDataException("The graphic exceeds its size limit.");
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private List<FileInfo> OwnedFiles()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        EnsureDirectory();
        return new DirectoryInfo(_directory).EnumerateFiles("*.png")
            .Where(file => Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out var id)
                && id != Guid.Empty && IsOwnedImage(file))
            .Take(MaximumUploads + 1).OrderBy(file => file.CreationTimeUtc).ToList();
    }

    private string PathFor(Guid id) => Path.Combine(_directory, id.ToString("N") + ".png");

    private static bool IsOwnedImage(FileInfo file) => file.Exists
        && (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0
        && file.Length is > 0 and <= MaximumPngBytes;

    private void EnsureDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if ((File.GetAttributes(_directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The station graphic store must be a local directory.");
        }
    }
}

internal sealed record GraphicUpload(Guid Id, long Bytes);

internal sealed class GraphicUploadLimitException(string message) : Exception(message);

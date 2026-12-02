using System.Globalization;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Accounts for every owned fragment until its file is removed and its readers have finished.</summary>
internal sealed class HlsCache : IDisposable
{
    private const int MaximumFragments = 16_384;
    private const int MaximumReadersPerSession = 8;
    private readonly object _gate = new();
    private readonly Dictionary<(Guid Session, long Sequence), CachedFragment> _fragments = [];
    private readonly HashSet<string> _orphans = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, long> _channelBytes = [];
    private readonly Dictionary<Guid, int> _sessionReaders = [];
    private readonly string _directory;
    private readonly Func<long> _availableBytes;
    private readonly FileStream _ownership;
    private long _bytes;
    private long _cleanupErrors;
    private DateTimeOffset? _lastCleanup;

    public HlsCache(string appCachePath, Func<long>? availableBytes = null)
    {
        _directory = Path.Combine(Path.GetFullPath(appCachePath), "pseudotv-hls-v1");
        EnsureOwnedDirectory();
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _availableBytes = availableBytes ?? (() => new DriveInfo(_directory).AvailableFreeSpace);
        var ownership = Path.Combine(_directory, "owner.lock");
        if (File.Exists(ownership) && IsReparsePoint(ownership))
        {
            throw new IOException("The plugin HLS cache lock must be a local file.");
        }

        _ownership = OpenPrivateFile(ownership, FileMode.OpenOrCreate);
        try
        {
            foreach (var filename in Directory.EnumerateFiles(_directory, "*.bin"))
            {
                if (IsOwnedFileName(Path.GetFileName(filename)))
                {
                    _orphans.Add(filename);
                }
            }

            Sweep(DateTimeOffset.UtcNow);
        }
        catch
        {
            _ownership.Dispose();
            throw;
        }
    }

    public bool HasRoom(Guid channel, long bytes, HlsCacheOptions limits, DateTimeOffset now, long diskReserve = 0)
    {
        lock (_gate)
        {
            if (!Fits(channel, bytes, limits, diskReserve))
            {
                Sweep(now);
            }

            return Fits(channel, bytes, limits, diskReserve);
        }
    }

    public bool Store(Guid channel, Guid session, long sequence, byte[] bytes, double? startTime, HlsCacheOptions limits, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!HasRoom(channel, bytes.Length, limits, now))
            {
                return false;
            }

            EnsureOwnedDirectory();
            var filename = Path.Combine(_directory, FormattableString.Invariant($"{session:N}-{sequence:x16}.bin"));
            var key = (session, sequence);
            if (_fragments.ContainsKey(key))
            {
                throw new InvalidOperationException("An HLS fragment has already been published.");
            }

            FileStream? stream = null;
            try
            {
                stream = OpenPrivateFile(filename, FileMode.CreateNew);
                using (stream)
                {
                    stream.Write(bytes);
                }
            }
            catch (IOException)
            {
                _cleanupErrors++;
                if (stream is not null)
                {
                    _orphans.Add(filename);
                }

                return false;
            }

            _fragments.Add(key, new CachedFragment(channel, filename, bytes.Length, now, startTime));
            _bytes += bytes.Length;
            _channelBytes[channel] = _channelBytes.GetValueOrDefault(channel) + bytes.Length;
            return true;
        }
    }

    public void Expire(Guid session, long sequence, DateTimeOffset expires)
    {
        lock (_gate)
        {
            if (_fragments.TryGetValue((session, sequence), out var fragment))
            {
                fragment.Expires = expires;
            }
        }
    }

    public void Revoke(Guid session, DateTimeOffset now)
    {
        lock (_gate)
        {
            foreach (var (key, fragment) in _fragments)
            {
                if (key.Session == session)
                {
                    fragment.Expires = now;
                }
            }

            Sweep(now);
        }
    }

    public HlsFragmentLease? Open(Guid session, long sequence, DateTimeOffset now)
    {
        lock (_gate)
        {
            var readers = _sessionReaders.GetValueOrDefault(session);
            if (readers >= MaximumReadersPerSession || !_fragments.TryGetValue((session, sequence), out var fragment) || fragment.Expires <= now)
            {
                return null;
            }

            EnsureOwnedDirectory();
            try
            {
                if (IsReparsePoint(fragment.Path))
                {
                    return null;
                }

                var input = new FileStream(fragment.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                fragment.Readers++;
                _sessionReaders[session] = readers + 1;
                return new HlsFragmentLease(input, () => Release(session, fragment));
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    public void Sweep(DateTimeOffset now)
    {
        lock (_gate)
        {
            EnsureOwnedDirectory();
            foreach (var (key, fragment) in _fragments.ToArray())
            {
                if (fragment.Readers != 0 || fragment.Expires > now || !TryDelete(fragment.Path))
                {
                    continue;
                }

                _fragments.Remove(key);
                _bytes -= fragment.Length;
                var remaining = _channelBytes[fragment.Channel] - fragment.Length;
                if (remaining == 0)
                {
                    _channelBytes.Remove(fragment.Channel);
                }
                else
                {
                    _channelBytes[fragment.Channel] = remaining;
                }
            }

            _orphans.RemoveWhere(TryDelete);
            _lastCleanup = now;
        }
    }

    public double EarliestMediaTime(Guid session, DateTimeOffset now)
    {
        lock (_gate)
        {
            return _fragments.Where(pair => pair.Key.Session == session && pair.Value.Expires > now)
                .Select(pair => pair.Value.StartTime)
                .Min() ?? 0;
        }
    }

    public HlsCacheStatistics GetStatistics()
    {
        lock (_gate)
        {
            return new HlsCacheStatistics(
                _fragments.Keys.Count(key => key.Sequence >= 0),
                _bytes,
                new Dictionary<Guid, long>(_channelBytes),
                _fragments.Where(pair => pair.Key.Sequence >= 0).Select(pair => (DateTimeOffset?)pair.Value.Created).Min(),
                _lastCleanup,
                _orphans.Count,
                _cleanupErrors);
        }
    }

    public void Dispose() => _ownership.Dispose();

    private bool Fits(Guid channel, long bytes, HlsCacheOptions limits, long diskReserve)
    {
        if (_orphans.Count != 0 || _fragments.Count >= MaximumFragments || bytes < 0
            || _bytes + bytes > limits.MaximumTotalMiB * HlsCacheOptions.MiB
            || _channelBytes.GetValueOrDefault(channel) + bytes > limits.MaximumChannelMiB * HlsCacheOptions.MiB)
        {
            return false;
        }

        try
        {
            return _availableBytes() >= (limits.MinimumFreeMiB * HlsCacheOptions.MiB) + bytes + diskReserve;
        }
        catch (IOException)
        {
            _cleanupErrors++;
            return false;
        }
    }

    private void Release(Guid session, CachedFragment fragment)
    {
        lock (_gate)
        {
            fragment.Readers--;
            var readers = _sessionReaders[session] - 1;
            if (readers == 0)
            {
                _sessionReaders.Remove(session);
            }
            else
            {
                _sessionReaders[session] = readers;
            }
        }
    }

    private void EnsureOwnedDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if (IsReparsePoint(_directory))
        {
            throw new IOException("The plugin HLS cache must be a local directory.");
        }
    }

    private static FileStream OpenPrivateFile(string filename, FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(filename, options);
    }

    private bool TryDelete(string filename)
    {
        try
        {
            // File.Delete operates on the directory entry itself, including for a symlink.
            File.Delete(filename);
            return true;
        }
        catch (IOException)
        {
            _cleanupErrors++;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            _cleanupErrors++;
            return false;
        }
    }

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool IsOwnedFileName(string filename)
        => filename.Length == 53 && filename[32] == '-' && filename.EndsWith(".bin", StringComparison.Ordinal)
            && Guid.TryParseExact(filename.AsSpan(0, 32), "N", out _)
            && ulong.TryParse(filename.AsSpan(33, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    private sealed record CachedFragment(Guid Channel, string Path, int Length, DateTimeOffset Created, double? StartTime)
    {
        public DateTimeOffset Expires { get; set; } = DateTimeOffset.MaxValue;

        public int Readers { get; set; }
    }
}

internal sealed class HlsFragmentLease(FileStream input, Action release) : IDisposable
{
    private int _disposed;
    public FileStream Input { get; } = input;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Input.Dispose();
            release();
        }
    }
}

public sealed record HlsCacheStatistics(
    int Segments,
    long Bytes,
    IReadOnlyDictionary<Guid, long> ChannelBytes,
    DateTimeOffset? OldestFragment,
    DateTimeOffset? LastCleanup,
    int OrphanedFiles,
    long CleanupErrors);

using Jellyfin.Plugin.PseudoTV.Streaming;

namespace PseudoTV.UnitTests;

public sealed class HlsCacheTests : IDisposable
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z",
        System.Globalization.CultureInfo.InvariantCulture);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("pseudotv-hls-test-");

    [Fact]
    public void ExpiredActiveReaderPreventsReclamationAndIsChargedToChannel()
    {
        using var cache = CreateCache();
        var limits = new HlsCacheOptions { MaximumChannelMiB = 8, MaximumTotalMiB = 16 };
        var channel = Guid.NewGuid();
        var session = Guid.NewGuid();
        Assert.True(cache.Store(channel, session, 0, new byte[5 * 1024 * 1024], 0, limits, Start));
        using var reader = cache.Open(session, 0, Start);
        Assert.NotNull(reader);

        var expired = Start.AddSeconds(10);
        cache.Expire(session, 0, expired);
        Assert.Null(cache.Open(session, 0, expired));
        Assert.False(cache.Store(channel, session, 1, new byte[4 * 1024 * 1024], 1, limits, expired));
        Assert.Equal(5 * HlsCacheOptions.MiB, cache.GetStatistics().ChannelBytes[channel]);
        Assert.Equal(0, reader.Input.ReadByte());

        reader.Dispose();
        Assert.True(cache.Store(channel, session, 1, new byte[4 * 1024 * 1024], 1, limits, expired));
        Assert.Equal(4 * HlsCacheOptions.MiB, cache.GetStatistics().Bytes);
        Assert.Equal(1, cache.EarliestMediaTime(session, expired));
        Assert.Null(cache.Open(Guid.NewGuid(), 1, expired));
    }

    [Fact]
    public void GlobalLimitRejectsAnAdditionalChannelUntilExpiredDataIsReclaimed()
    {
        using var cache = CreateCache();
        var limits = new HlsCacheOptions { MaximumChannelMiB = 8, MaximumTotalMiB = 8 };
        var session = Guid.NewGuid();
        var otherSession = Guid.NewGuid();
        var otherChannel = Guid.NewGuid();
        var fragment = new byte[5 * 1024 * 1024];
        Assert.True(cache.Store(Guid.NewGuid(), session, 0, fragment, 0, limits, Start));
        Assert.False(cache.Store(otherChannel, otherSession, 0, fragment, 0, limits, Start));
        cache.Revoke(session, Start);
        Assert.True(cache.Store(otherChannel, otherSession, 0, fragment, 0, limits, Start));
    }

    [Fact]
    public void LowFreeSpaceRejectsBeforePersistingAnyBytes()
    {
        var diskFree = 64 * HlsCacheOptions.MiB;
        using var cache = new HlsCache(_directory.FullName, () => diskFree);
        var limits = new HlsCacheOptions { MinimumFreeMiB = 64 };
        var channel = Guid.NewGuid();
        var session = Guid.NewGuid();
        Assert.False(cache.Store(channel, session, 0, [1], 0, limits, Start));
        Assert.Equal(0, cache.GetStatistics().Bytes);

        diskFree++;
        Assert.True(cache.Store(channel, session, 0, [1], 0, limits, Start));
    }

    [Fact]
    public void StartupReclaimsOnlyRecognizedOwnedEntries()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_directory.FullName, "pseudotv-hls-v1"));
        var orphan = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}-0000000000000001.bin");
        var foreign = Path.Combine(directory.FullName, "media-library.bin");
        var outside = Path.Combine(_directory.FullName, $"{Guid.NewGuid():N}-0000000000000001.bin");
        File.WriteAllText(orphan, "stale");
        File.WriteAllText(foreign, "preserve");
        File.WriteAllText(outside, "outside cache");

        using var cache = CreateCache();
        Assert.Equal(0, cache.GetStatistics().OrphanedFiles);
        Assert.False(File.Exists(orphan));
        Assert.Equal("preserve", File.ReadAllText(foreign));
        Assert.Equal("outside cache", File.ReadAllText(outside));
    }

    [Fact]
    public void UnauthorizedSecondSessionCannotUseAnotherSessionsFileAndReadersAreBounded()
    {
        using var cache = CreateCache();
        var session = Guid.NewGuid();
        Assert.True(cache.Store(Guid.NewGuid(), session, 0, [42], 0, new(), Start));
        Assert.Null(cache.Open(Guid.NewGuid(), 0, Start));
        List<HlsFragmentLease> readers = [];
        try
        {
            for (var count = 0; count < 8; count++)
            {
                readers.Add(Assert.IsType<HlsFragmentLease>(cache.Open(session, 0, Start)));
            }

            Assert.Null(cache.Open(session, 0, Start));
            readers[0].Dispose();
            using var replacement = cache.Open(session, 0, Start);
            Assert.NotNull(replacement);
        }
        finally
        {
            foreach (var reader in readers)
            {
                reader.Dispose();
            }
        }
    }

    [Fact]
    public void CacheOwnershipIsExclusiveAndUnixFilesArePrivate()
    {
        using var cache = CreateCache();
        Assert.Throws<IOException>(() => CreateCache());
        var session = Guid.NewGuid();
        Assert.True(cache.Store(Guid.NewGuid(), session, 0, [42], 0, new(), Start));
        if (!OperatingSystem.IsWindows())
        {
            var directory = Path.Combine(_directory.FullName, "pseudotv-hls-v1");
            var fragment = Assert.Single(Directory.EnumerateFiles(directory, "*.bin"));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(fragment));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        }
    }

    public void Dispose() => _directory.Delete(recursive: true);

    private HlsCache CreateCache() => new(_directory.FullName, () => 1024 * HlsCacheOptions.MiB);
}

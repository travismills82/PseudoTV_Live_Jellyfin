namespace Jellyfin.Plugin.PseudoTV.Streaming;

/// <summary>Configures the plugin-owned rolling HLS cache.</summary>
public sealed record HlsCacheOptions
{
    public bool Enabled { get; init; } = true;
    public int PlaylistSegments { get; init; } = 10;
    public int RetentionSeconds { get; init; } = 20;
    public int IdleTimeoutSeconds { get; init; } = 25;
    public int CleanupIntervalSeconds { get; init; } = 2;
    public int MaximumChannelMiB { get; init; } = 256;
    public int MaximumTotalMiB { get; init; } = 1024;
    public int MinimumFreeMiB { get; init; } = 512;

    internal const long MiB = 1024L * 1024;

    internal void Validate()
    {
        if (PlaylistSegments is < 5 or > 30
            || RetentionSeconds is < 10 or > 120
            || IdleTimeoutSeconds is < 10 or > 120
            || CleanupIntervalSeconds is < 1 or > 30
            || MaximumChannelMiB is < 8 or > 4096
            || MaximumTotalMiB < MaximumChannelMiB || MaximumTotalMiB > 16384
            || MinimumFreeMiB is < 64 or > 131072)
        {
            throw new ArgumentException("Invalid HLS cache limits.");
        }
    }
}

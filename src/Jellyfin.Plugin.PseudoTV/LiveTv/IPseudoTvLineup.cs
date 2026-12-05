using System.Text.Json.Serialization;
using Jellyfin.Plugin.PseudoTV.Streaming;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.LiveTv;

/// <summary>Published read-only channel and schedule snapshots.</summary>
public interface IPseudoTvLineup
{
    NativeTvOptions Options { get; }

    IReadOnlyDictionary<Guid, ChannelDefinition> GetChannels();

    ChannelSchedule? GetSchedule(Guid channelId);
}

/// <summary>Native broadcast controls and a fixed output format for programme transitions.</summary>
public sealed record NativeTvOptions
{
    internal const int DefaultNativeGuideDays = 3;

    public bool Enabled { get; init; }
    public Guid[] SharedLibraryIds { get; init; } = [];
    public bool PublishProgrammeMetadata { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeGuideDays { get; init; }
    internal int PublishedGuideDays => NativeGuideDays ?? DefaultNativeGuideDays;
    public bool EnableAuthenticatedExports { get; init; }
    public bool AllowNativeRecordings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseViewerSubtitlePreferences { get; init; }
    public Guid? DefaultGraphicWatermarkId { get; init; }
    public HlsCacheOptions Hls { get; init; } = new();
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public int FramesPerSecond { get; init; } = 30;
    public int VideoBitrateKbps { get; init; } = 2400;
    public int AudioBitrateKbps { get; init; } = 128;
    public int MaximumStreams { get; init; } = 2;
    public bool Deinterlace { get; init; } = true;
    public HardwareAcceleration HardwareAcceleration { get; init; }

    public void Validate()
    {
        if (NativeGuideDays is < 1 or > 31)
        {
            throw new ArgumentException("Native guide days must be between 1 and 31.");
        }

        if (Hls is null || DefaultGraphicWatermarkId == Guid.Empty || SharedLibraryIds is null || SharedLibraryIds.Length > 1024 || SharedLibraryIds.Contains(Guid.Empty)
            || Width is < 320 or > 3840 || Width % 2 != 0
            || Height is < 180 or > 2160 || Height % 2 != 0
            || FramesPerSecond is < 20 or > 60
            || VideoBitrateKbps is < 300 or > 24000
            || AudioBitrateKbps is < 48 or > 320
            || MaximumStreams is < 1 or > 16
            || !Enum.IsDefined(HardwareAcceleration))
        {
            throw new ArgumentException("Invalid native broadcast profile.");
        }

        Hls.Validate();
    }
}

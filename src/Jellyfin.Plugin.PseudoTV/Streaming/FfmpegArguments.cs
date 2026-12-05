using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.PseudoTV.Artwork;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using PseudoTV.Core;

namespace Jellyfin.Plugin.PseudoTV.Streaming;

internal sealed record VideoInput(string Path, bool HasVideo, bool HasAudio, LiveSubtitleInput? Subtitle = null, int AudioStreamOrdinal = 0);

internal sealed record LiveSubtitleInput(string FilePath, int Index, string? SidecarFormat);

internal sealed record GraphicOverlay(byte[] Image, GraphicWatermark Settings, Guid? SourceItemId = null);

internal static class FfmpegArguments
{
    private const string AllowedInputFormats = "matroska,mov,mpegts,avi,mpeg,flv,asf,ogg,mp3,wav,flac,aac,ac3";

    internal static ProcessStartInfo Segment(
        string ffmpeg, VideoInput? input, NativeTvOptions profile, HardwareAcceleration acceleration,
        string renderDevice, TimeSpan seek, TimeSpan duration, TimeSpan transportOffset, ChannelDefinition? channel = null, GraphicOverlay? graphic = null,
        LiveSubtitleFiles.RenderFile? subtitles = null)
    {
        var info = Common(ffmpeg);
        var size = FormattableString.Invariant($"{profile.Width}x{profile.Height}");
        var rate = profile.FramesPerSecond.ToString(CultureInfo.InvariantCulture);
        var slate = $"color=c=0x182638:s={size}:r={rate}";
        AddHardwareDevice(info, acceleration, renderDevice);
        if (input is null)
        {
            Add(info, "-readrate", "1", "-f", "lavfi", "-i", slate);
        }
        else
        {
            Add(info, "-ss", Seconds(seek), "-readrate", "1", "-threads", "2",
                "-protocol_whitelist", "file,pipe", "-format_whitelist", AllowedInputFormats,
                "-i", input.Path);
        }

        if (input is { HasVideo: false })
        {
            Add(info, "-f", "lavfi", "-i", slate);
        }

        if (input is not { HasAudio: true })
        {
            Add(info, "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo");
        }

        var filters = new List<string>();
        if (input is { HasVideo: true } && profile.Deinterlace)
        {
            filters.Add("bwdif=mode=send_frame:deint=interlaced");
        }

        filters.Add($"scale={profile.Width}:{profile.Height}:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1");
        filters.Add($"pad={profile.Width}:{profile.Height}:(ow-iw)/2:(oh-ih)/2");
        filters.Add("setsar=1");
        filters.Add("setpts=PTS-STARTPTS");
        filters.Add($"fps={rate}");
        string? subtitleFilter = null;
        if (subtitles is not null)
        {
            info.WorkingDirectory = subtitles.Directory;
            subtitleFilter = $"subtitles=filename={subtitles.Name}:force_style='FontSize=22,Outline=2'";
        }

        if (channel?.Watermark is { Enabled: true } watermark)
        {
            AddWatermarkFilters(filters, channel.Number, watermark, profile.Width, profile.Height);
        }

        var video = input is { HasVideo: false } ? "1:v:0" : "0:v:0";
        var audio = input is { HasAudio: true }
            ? FormattableString.Invariant($"0:a:{input.AudioStreamOrdinal}")
            : input is { HasVideo: false } ? "2:a:0" : "1:a:0";
        if (graphic is null)
        {
            if (subtitleFilter is not null)
            {
                filters.Add(subtitleFilter);
            }

            AddHardwareFilters(filters, acceleration);
            Add(info, "-map", video, "-map", audio, "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1",
                "-vf", string.Join(',', filters));
        }
        else
        {
            info.RedirectStandardInput = true;
            Add(info, "-f", "png_pipe", "-c:v", "png", "-threads", "1", "-max_pixels", "262144",
                "-protocol_whitelist", "pipe", "-i", "pipe:0");
            var extraInput = 1 + (input is { HasVideo: false } ? 1 : 0) + (input is not { HasAudio: true } ? 1 : 0);
            Add(info, "-filter_complex_threads", "2", "-filter_complex",
                GraphicFilter(filters, video, extraInput, graphic.Settings, profile, acceleration, subtitleFilter),
                "-map", "[station_video]", "-map", audio, "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1");
        }

        Add(info, "-af", "aresample=48000:async=1:first_pts=0,asetpts=PTS-STARTPTS+1024/SR/TB,apad",
            "-t", Seconds(duration), "-shortest");
        AddVideoEncoder(info, acceleration, profile);
        Add(info, "-c:a", "aac", "-profile:a", "aac_low", "-ar", "48000", "-ac", "2",
            "-b:a", Kbps(profile.AudioBitrateKbps), "-output_ts_offset", Seconds(transportOffset),
            "-mpegts_copyts", "1", "-muxdelay", "0", "-muxpreload", "0",
            "-mpegts_flags", "initial_discontinuity+resend_headers",
            "-mpegts_start_pid", "256", "-mpegts_pmt_start_pid", "4096",
            "-flush_packets", "1", "-f", "mpegts", "pipe:1");
        return info;
    }

    internal static ProcessStartInfo ExtractSubtitle(string ffmpeg, LiveSubtitleInput subtitle)
    {
        var info = Common(ffmpeg);
        Add(info, "-threads", "1", "-protocol_whitelist", "file");
        if (subtitle.SidecarFormat is { } format)
        {
            Add(info, "-f", format);
        }
        else
        {
            Add(info, "-format_whitelist", AllowedInputFormats);
        }

        var map = subtitle.SidecarFormat is null ? FormattableString.Invariant($"0:{subtitle.Index}") : "0:s:0";
        Add(info, "-i", subtitle.FilePath, "-map", map, "-c:s", "srt", "-f", "srt", "pipe:1");
        return info;
    }

    internal static ProcessStartInfo FragmentedMp4(string ffmpeg)
    {
        var info = Common(ffmpeg);
        info.RedirectStandardInput = true;
        // Delay writing moov until the ADTS filter supplies AAC decoder configuration.
        Add(info, "-probesize", "524288", "-analyzeduration", "1000000", "-f", "mpegts", "-i", "pipe:0",
            "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", "-tag:v", "avc3", "-bsf:a", "aac_adtstoasc",
            "-movflags", "+empty_moov+delay_moov+default_base_moof+frag_keyframe+skip_trailer+negative_cts_offsets",
            "-f", "mp4", "pipe:1");
        return info;
    }

    internal static ProcessStartInfo Probe(string ffmpeg, HardwareAcceleration acceleration, string renderDevice)
    {
        var info = Common(ffmpeg);
        AddHardwareDevice(info, acceleration, renderDevice);
        Add(info, "-f", "lavfi", "-i", "testsrc2=s=320x180:r=30", "-frames:v", "3");
        var filters = new List<string>();
        AddHardwareFilters(filters, acceleration);
        Add(info, "-vf", string.Join(',', filters));
        AddVideoEncoder(info, acceleration, new NativeTvOptions());
        Add(info, "-f", "null", "-");
        return info;
    }

    private static ProcessStartInfo Common(string ffmpeg)
    {
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        Add(info, "-nostdin", "-hide_banner", "-loglevel", "error", "-filter_threads", "2");
        return info;
    }

    private static void AddHardwareDevice(ProcessStartInfo info, HardwareAcceleration acceleration, string renderDevice)
    {
        switch (acceleration)
        {
            case HardwareAcceleration.Vaapi:
                Add(info, "-init_hw_device", $"vaapi=pseudotv:{renderDevice}", "-filter_hw_device", "pseudotv");
                break;
            case HardwareAcceleration.QuickSync:
                Add(info, "-init_hw_device", $"vaapi=va:{renderDevice}", "-init_hw_device", "qsv=pseudotv@va",
                    "-filter_hw_device", "pseudotv");
                break;
        }
    }

    private static void AddWatermarkFilters(List<string> filters, int channelNumber, StationWatermark watermark,
        int width, int height)
    {
        const int padding = 2;
        const int badgeHeight = StationDigits.Height + (2 * padding);
        var digits = channelNumber.ToString(CultureInfo.InvariantCulture);
        var badgeWidth = StationDigits.Width(digits.Length) + (2 * padding);
        var margin = Math.Max(4, Math.Min(width, height) / 50);
        var desiredHeight = height * watermark.SizePercent / 100;
        var scale = Math.Clamp((desiredHeight + (badgeHeight / 2)) / badgeHeight, 1, (width - (2 * margin)) / badgeWidth);
        var x = watermark.Position is WatermarkPosition.TopRight or WatermarkPosition.BottomRight
            ? width - (badgeWidth * scale) - margin
            : margin;
        var y = watermark.Position is WatermarkPosition.BottomLeft or WatermarkPosition.BottomRight
            ? height - (badgeHeight * scale) - margin
            : margin;
        var opacity = watermark.OpacityPercent / 100d;
        filters.Add(FormattableString.Invariant(
            $"drawbox=x={x}:y={y}:w={badgeWidth * scale}:h={badgeHeight * scale}:color=black@{opacity * 0.6:0.00}:t=fill"));
        foreach (var stroke in StationDigits.Draw(digits, x + (padding * scale), y + (padding * scale), scale))
        {
            filters.Add(FormattableString.Invariant(
                $"drawbox=x={stroke.X}:y={stroke.Y}:w={stroke.Width}:h={stroke.Height}:color=white@{opacity:0.00}:t=fill"));
        }
    }

    private static string GraphicFilter(List<string> filters, string video, int graphicIndex, GraphicWatermark settings,
        NativeTvOptions profile, HardwareAcceleration acceleration, string? subtitleFilter)
    {
        var marginX = profile.Width * settings.HorizontalMarginPercent / 100;
        var marginY = profile.Height * settings.VerticalMarginPercent / 100;
        var center = settings.Position == GraphicWatermarkPosition.Center;
        var maximumWidth = center ? profile.Width : profile.Width - 2 * marginX;
        var maximumHeight = Math.Min(profile.Height * settings.SizePercent / 100, center ? profile.Height : profile.Height - 2 * marginY);
        var x = center ? "(W-w)/2" : settings.Position is GraphicWatermarkPosition.TopRight or GraphicWatermarkPosition.BottomRight
            ? FormattableString.Invariant($"W-w-{marginX}") : marginX.ToString(CultureInfo.InvariantCulture);
        var y = center ? "(H-h)/2" : settings.Position is GraphicWatermarkPosition.BottomLeft or GraphicWatermarkPosition.BottomRight
            ? FormattableString.Invariant($"H-h-{marginY}") : marginY.ToString(CultureInfo.InvariantCulture);
        var output = new List<string>();
        if (subtitleFilter is not null)
        {
            output.Add(subtitleFilter);
        }

        AddHardwareFilters(output, acceleration);
        return FormattableString.Invariant(
            $"[{video}]{string.Join(',', filters)}[station_base];[{graphicIndex}:v:0]scale={maximumWidth}:{maximumHeight}:force_original_aspect_ratio=decrease,setsar=1,format=rgba,colorchannelmixer=aa={settings.OpacityPercent / 100d:0.00}[station_logo];[station_base][station_logo]overlay=x={x}:y={y}:format=yuv420:eof_action=repeat,{string.Join(',', output)}[station_video]");
    }

    private static void AddHardwareFilters(List<string> filters, HardwareAcceleration acceleration)
    {
        filters.Add(acceleration is HardwareAcceleration.Vaapi or HardwareAcceleration.QuickSync ? "format=nv12" : "format=yuv420p");
        if (acceleration is HardwareAcceleration.Vaapi)
        {
            filters.Add("hwupload");
        }
        else if (acceleration is HardwareAcceleration.QuickSync)
        {
            filters.Add("hwupload=extra_hw_frames=32");
        }
    }

    private static void AddVideoEncoder(ProcessStartInfo info, HardwareAcceleration acceleration, NativeTvOptions profile)
    {
        var encoder = acceleration switch
        {
            HardwareAcceleration.Vaapi => "h264_vaapi",
            HardwareAcceleration.QuickSync => "h264_qsv",
            HardwareAcceleration.Nvenc => "h264_nvenc",
            HardwareAcceleration.Amf => "h264_amf",
            _ => "libx264"
        };
        Add(info, "-c:v", encoder, "-g", profile.FramesPerSecond.ToString(CultureInfo.InvariantCulture), "-bf", "0", "-threads:v", "2",
            "-b:v", Kbps(profile.VideoBitrateKbps), "-maxrate", Kbps(profile.VideoBitrateKbps),
            "-bufsize", Kbps(profile.VideoBitrateKbps * 2));
        if (acceleration == HardwareAcceleration.Software)
        {
            Add(info, "-preset", "veryfast", "-tune", "zerolatency", "-x264-params", "scenecut=0:open-gop=0:repeat-headers=1");
        }
    }

    private static void Add(ProcessStartInfo info, params string[] arguments)
    {
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
    }

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000000", CultureInfo.InvariantCulture);

    private static string Kbps(int value) => value.ToString(CultureInfo.InvariantCulture) + "k";
}

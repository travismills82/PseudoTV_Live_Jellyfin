using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.PseudoTV.LiveTv;
using Jellyfin.Plugin.PseudoTV.Streaming;
using PseudoTV.Core;

var ffmpeg = Environment.GetEnvironmentVariable("PSEUDOTV_FFMPEG") ?? "/usr/lib/jellyfin-ffmpeg/ffmpeg";
var ffprobe = Environment.GetEnvironmentVariable("PSEUDOTV_FFPROBE") ?? "/usr/lib/jellyfin-ffmpeg/ffprobe";
var fixture = Directory.CreateTempSubdirectory("pseudotv-streaming-");
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

try
{
    var ramp = Path.Combine(fixture.FullName, "time ramp.mp4");
    var episode = Path.Combine(fixture.FullName, "episode.mkv");
    var filler = Path.Combine(fixture.FullName, "filler.mp4");
    var transport = Path.Combine(fixture.FullName, "broadcast.ts");
    var logo = Path.Combine(fixture.FullName, "station-logo.png");
    await Run(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "nullsrc=s=480x270:r=30",
        "-f", "lavfi", "-i", "sine=f=440:r=44100", "-vf", "geq=lum='min(220,24+22*T)':cb=128:cr=128",
        "-t", "6", "-c:v", "libx264", "-threads:v", "2", "-c:a", "aac", "-ac", "2", ramp);
    await Run(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=24",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=5.1", "-t", "4", "-c:v", "libx265",
        "-x265-params", "pools=2:frame-threads=2:log-level=error", "-c:a", "ac3", episode);
    await Run(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25",
        "-t", "2", "-c:v", "libx264", "-threads:v", "2", filler);

    await Run(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "nullsrc=s=40x30",
        "-vf", "format=rgba,geq=r=255:g=255:b=255:a='if(lt(X,W/2),255,0)'",
        "-frames:v", "1", "-c:v", "png", "-threads:v", "1", logo);
    var graphic = new GraphicOverlay(await File.ReadAllBytesAsync(logo), new GraphicWatermark
    {
        Enabled = true, Position = GraphicWatermarkPosition.BottomLeft, OpacityPercent = 100, SizePercent = 10,
        HorizontalMarginPercent = 5, VerticalMarginPercent = 5
    });

    var profile = new NativeTvOptions { Width = 640, Height = 360, VideoBitrateKbps = 1200 };
    var mode = Enum.Parse<HardwareAcceleration>(Environment.GetEnvironmentVariable("PSEUDOTV_TEST_ACCELERATION") ?? "Software", true);
    var device = Environment.GetEnvironmentVariable("PSEUDOTV_TEST_RENDER_DEVICE") ?? "/dev/dri/renderD128";
    var station = new ChannelDefinition { Number = 8, Watermark = new StationWatermark { Enabled = true, OpacityPercent = 90 } };
    var sampleDuration = TimeSpan.FromSeconds(1);
    var unmarked = FfmpegArguments.Segment(ffmpeg, null, profile, mode, device, TimeSpan.Zero, sampleDuration, TimeSpan.Zero);
    var disabled = FfmpegArguments.Segment(ffmpeg, null, profile, mode, device, TimeSpan.Zero, sampleDuration, TimeSpan.Zero,
        station with { Watermark = station.Watermark with { Enabled = false } });
    Check(unmarked.ArgumentList.SequenceEqual(disabled.ArgumentList), "disabled watermark preserves output arguments");
    foreach (var hardware in new[] { HardwareAcceleration.Vaapi, HardwareAcceleration.QuickSync })
    {
        var hardwareArgs = FfmpegArguments.Segment(ffmpeg, null, profile, hardware, device, TimeSpan.Zero,
            sampleDuration, TimeSpan.Zero, station).ArgumentList;
        var graph = hardwareArgs[hardwareArgs.IndexOf("-vf") + 1];
        Check(graph.Contains("fps=30,drawbox", StringComparison.Ordinal)
            && graph.LastIndexOf("drawbox", StringComparison.Ordinal) < graph.IndexOf("format=nv12,hwupload", StringComparison.Ordinal),
            $"{hardware} scales and normalizes frame rate before drawing and uploads after drawing");
    }

    if (mode != HardwareAcceleration.Software)
    {
        await Execute(FfmpegArguments.Probe(ffmpeg, mode, device));
    }

    const string caption = "1\n00:00:02,000 --> 00:00:03,900\nProgramme caption\n\n";
    var segmentCaptions = LiveSubtitleCues.Read(caption).ForSegment(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2));
    using var subtitleFiles = new LiveSubtitleFiles(fixture.FullName);
    using var rendered = subtitleFiles.Create(segmentCaptions!) ?? throw new InvalidOperationException("Caption fixture was refused.");
    var overlapped = graphic with { Settings = graphic.Settings with { SizePercent = 40 } };
    var overlayArguments = FfmpegArguments.Segment(ffmpeg, null, profile, mode, device,
        TimeSpan.Zero, sampleDuration, TimeSpan.Zero, station, overlapped, rendered).ArgumentList;
    var overlayGraph = overlayArguments[overlayArguments.IndexOf("-filter_complex") + 1];
    Check(overlayGraph.IndexOf("overlay=", StringComparison.Ordinal) < overlayGraph.IndexOf("subtitles=", StringComparison.Ordinal)
        && overlayGraph.IndexOf("subtitles=", StringComparison.Ordinal) < overlayGraph.LastIndexOf("format=", StringComparison.Ordinal),
        "captions render above graphics before output pixel conversion and hardware upload");
    var continuity = new MpegTsContinuity();
    var position = TimeSpan.FromSeconds(1);
    var stopwatch = Stopwatch.StartNew();
    await using (var output = File.Create(transport))
    {
        await AppendSegment(new VideoInput(ramp, true, true), seekSeconds: 3, seconds: 2, captions: rendered);
        await AppendSegment(new VideoInput(episode, true, true), seekSeconds: 1, seconds: 2);
        await AppendSegment(new VideoInput(filler, true, false), seekSeconds: 0.5, seconds: 1, includeGraphic: false);
        await AppendSegment(null, seekSeconds: 0, seconds: 1);

        async Task AppendSegment(VideoInput? input, double seekSeconds, double seconds, bool includeGraphic = true,
            LiveSubtitleFiles.RenderFile? captions = null)
        {
            var duration = TimeSpan.FromSeconds(seconds);
            var arguments = FfmpegArguments.Segment(ffmpeg, input, profile, mode, device,
                TimeSpan.FromSeconds(seekSeconds), duration, position, station, includeGraphic ? graphic : null, captions);
            var bytes = await Execute(arguments, includeGraphic ? logo : null);
            Check(bytes.Length > 0 && bytes.Length % MpegTsContinuity.PacketSize == 0, "MPEG-TS packet alignment");
            var pcr = continuity.Normalize(bytes, position);
            Check(pcr >= position + duration - TimeSpan.FromMilliseconds(200), $"PCR range for segment at {position}");
            await output.WriteAsync(bytes, timeout.Token);
            position += duration;
        }
    }

    using var probe = JsonDocument.Parse(await Run(ffprobe, "-v", "error", "-show_streams", "-show_packets", "-of", "json", transport));
    var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
    Check(streams.Length == 2, "one video and one audio track");
    Check(streams[0].GetProperty("codec_name").GetString() == "h264"
        && streams[0].GetProperty("width").GetInt32() == 640
        && streams[0].GetProperty("height").GetInt32() == 360
        && streams[0].GetProperty("r_frame_rate").GetString() == "30/1", "normalized video profile");
    Check(streams[1].GetProperty("codec_name").GetString() == "aac"
        && streams[1].GetProperty("channels").GetInt32() == 2
        && streams[1].GetProperty("sample_rate").GetString() == "48000", "normalized AAC audio profile");

    var timestamps = new Dictionary<int, List<double>>();
    foreach (var packet in probe.RootElement.GetProperty("packets").EnumerateArray())
    {
        var stream = packet.GetProperty("stream_index").GetInt32();
        if (!timestamps.TryGetValue(stream, out var values))
        {
            values = [];
            timestamps.Add(stream, values);
        }

        values.Add(double.Parse(packet.GetProperty("dts_time").GetString()!, CultureInfo.InvariantCulture));
    }

    foreach (var (stream, values) in timestamps)
    {
        var maximumGap = values.Zip(values.Skip(1), (left, right) => right - left).Max();
        Check(values.Zip(values.Skip(1), (left, right) => right - left).All(gap => gap >= -0.001), $"monotonic DTS for track {stream}");
        Check(maximumGap < 0.13 && values.Last() - values.First() >= 5.8, $"continuous DTS for track {stream}");
        Console.WriteLine($"Track {stream}: {values.Count} packets, max DTS gap {maximumGap * 1000:F1} ms");
    }

    var firstFrame = await Run(ffmpeg, "-v", "error", "-i", transport, "-vf", "format=gray", "-an", "-frames:v", "1", "-f", "rawvideo", "pipe:1");
    Check(firstFrame.Length == profile.Width * profile.Height, "seek fixture first frame decoded");
    var average = firstFrame.Average(value => (double)value);
    Check(average is > 71 and < 100, $"mid-programme seek fixture luma ({average:F1})");
    await Run(ffmpeg, "-v", "error", "-xerror", "-i", transport, "-f", "null", "-");
    Console.WriteLine($"PASS {mode}: H.264→HEVC→H.264→slate, 6 s transport decoded in {stopwatch.Elapsed.TotalSeconds:F2} s elapsed.");

    var fragmented = await Execute(FfmpegArguments.FragmentedMp4(ffmpeg), transport);
    using var input = new MemoryStream(fragmented);
    var reader = new FragmentedMp4(input);
    var reconstructed = Path.Combine(fixture.FullName, "hls-window.mp4");
    double measuredDuration = 0;
    double previousStart = -1;
    var fragments = 0;
    await using (var hls = File.Create(reconstructed))
    {
        var initialization = await reader.ReadInitializationAsync(timeout.Token);
        await hls.WriteAsync(initialization, timeout.Token);
        var initFile = Path.Combine(fixture.FullName, "hls-init.mp4");
        await File.WriteAllBytesAsync(initFile, initialization, timeout.Token);
        using var initProbe = JsonDocument.Parse(await Run(ffprobe, "-v", "error", "-select_streams", "a:0",
            "-show_entries", "stream=profile,extradata_size", "-of", "json", initFile));
        var aac = initProbe.RootElement.GetProperty("streams")[0];
        Check(aac.TryGetProperty("extradata_size", out var decoderConfiguration) && decoderConfiguration.GetInt32() >= 2,
            $"HLS initialization contains the AAC decoder configuration ({aac})");
        Check(reader.VideoCodec.StartsWith("avc3.", StringComparison.Ordinal) && reader.VideoCodec.Length == 11,
            "HLS advertises the AVC codec parameters from the initialization data");
        while (input.Position < input.Length)
        {
            var next = await reader.ReadFragmentAsync(timeout.Token);
            Check(next.Start > previousStart, "HLS fragment decode start moves forward");
            previousStart = next.Start;
            measuredDuration += next.Duration;
            fragments++;
            await hls.WriteAsync(next.Bytes, timeout.Token);
        }
    }

    Check(fragments >= 5 && measuredDuration is > 5.8 and < 6.2, "HLS fragment timing matches the normalized programme timeline");
    await Run(ffmpeg, "-v", "error", "-xerror", "-i", reconstructed, "-f", "null", "-");
    Console.WriteLine($"PASS {mode}: {fragments} HLS fragments stream-copied and decoded across transitions ({measuredDuration:F2}s).");

    foreach (var path in new[] { transport, reconstructed })
    {
        const int cropWidth = 12;
        const int cropHeight = 8;
        const int cropFrame = cropWidth * cropHeight;
        // Read a crop from every frame so the observation does not depend on container seeking.
        var pixels = await Run(ffmpeg, "-v", "error", "-i", path, "-vf", "crop=12:8:614:10,format=gray",
            "-an", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1");
        foreach (var frame in new[] { 15, 75, 135, 165 })
        {
            var start = frame * cropFrame;
            Check(pixels.Length >= start + cropFrame, $"watermark fixture frame {frame} decoded");
            var stroke = pixels[start + cropWidth + 6];
            var badgeBackground = pixels[start + (4 * cropWidth) + 6];
            Check(stroke > 198 && stroke - badgeBackground > 80,
                $"channel number appears in the top-right on {Path.GetFileName(path)} at frame {frame} ({stroke}/{badgeBackground})");
        }
    }

    Console.WriteLine($"PASS {mode}: Station badge decoded on programme, episode, filler and slate in MPEG-TS and fMP4.");
    foreach (var path in new[] { transport, reconstructed })
    {
        const int width = 48;
        const int height = 8;
        var pixels = await Run(ffmpeg, "-v", "error", "-i", path, "-vf", "crop=48:8:32:312,format=gray",
            "-an", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1");
        foreach (var frame in new[] { 15, 75, 165 })
        {
            var start = frame * width * height;
            Check(pixels.Length >= start + width * height, $"graphic fixture frame {frame} decoded");
            var opaque = pixels[start + 10];
            var alpha = pixels[start + 40];
            Check(opaque > 235 && (frame == 75 || opaque - alpha > 65),
                $"graphic pixels and transparency on {Path.GetFileName(path)} at frame {frame} ({opaque}/{alpha})");
        }

        var fillerPixel = pixels[(135 * width * height) + 10];
        Check(fillerPixel < 230, $"no graphic on omitted filler frame ({fillerPixel})");
    }

    Console.WriteLine($"PASS {mode}: Transparent graphic appeared on both programme codecs and slate, with no graphic on filler, in MPEG-TS and fMP4.");

    foreach (var path in new[] { transport, reconstructed })
    {
        const int captionFrame = 320 * 76;
        var pixels = await Run(ffmpeg, "-v", "error", "-i", path, "-vf", "crop=320:76:160:280,format=gray",
            "-an", "-frames:v", "46", "-f", "rawvideo", "pipe:1");
        Check(pixels.Length >= 46 * captionFrame, $"caption fixture frames decoded for {Path.GetFileName(path)}");
        var visible = pixels.AsSpan(10 * captionFrame, captionFrame).ToArray().Count(value => value > 185);
        var clear = pixels.AsSpan(45 * captionFrame, captionFrame).ToArray().Count(value => value > 185);
        Check(visible > 10 && clear == 0, $"clipped caption visible then cleared ({visible}/{clear})");
    }

    Console.WriteLine($"PASS {mode}: Timed text captions rebased, rendered and cleared in MPEG-TS and fMP4.");
}
finally
{
    fixture.Delete(true);
}

Task<byte[]> Run(string executable, params string[] args)
{
    var startInfo = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
    foreach (var arg in args)
    {
        startInfo.ArgumentList.Add(arg);
    }

    return Execute(startInfo);
}

async Task<byte[]> Execute(ProcessStartInfo startInfo, string? inputPath = null)
{
    using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start a fixture command.");
    using var cancel = timeout.Token.Register(() =>
    {
        if (!process.HasExited)
        {
            process.Kill(true);
        }
    });
    await using var output = new MemoryStream();
    var readError = process.StandardError.ReadToEndAsync(timeout.Token);
    await Task.WhenAll(
        process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token),
        process.WaitForExitAsync(timeout.Token),
        readError,
        inputPath is null ? Task.CompletedTask : FeedInput(process, inputPath));
    var error = await readError;
    Check(process.ExitCode == 0, $"{Path.GetFileName(startInfo.FileName)} exited {process.ExitCode}: {error}");
    return output.ToArray();
}

async Task FeedInput(Process process, string path)
{
    await using var source = File.OpenRead(path);
    await using var destination = process.StandardInput.BaseStream;
    try
    {
        await source.CopyToAsync(destination, timeout.Token);
    }
    catch (IOException)
    {
        // The main runner reports FFmpeg's stderr and exit code if the input closes early.
    }
}

static void Check(bool condition, string evidence)
{
    if (!condition)
    {
        throw new InvalidOperationException("FAIL " + evidence);
    }
}

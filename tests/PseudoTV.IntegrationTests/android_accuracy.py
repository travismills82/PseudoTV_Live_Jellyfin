"""Measure stock Android playout on a USB-connected, isolated synthetic fixture."""

import argparse
import array
import hashlib
import json
import math
import os
import re
import signal
import struct
import subprocess
import sys
import time
from collections import Counter
from pathlib import Path
from zipfile import ZipFile

from PIL import Image

from accuracy_markers import (
    CELLS, CENTER_Y, CELL_WIDTH, FRAME_SIZE, HEIGHT, START_X, WIDTH, decode,
)
from accuracy_probe import distribution, schedule
from smoke import api, root


def adb(*args):
    return subprocess.check_output(["adb", "-d", *args], timeout=12)


def take_screen():
    before = time.time()
    data = adb("exec-out", "screencap")
    after = time.time()
    width, height, fmt = struct.unpack_from("<III", data)
    assert fmt in (1, 2), "Require a 32-bit Android screen capture"
    size = width * height * 4
    assert len(data) in (size + 12, size + 16)
    return Image.frombytes("RGBA", (width, height), data[-size:]), (before + after) / 2, after - before


def identify(screen):
    """Locate the centered 16:9 marked video in a stock portrait playback screen."""
    width, height = screen.size
    assert height > width, "Run the timing matrix with portrait orientation"
    gray = screen.convert("L").resize((WIDTH, round(HEIGHT * 16 * height / (9 * width))))
    plane = gray.load()
    # A source marker occupies a solid band. A single accidental match is
    # insufficient when a non-playing screen happens to have white labels.
    prefer = round(gray.height / 2 + (CENTER_Y - .5) * HEIGHT)
    matches = Counter()
    locations = {}
    cells = [round(WIDTH * (START_X + CELL_WIDTH * (i + .5))) for i in range(CELLS)]
    for y in range(max(0, prefer - 65), min(gray.height, prefer + 66)):
        if any(70 < plane[x, y] < 185 for x in cells):
            continue
        row = bytes(plane[x, y] for x in range(WIDTH))
        marker = decode(row * HEIGHT)
        if marker is not None:
            matches[marker] += 1
            locations.setdefault(marker, []).append(y)
    if not matches:
        return None
    marker, count = matches.most_common(1)[0]
    if count < 8:
        return None
    center = (min(locations[marker]) + max(locations[marker])) / 2
    return marker, (center - HEIGHT * CENTER_Y) / gray.height


def stream_metadata(ffprobe, file):
    return json.loads(subprocess.check_output(
        [ffprobe, "-v", "error", "-show_streams", "-of", "json", str(file)], timeout=15
    ))["streams"]


def extract_markers(ffmpeg, ffprobe, file, relative_top, video):
    width, height = video["width"], video["height"]
    box_height = round(width * 9 / 16)
    top = max(0, min(height - box_height, round(height * relative_top)))
    filter_ = f"crop={width}:{box_height}:0:{top},scale={WIDTH}:{HEIGHT},format=gray,setpts=N/TB"
    stamps = json.loads(subprocess.check_output(
        [ffprobe, "-v", "error", "-select_streams", "v:0", "-show_frames",
         "-show_entries", "frame=best_effort_timestamp_time", "-of", "json", str(file)], timeout=15
    ))["frames"]
    pixels = subprocess.check_output(
        [ffmpeg, "-nostdin", "-v", "error", "-threads", "2", "-i", str(file), "-an",
         "-vf", filter_, "-fps_mode", "passthrough", "-threads:v", "1", "-f", "rawvideo", "pipe:1"], timeout=30
    )
    assert len(stamps) * FRAME_SIZE == len(pixels), "Frame timeline and decoder frame count differ"
    observations = []
    for index, frame in enumerate(stamps):
        offset = index * FRAME_SIZE
        raw = pixels[offset:offset + FRAME_SIZE]
        active_marker = decode(raw)
        if active_marker is not None:
            flash = raw[round(HEIGHT * .61) * WIDTH + WIDTH // 2] >= 185
            observations.append((float(frame["best_effort_timestamp_time"]), active_marker, flash))
    return observations


def tone_starts(ffmpeg, file):
    rate = 8000
    samples = array.array("h")
    samples.frombytes(subprocess.check_output(
        [ffmpeg, "-nostdin", "-v", "error", "-copyts", "-i", str(file), "-map", "0:a:0", "-vn",
         "-af", "aresample=8000:async=1:first_pts=0", "-ac", "1", "-f", "s16le", "pipe:1"], timeout=20
    ))
    if sys.byteorder != "little":
        samples.byteswap()
    window = 80
    # These exact integral bins distinguish fixture tones from UI clicks and
    # recover low-level playback on a phone with its media volume turned down.
    bins = [
        [(math.cos(2 * math.pi * frequency * t / rate), math.sin(2 * math.pi * frequency * t / rate))
         for t in range(window)]
        for frequency in (800, 1000, 1200, 1400)
    ]
    starts = []
    last = False
    for i in range(0, len(samples) - window, window):
        segment = samples[i:i + window]
        energy = sum(value * value for value in segment)
        active = False
        if energy >= window * 12 ** 2:
            for weights in bins:
                real = sum(value * real for value, (real, _) in zip(segment, weights))
                imaginary = sum(value * imaginary for value, (_, imaginary) in zip(segment, weights))
                if 2 * (real * real + imaginary * imaginary) > .45 * window * energy:
                    active = True
                    break
        if active and not last:
            starts.append(i / rate)
        last = active
    return starts


def verify_device_fixture(package):
    port = int(sys.argv[2])
    assert 10240 <= port <= 65535 and port not in (18096, 18496), "Select a separate isolated instance"
    pid = (root / "server.pid").read_text().strip()
    args = (Path("/proc") / pid / "cmdline").read_bytes().split(b"\0")
    assert os.fsencode(f"--datadir={root / 'data'}") in args, "Server does not own the fixture directory"
    diagnostic = api("PseudoTV/Diagnostics")
    assert diagnostic["BroadcastEnabled"], "Enable only the isolated PseudoTV fixture"
    version = diagnostic["PluginVersion"]
    directory = root / "data/plugins" / f"PseudoTV Live for Jellyfin_{version}"
    with ZipFile(package) as bundle:
        for name in ("Jellyfin.Plugin.PseudoTV.dll", "PseudoTV.Core.dll"):
            assert bundle.read(name) == (directory / name).read_bytes(), f"Installed {name} differs from the tested ZIP"
    assert f"tcp:{sys.argv[2]} tcp:{sys.argv[2]}" in adb("reverse", "--list").decode(), "Set the isolated USB reverse first"
    android = adb("shell", "dumpsys", "window").decode()
    assert re.search(r"mCurrentFocus=.*org\.jellyfin\.mobile/", android), "Open the official Jellyfin app"
    version = re.search(r"versionName=(\S+)", adb("shell", "dumpsys", "package", "org.jellyfin.mobile").decode())
    assert version, "Cannot verify the Android app version"
    pages = adb("exec-out", "uiautomator", "dump", "/dev/tty").decode()
    assert ("Channels" in pages and "Accuracy" in pages), "Open the synthetic Accuracy channel grid"
    return version[1], diagnostic["PluginVersion"]


def measure(index, channel, point, scrcpy, ffmpeg, ffprobe, directory, hold):
    file = directory / f"attempt-{index:02d}.mkv"
    known = schedule(channel["configured"], clips)
    console = root / "log/console.log"
    log_position = console.stat().st_size
    tapped = False
    with (directory / f"attempt-{index:02d}.capture.log").open("xb") as log:
        process = subprocess.Popen([
            scrcpy, "--select-usb", "--no-control", "--no-playback", "--require-audio",
            "--audio-codec=flac", "--video-bit-rate=2M", "--max-size=900", "--max-fps=30",
            f"--record={file}"
        ], stdout=log, stderr=subprocess.STDOUT)
        try:
            limit = time.monotonic() + 10
            while not file.exists() and process.poll() is None and time.monotonic() < limit:
                time.sleep(.1)
            assert file.exists() and process.poll() is None, "Mirrored screen and audio capture failed to start"
            sent = time.time()
            adb("shell", "input", "tap", str(point[0]), str(point[1]))
            tapped = True
            completed = time.time()
            tune = (sent + completed) / 2
            # Capture times bracket the observed picture. Its source clock
            # aligns the host-side observation with device audio/video PTS.
            observation = None
            deadline = time.monotonic() + 22
            while time.monotonic() < deadline:
                screen, at, interval = take_screen()
                found = identify(screen)
                if found is not None:
                    observation = found, at, interval
                    if index in (1, 11, 21):
                        screen.save(directory / f"attempt-{index:02d}.png")
                    break
            assert observation is not None, "No physical playback marker within 22 seconds"
            time.sleep(hold)
        finally:
            if process.poll() is None:
                process.send_signal(signal.SIGINT)
                process.wait(timeout=15)
            if tapped:
                adb("shell", "input", "keyevent", "4")
    with console.open("rb") as log_file:
        log_file.seek(log_position)
        identifier = channel["configured"].replace("-", "")
        assert f"Streaming Channel pseudotv-{identifier}".encode() in log_file.read(512 * 1024), "Server did not open the selected channel"
    streams = stream_metadata(ffprobe, file)
    video = next(stream for stream in streams if stream["codec_type"] == "video")
    (displayed, top), observed, interval = observation
    markers = extract_markers(ffmpeg, ffprobe, file, top, video)
    assert markers, "No video marker in mirrored recording"
    first, first_marker, _ = markers[0]
    # Source clocks repeat per programme. Match the screenshot near the
    # recording's tail consistent with the measured hold.
    end = markers[-1][0]
    anchor = min((row for row in markers if row[1][0] == displayed[0]),
                 key=lambda row: (abs(row[1][1] - displayed[1]), abs(row[0] - (end - hold))))
    assert abs(anchor[1][1] - displayed[1]) <= .11, "Screen sample did not align with recorded frames"
    host_clock = observed - anchor[0]
    first_video = host_clock + first
    tones = tone_starts(ffmpeg, file)
    audible = [tone for tone in tones if tone >= first - .6]
    assert audible, "No fixture audio tone was captured after tune"
    flashes = [row[0] for before, row in zip(markers, markers[1:]) if row[2] and not before[2]]
    sync = [nearest - flash for flash in flashes if audible
            and abs((nearest := min(audible, key=lambda tone: abs(tone - flash))) - flash) < .45]

    def slot_at(moment):
        return next((slot for slot in known if slot["start"] <= moment < slot["end"]), None)

    around_tune = slot_at(tune)
    around_display = slot_at(first_video)
    # Select the occurrence nearest the tune, including a first frame that
    # arrived across an actual source boundary. Keep both clip IDs as evidence.
    source_times = [
        slot["start"] + first_marker[1] - slot["offset"] for slot in known
        if slot["media"] == first_marker[0]
        and slot["offset"] - .11 <= first_marker[1] < slot["offset"] + slot["end"] - slot["start"] + .11
    ]
    source_time = min(source_times, key=lambda value: abs(value - tune)) if source_times else None
    startup_error = source_time - tune if source_time is not None else None
    live_error = source_time - first_video if source_time is not None else None
    transitions = [later[0] - earlier[0] for earlier, later in zip(markers, markers[1:])
                   if earlier[1][0] != later[1][0] or earlier[1][1] - later[1][1] > .5]
    return {
        "attempt": index, "channel": channel["number"], "status": "PASS",
        "first_decoded_frame_seconds": first_video - tune,
        "first_audible_marker_seconds": host_clock + audible[0] - tune if audible else None,
        "host_anchor_uncertainty_seconds": interval / 2 + (completed - sent) / 2 + .050,
        "first_clip": first_marker[0], "first_clip_position_seconds": first_marker[1],
        "expected_clip_at_tap": around_tune["media"] if around_tune else None,
        "expected_clip_position_at_tap_seconds": (tune - around_tune["start"] + around_tune["offset"])
            if around_tune else None,
        "position_delta_from_tap_seconds": startup_error,
        "expected_clip_at_display": around_display["media"] if around_display else None,
        "position_delta_from_live_at_display_seconds": live_error,
        "audible_minus_visual_flash_seconds": sync, "transition_gaps_seconds": transitions,
        "displayed_clip_ids": sorted({row[1][0] for row in markers}),
    }


def run(options):
    global clips
    fixture = json.loads((root / "accuracy-channels.json").read_text())
    clips = fixture["clips"]
    directions = [tuple(map(int, point.split(","))) for point in options.coordinates]
    channels = fixture["channels"]
    assert len(directions) == len(channels)
    app_version, plugin_version = verify_device_fixture(options.package)
    os.umask(0o077)
    output = Path(options.output)
    output.mkdir(parents=True)
    logs = output / "attempts.jsonl"
    results = []
    for trial in range(options.attempts):
        index = trial % len(channels)
        time.sleep(.25 + (trial * .372 % 1.4))
        try:
            result = measure(trial + 1, channels[index], directions[index], options.scrcpy,
                             options.ffmpeg, options.ffprobe, output, 25 if trial < 3 and options.long else 2.5)
        except (AssertionError, subprocess.SubprocessError, ValueError, StopIteration) as exc:
            result = {"attempt": trial + 1, "channel": channels[index]["number"], "status": "FAIL",
                      "reason": str(exc)[:200]}
        results.append(result)
        with logs.open("a") as evidence:
            evidence.write(json.dumps(result) + "\n")
        print(f"Android attempt {result['attempt']:02d} on channel {result['channel']}: {result['status']}", flush=True)

    passed = [row for row in results if row["status"] == "PASS"]
    report = {
        "application": app_version, "plugin": plugin_version, "attempts": len(results), "passed": len(passed),
        "package_sha256": hashlib.sha256(options.package.read_bytes()).hexdigest(),
    }
    for key in ("first_decoded_frame_seconds", "first_audible_marker_seconds",
                "host_anchor_uncertainty_seconds", "position_delta_from_tap_seconds", "position_delta_from_live_at_display_seconds"):
        report[key] = distribution([1000 * abs(row[key]) for row in passed if row[key] is not None])
    for key in ("audible_minus_visual_flash_seconds", "transition_gaps_seconds"):
        report[key] = distribution([1000 * abs(value) for row in passed for value in row[key]])
    (output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report, indent=2))
    if len(passed) != len(results):
        raise SystemExit(1)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root")
    parser.add_argument("port")
    parser.add_argument("scrcpy")
    parser.add_argument("ffmpeg")
    parser.add_argument("ffprobe")
    parser.add_argument("output")
    parser.add_argument("coordinates", nargs=3, help="ADB positions x,y of the three synthetic Play buttons")
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--attempts", type=int, default=30, choices=range(1, 61))
    parser.add_argument("--long", action="store_true", help="Capture the initial three trials across programme changes")
    run(parser.parse_args())

"""Measure source position, decoding latency and transitions through native MPEG-TS."""

from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import hashlib
import json
import math
from pathlib import Path
import re
import statistics
import subprocess
import sys
import time
from urllib.parse import urlencode
from zipfile import ZipFile

from accuracy_markers import CLOCK_HZ, FRAME_SIZE, HEIGHT, WIDTH, decode
from smoke import api, request, root


VIDEO_LOG = re.compile(r"Parsed_showinfo_\d+.*?n:\s*(\d+).*?pts_time:\s*([-+.\deE]+)")
AUDIO_LOG = re.compile(r"Parsed_ashowinfo_\d+.*?n:\s*0\b")
PULSE_LOG = re.compile(r"silence_end:\s*([-+.\deE]+)")


def capture(ffmpeg, channel, capture_seconds):
    offered_at = time.monotonic()
    playback = api(f"Items/{channel}/PlaybackInfo")
    offer = next(source for source in playback["MediaSources"] if source.get("OpenToken"))
    live = api("LiveStreams/Open", "POST", {"OpenToken": offer["OpenToken"], "ItemId": channel})
    live_id = live["MediaSource"]["LiveStreamId"]
    path = f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})
    try:
        args = [
            ffmpeg, "-nostdin", "-hide_banner", "-nostats", "-loglevel", "info",
            "-f", "mpegts", "-probesize", "32768", "-analyzeduration", "120000", "-threads", "2",
            "-i", "pipe:0", "-filter_complex_threads", "1", "-filter_complex",
            f"[0:v:0]scale={WIDTH}:{HEIGHT},format=gray,showinfo[v];"
            "[0:a:0]ashowinfo,silencedetect=n=-32dB:d=0.15[a]",
            "-map", "[v]", "-fps_mode", "passthrough", "-c:v", "rawvideo", "-threads:v", "1",
            "-f", "rawvideo", "pipe:1", "-map", "[a]", "-f", "null", "-",
        ]
        with subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as process:
            with ThreadPoolExecutor(max_workers=2) as readers:
                def frames():
                    result = []
                    while frame := process.stdout.read(FRAME_SIZE):
                        result.append(decode(frame))
                    return result

                def timeline():
                    video, pulses = {}, []
                    first_audio = None
                    for raw in process.stderr:
                        line = raw.decode(errors="replace")
                        received = time.monotonic()
                        if match := VIDEO_LOG.search(line):
                            video[int(match[1])] = (float(match[2]), received)
                        elif first_audio is None and AUDIO_LOG.search(line):
                            first_audio = received
                        elif match := PULSE_LOG.search(line):
                            pulses.append(float(match[1]))
                    return video, first_audio, pulses

                stops = readers.submit(frames)
                timestamps = readers.submit(timeline)
                try:
                    tune_monotonic = time.monotonic()
                    tune_utc = datetime.now(timezone.utc).timestamp()
                    with request(path) as stream:
                        first = stream.read1(188 * 32)
                        if not first:
                            raise RuntimeError("The isolated stream sent no transport data")
                        first_bytes = time.monotonic()
                        process.stdin.write(first)
                        finish = first_bytes + capture_seconds
                        while time.monotonic() < finish:
                            packet = stream.read1(188 * 32)
                            if not packet:
                                raise RuntimeError("The isolated stream ended during the sample")
                            process.stdin.write(packet)
                        process.stdin.close()
                    process.wait(timeout=15)
                finally:
                    if process.poll() is None:
                        process.kill()
                        process.wait(timeout=15)
                decoded = stops.result()
                video, first_audio, pulses = timestamps.result()
        if process.returncode != 0 or not video or first_audio is None:
            raise RuntimeError("The isolated decoder did not produce both tracks")
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", status=204)
    measured_frames = [(pts, received, decoded[index]) for index, (pts, received) in video.items() if index < len(decoded)]
    return tune_utc, tune_monotonic, first_bytes, first_audio, offered_at, measured_frames, pulses


def timestamp(value):
    return datetime.fromisoformat(value).timestamp()


def seconds(value):
    hours, minutes, fraction = map(float, value.split(":"))
    return hours * 3600 + minutes * 60 + fraction


def schedule(identifier, clips):
    return [{"media": clips.get(slot["MediaId"]), "start": timestamp(slot["Start"]),
             "end": timestamp(slot["End"]), "offset": seconds(slot["MediaOffset"])}
            for slot in api(f"PseudoTV/Preview/{identifier}?hours=1")]


def measure(attempt, channel, slots, ffmpeg, capture_seconds):
    tune_utc, tune, first_bytes, first_audio, offer_request, frames, pulses = capture(
        ffmpeg, channel["native"], capture_seconds
    )
    first_video = frames[0][1]
    first_marker = next((frame for frame in frames if frame[2]), None)
    if first_marker is None:
        raise RuntimeError("The isolated decoder received no marked frames")
    (clip, source_time), initial_pts = first_marker[2], first_marker[0]
    expected = next(slot for slot in slots if slot["start"] <= tune_utc < slot["end"])
    candidates = []
    for slot in slots:
        absolute = slot["start"] - slot["offset"] + source_time
        if slot["media"] == clip and slot["start"] - 1 / CLOCK_HZ <= absolute < slot["end"] + 1 / CLOCK_HZ:
            candidates.append(absolute)
    if not candidates:
        raise RuntimeError("The source marker did not match the fixture schedule")
    actual = min(candidates, key=lambda value: abs(value - tune_utc))
    alignment, transitions = [], []
    for previous, current in zip(frames, frames[1:]):
        if previous[2] is None or current[2] is None:
            continue
        if previous[2][0] != current[2][0]:
            transitions.append({"clips": [previous[2][0], current[2][0]],
                                "video_pts_gap_ms": (current[0] - previous[0]) * 1000,
                                "video_delivery_gap_ms": (current[1] - previous[1]) * 1000})
            continue
        if math.floor(previous[2][1]) != math.floor(current[2][1]) and current[2][1] > previous[2][1]:
            # Account for the source frame's quantization above the whole second.
            nominal_video = current[0] - current[2][1] % 1
            if pulses:
                difference = min((audio - nominal_video for audio in pulses), key=abs)
                if abs(difference) < 0.45:
                    alignment.append(difference * 1000)
    return {
        "attempt": attempt, "channel": channel["number"], "tune_utc": datetime.fromtimestamp(tune_utc, timezone.utc).isoformat(),
        "switch_request_to_first_video_ms": (first_video - offer_request) * 1000,
        "transport_request_to_first_byte_ms": (first_bytes - tune) * 1000,
        "transport_request_to_first_decoded_video_ms": (first_video - tune) * 1000,
        "transport_request_to_first_decoded_audio_ms": (first_audio - tune) * 1000,
        "expected_clip": expected["media"], "actual_clip": clip,
        "expected_position_at_tune_seconds": expected["offset"] + tune_utc - expected["start"],
        "decoded_marker_seconds": source_time, "marked_frame_pts_seconds": initial_pts,
        "signed_server_position_error_ms": (actual - tune_utc) * 1000,
        "estimated_schedule_to_decode_delay_ms": (tune_utc - actual + first_marker[1] - tune) * 1000,
        "audio_minus_video_marker_ms": alignment,
        "transitions": transitions,
    }


def distribution(values):
    if not values:
        return None
    values = sorted(values)
    return {"samples": len(values), "median_ms": round(statistics.median(values), 1),
            "p95_ms": round(values[math.ceil(0.95 * len(values)) - 1], 1), "max_ms": round(values[-1], 1)}


def transition_samples(ffmpeg, channels, schedules):
    remaining = [(871, [1, 2]), (872, [1, 3]), (872, [3, 2])]
    indexed = {channel["number"]: channel for channel in channels}
    probes = []
    while remaining:
        now = time.time()
        options = []
        for number, transition in remaining:
            slots = schedules[number]
            boundary = next((a["end"] for a, b in zip(slots, slots[1:])
                             if a["end"] >= now + 4 and [a["media"], b["media"]] == transition), None)
            if boundary is None:
                raise RuntimeError(f"No upcoming fixture transition {transition} on channel {number}")
            options.append((boundary, number, transition))
        boundary, number, transition = min(options)
        print(f"Waiting for channel {number} source transition {transition}", flush=True)
        time.sleep(max(0, boundary - time.time() - 3.5))
        result = measure(len(probes) + 1, indexed[number], schedules[number], ffmpeg, 6.5)
        probes.append(result)
        if not any(change["clips"] == transition for change in result["transitions"]):
            raise RuntimeError(f"Decoder did not observe channel {number} source transition {transition}")
        remaining.remove((number, transition))
    return probes


def artifact(package):
    plugin_id = "d6e690ae2c3b44fbb983ef57483bfee0"
    installation = next(plugin for plugin in api("Plugins") if
                        plugin["Id"].replace("-", "").lower() == plugin_id and plugin["Status"] == "Active")
    version = installation["Version"]
    directory = root / "data/plugins" / f"PseudoTV Live for Jellyfin_{version}"
    assemblies = ("Jellyfin.Plugin.PseudoTV.dll", "PseudoTV.Core.dll")
    status = {"version": version, "installed_assemblies": {
        name: hashlib.sha256((directory / name).read_bytes()).hexdigest() for name in assemblies
    }}
    if package:
        with ZipFile(package) as archive:
            for name in assemblies:
                if hashlib.sha256(archive.read(name)).hexdigest() != status["installed_assemblies"][name]:
                    raise RuntimeError(f"The installed {name} does not match the supplied package")
        status["package_sha256"] = hashlib.sha256(Path(package).read_bytes()).hexdigest()
    return status


def run(ffmpeg, count, package):
    if not 1 <= count <= 100:
        raise SystemExit("Request between 1 and 100 attempts")
    provenance = artifact(package)
    fixture = json.loads((root / "accuracy-channels.json").read_text())
    channels = fixture["channels"]
    schedules = {channel["number"]: schedule(channel["configured"], fixture["clips"]) for channel in channels}
    report = root / "playback-accuracy.json"
    summary = {}
    attempts = []
    transitions = []
    try:
        for i in range(count):
            target = channels[i % len(channels)]
            attempt = measure(i + 1, target, schedules[target["number"]], ffmpeg, 3.5)
            attempts.append(attempt)
            print(f'Tune {i + 1} channel {target["number"]}: source {attempt["actual_clip"]} at '
                  f'{attempt["decoded_marker_seconds"]:.3f}s, '
                  f'offset error {attempt["signed_server_position_error_ms"]:.1f} ms', flush=True)
        for field in (
            "switch_request_to_first_video_ms", "transport_request_to_first_byte_ms",
            "transport_request_to_first_decoded_video_ms", "transport_request_to_first_decoded_audio_ms",
            "estimated_schedule_to_decode_delay_ms",
        ):
            summary[field] = distribution([entry[field] for entry in attempts])
        summary["server_position_error_ms"] = distribution(
            [abs(entry["signed_server_position_error_ms"]) for entry in attempts])
        summary["absolute_audio_video_marker_skew"] = distribution(
            [abs(value) for entry in attempts for value in entry["audio_minus_video_marker_ms"]])
        if count >= 30:
            transitions = transition_samples(ffmpeg, channels, schedules)
        for metric in ("video_pts_gap_ms", "video_delivery_gap_ms"):
            summary["transition_" + metric] = distribution(
                [transition[metric] for entry in attempts + transitions for transition in entry["transitions"]])
    finally:
        report.write_text(json.dumps({"scope": "host native MPEG-TS decode", "artifact": provenance,
                                      "attempts": attempts, "transition_probes": transitions, "summary": summary},
                                     indent=2) + "\n")
    print(json.dumps(summary, indent=2), flush=True)
    assert summary["server_position_error_ms"]["max_ms"] <= 2000, "Source position exceeded the controlled 2-second target"
    assert summary["absolute_audio_video_marker_skew"], "Decoder did not observe any matched video/audio source markers"


if __name__ == "__main__":
    run(sys.argv[3], int(sys.argv[4]), sys.argv[5])

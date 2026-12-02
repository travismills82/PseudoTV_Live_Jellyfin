"""Consume each published HLS fragment and continuously decode a synthetic station."""

import hashlib
import json
import re
import subprocess
import sys
import time
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlencode, urljoin, urlsplit
from zipfile import ZipFile

from smoke import api, base, request, root, wait


def stamp():
    return datetime.now(timezone.utc).isoformat()


def endpoint(playlist, reference):
    location = urlsplit(urljoin(urljoin(base, playlist), reference))
    isolated = urlsplit(base)
    if (location.scheme, location.netloc) != (isolated.scheme, isolated.netloc):
        raise ValueError("The HLS playlist points outside its isolated server")
    return location.path


def playlist(path):
    with request(path) as response:
        assert "no-store" in response.headers.get("Cache-Control", "")
        return response.read().decode("utf-8")


def first_reference(text):
    return next(line for line in text.splitlines() if line and not line.startswith("#"))


def consume(path):
    with request(path) as response:
        assert "no-store" in response.headers.get("Cache-Control", "")
        data = response.read(32 * 1024 * 1024)
        if not data or len(data) == 32 * 1024 * 1024:
            raise ValueError("Unexpected HLS fragment size")
        return data


package = Path(sys.argv[3]).resolve(strict=True)
requested = int(sys.argv[4])
evidence = Path(sys.argv[5])
ffmpeg = sys.argv[6]
assert 1 <= requested <= 86400
identity = "d6e690ae2c3b44fbb983ef57483bfee0"
plugin = next(p for p in api("Plugins") if p["Id"].replace("-", "").lower() == identity and p["Status"] == "Active")
directory = root / "data/plugins" / f"PseudoTV Live for Jellyfin_{plugin['Version']}"
with ZipFile(package) as archive:
    for dll in ("Jellyfin.Plugin.PseudoTV.dll", "PseudoTV.Core.dll"):
        assert archive.read(dll) == (directory / dll).read_bytes(), f"Installed {dll} differs from the exact ZIP."

channel = json.loads((root / "smoke-channel.json").read_text())["native"]
hls = api("PseudoTV/Configuration")["Broadcast"]["Hls"]
assert hls["Enabled"]
assert api("PseudoTV/Diagnostics")["Hls"]["ActivePlaylists"] == 0
evidence.mkdir(parents=True)
report = {
    "status": "FAIL", "started_utc": stamp(), "requested_seconds": requested,
    "plugin_version": plugin["Version"], "package_sha256": hashlib.sha256(package.read_bytes()).hexdigest(),
}
live = None
decoder = None
fragments = total_bytes = peak_cache = peak_segments = 0
maximum_gap = 0.0
started = time.monotonic()
try:
    info = api(f"Items/{channel}/PlaybackInfo")
    source = next(offer for offer in info["MediaSources"] if offer.get("OpenToken"))
    opened = api("LiveStreams/Open", "POST", {"OpenToken": source["OpenToken"], "ItemId": channel})
    live = opened["MediaSource"]["LiveStreamId"]
    master = f"Videos/{channel}/master.m3u8?" + urlencode({"liveStreamId": live})
    media = endpoint(master, first_reference(playlist(master)))
    text = playlist(media)
    header = endpoint(media, re.search(r'#EXT-X-MAP:URI="([^"]+)', text)[1])
    initialized = consume(header)
    assert initialized[4:8] == b"ftyp"

    with (evidence / "decoder.log").open("xb") as decoder_log, (evidence / "samples.jsonl").open("x") as samples:
        decoder = subprocess.Popen(
            [ffmpeg, "-nostdin", "-v", "error", "-xerror", "-stats_period", "60", "-progress", "pipe:2", "-i", "pipe:0",
             "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-"],
            stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=decoder_log,
        )
        assert decoder.stdin is not None
        decoder.stdin.write(initialized)
        started = last_fragment = next_sample = time.monotonic()
        next_sequence = None
        while time.monotonic() - started < requested:
            text = playlist(media)
            assert "#EXT-X-ENDLIST" not in text
            media_sequence = int(re.search(r"#EXT-X-MEDIA-SEQUENCE:(\d+)", text)[1])
            if next_sequence is not None and next_sequence < media_sequence:
                raise RuntimeError("One or more media sequences left the playlist before the reader could fetch them")
            for sequence, reference in enumerate(
                (line for line in text.splitlines() if line and not line.startswith("#")), media_sequence
            ):
                if next_sequence is not None and sequence < next_sequence:
                    continue
                fragment = consume(endpoint(media, reference))
                assert fragment[4:8] == b"moof"
                decoder.stdin.write(fragment)
                now = time.monotonic()
                maximum_gap = max(maximum_gap, now - last_fragment)
                last_fragment = now
                next_sequence = sequence + 1
                fragments += 1
                total_bytes += len(fragment)
            now = time.monotonic()
            if now - last_fragment > 12:
                raise RuntimeError("No new media fragments arrived for 12 seconds")
            if now >= next_sample:
                diagnostics = api("PseudoTV/Diagnostics")
                cache = diagnostics["Hls"]["Cache"]
                assert diagnostics["Hls"]["ActivePlaylists"] == 1
                assert cache["Bytes"] <= hls["MaximumTotalMiB"] * 1024 ** 2
                assert all(value <= hls["MaximumChannelMiB"] * 1024 ** 2 for value in cache["ChannelBytes"].values())
                peak_cache = max(peak_cache, cache["Bytes"])
                peak_segments = max(peak_segments, cache["Segments"])
                samples.write(json.dumps({"time_utc": stamp(), "elapsed_seconds": round(now - started, 3),
                                          "fragments": fragments, "bytes": total_bytes, "cache_bytes": cache["Bytes"],
                                          "cache_segments": cache["Segments"], "processes": diagnostics["Streaming"]["FfmpegProcesses"]}) + "\n")
                samples.flush()
                next_sample = now + 30
            time.sleep(0.5)

        decoder.stdin.close()
        assert decoder.wait(timeout=30) == 0
        assert fragments > 0 and total_bytes > 0
    api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)
    live = None

    def cleanup():
        diagnostics = api("PseudoTV/Diagnostics")
        return (diagnostics["Hls"]["ActivePlaylists"] == diagnostics["Hls"]["Cache"]["Bytes"]
                == diagnostics["Streaming"]["FfmpegProcesses"] == 0)

    wait("HLS reservation and cache cleanup", cleanup, seconds=15)
    report["status"] = "PASS"
except Exception as error:
    report["error_type"] = type(error).__name__
    raise
finally:
    if decoder is not None and decoder.poll() is None:
        decoder.kill()
        decoder.wait(timeout=15)
    report.update({"finished_utc": stamp(), "elapsed_seconds": round(time.monotonic() - started, 3),
                   "fragments": fragments, "bytes": total_bytes, "max_fragment_gap_seconds": round(maximum_gap, 3),
                   "peak_sampled_cache_bytes": peak_cache, "peak_sampled_cache_segments": peak_segments})
    (evidence / "result.json").write_text(json.dumps(report, indent=2) + "\n")
    if live:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)

print(f"PASS Continuous HLS decode for {requested} seconds, {fragments} fragments, maximum arrival gap {maximum_gap:.2f} s.")

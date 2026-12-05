"""Pause a synthetic encoder and check recovery on the original native HLS URL."""

import json
import os
import re
import signal
import subprocess
import sys
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode, urljoin, urlsplit

from smoke import api, request, root, wait

ffmpeg = Path(sys.argv[3]).resolve()
server_pid = int(sys.argv[4])
channel = json.loads((root / "smoke-channel.json").read_text())["native"]
fixture_media = (root / "media").resolve()


def programme_encoder():
    children = set()
    for task in Path(f"/proc/{server_pid}/task").iterdir():
        try:
            children.update(map(int, (task / "children").read_text().split()))
        except FileNotFoundError:
            continue
    for pid in children:
        process = Path(f"/proc/{pid}")
        try:
            args = (process / "cmdline").read_bytes().split(b"\0")
            if (process / "exe").resolve() != ffmpeg or b"-mpegts_copyts" not in args:
                continue
            if any(arg == b"-i" and Path(os.fsdecode(source)).parent == fixture_media
                   for arg, source in zip(args, args[1:])):
                return pid
        except FileNotFoundError:
            continue
    return None


def variant(text):
    return next(line for line in text.splitlines() if line and not line.startswith("#"))


def latest(playlist):
    path = [line for line in playlist.splitlines() if line and not line.startswith("#")][-1]
    return int(re.search(r"segment/(\d+)\.m4s", path)[1]), path


options = api(f"Items/{channel}/PlaybackInfo")["MediaSources"]
token = next(source["OpenToken"] for source in options if source.get("OpenToken"))
opened = api("LiveStreams/Open", "POST", {"OpenToken": token, "ItemId": channel})
live = opened["MediaSource"]["LiveStreamId"]
close = "LiveStreams/Close?" + urlencode({"liveStreamId": live})
paused = None
try:
    master = f"Videos/{channel}/master.m3u8?" + urlencode({"liveStreamId": live})
    media = urlsplit(variant(api(master).decode())).path
    playlist = api(media).decode()
    initialization = re.search(r'#EXT-X-MAP:URI="([^"]+)', playlist)[1]
    init = api(urlsplit(urljoin(media, initialization)).path)
    encoder = wait("an encoder reading only isolated fixture media", programme_encoder, seconds=12)
    paused = os.pidfd_open(encoder)
    assert programme_encoder() == encoder
    signal.pidfd_send_signal(paused, signal.SIGSTOP)
    began = time.monotonic()
    last_at_replacement = None
    while time.monotonic() - began < 24:
        try:
            sequence, segment = latest(api(media).decode())
        except RuntimeError as error:
            raise AssertionError(f"The original HLS playlist disappeared {time.monotonic() - began:.2f} s into the encoder stall") from error

        if last_at_replacement is not None and sequence > last_at_replacement:
            payload = init + api(urlsplit(urljoin(media, segment)).path)
            subprocess.run([str(ffmpeg), "-v", "error", "-xerror", "-f", "mov", "-i", "pipe:0",
                            "-map", "0:v:0", "-frames:v", "1", "-f", "null", "-"],
                           input=payload, check=True, timeout=12)
            elapsed = time.monotonic() - began
            assert elapsed < 10, f"HLS recovery took {elapsed:.2f} s"
            print(f"PASS HLS kept the original playlist and decoded media after a stalled encoder in {elapsed:.2f} s.", flush=True)
            break

        try:
            signal.pidfd_send_signal(paused, 0)
        except ProcessLookupError:
            if last_at_replacement is None:
                last_at_replacement = sequence
        time.sleep(0.25)
    else:
        raise AssertionError("The original HLS playlist did not advance after an encoder stall")
finally:
    if paused is not None:
        try:
            signal.pidfd_send_signal(paused, signal.SIGCONT)
        except ProcessLookupError:
            pass
        finally:
            os.close(paused)
    try:
        with request(close, "POST") as response:
            assert response.status == 204
    except HTTPError as error:
        if error.code != 404:
            raise
    wait("HLS and FFmpeg worker cleanup", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0
         and api("PseudoTV/Diagnostics")["Hls"]["ActivePlaylists"] == 0, seconds=15)

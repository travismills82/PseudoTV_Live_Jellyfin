"""Verify slate substitution and child-process recovery on the isolated tuner."""
import json
import os
import signal
import subprocess
import sys
import time
from pathlib import Path
from urllib.parse import urlencode

from smoke import api, request, root, wait

ffmpeg = Path(sys.argv[3]).resolve()
server_pid = int(sys.argv[4])
native = json.loads((root / "smoke-channel.json").read_text())["native"]
capture = root / "failure-recovery.ts"


def begin():
    response = api(f"Items/{native}/PlaybackInfo")
    token = next(source["OpenToken"] for source in response["MediaSources"] if source.get("OpenToken"))
    source = api("LiveStreams/Open", "POST", {"OpenToken": token, "ItemId": native})["MediaSource"]
    live = source["LiveStreamId"]
    path = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})
    return live, path


def read_for(reader, destination, duration):
    end = time.monotonic() + duration
    while time.monotonic() < end:
        sample = reader.read(188 * 128)
        if len(sample) != 188 * 128 or sample[::188] != b"G" * 128:
            raise ValueError("Native MPEG-TS ended or became unaligned")
        destination.write(sample)


def close(live_stream):
    api("LiveStreams/Close?" + urlencode({"liveStreamId": live_stream}), "POST", status=204)
    wait("worker cleanup", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0, 15)


def active_encoder():
    direct_children = set()
    for task in Path(f"/proc/{server_pid}/task").iterdir():
        try:
            direct_children.update(map(int, (task / "children").read_text().split()))
        except FileNotFoundError:
            continue
    for pid in direct_children:
        process = Path(f"/proc/{pid}")
        try:
            args = (process / "cmdline").read_bytes().split(b"\0")
            if (process / "exe").resolve() == ffmpeg and b"pipe:1" in args and b"-nostdin" in args:
                return pid
        except FileNotFoundError:
            continue
    return None


def first_frame():
    return subprocess.run(
        [str(ffmpeg), "-v", "error", "-i", str(capture), "-frames:v", "1", "-an", "-vf", "format=gray", "-f", "rawvideo", "pipe:1"],
        capture_output=True, check=True, timeout=15,
    ).stdout


files = sorted((root / "media").glob("PseudoTV Fixture *.mkv"))
assert len(files) == 3 and all(file.is_file() for file in files)
renames = {}
try:
    for file in files:
        hidden = file.with_suffix(".recovery-fixture")
        if hidden.exists():
            raise FileExistsError(hidden.name)
        file.rename(hidden)
        renames[file] = hidden
    live, path = begin()
    try:
        with request(path) as reader, capture.open("wb") as output:
            read_for(reader, output, 3)
    finally:
        close(live)
    frame = first_frame()
    assert frame and max(frame) - min(frame) < 4, "A missing source should use a solid slate"
    print("PASS Missing fixture source switched to generated station slate.", flush=True)
finally:
    for file, hidden in renames.items():
        hidden.rename(file)
    capture.unlink(missing_ok=True)

live, path = begin()
try:
    with request(path) as reader, capture.open("wb") as output:
        read_for(reader, output, 2)
        encoder = wait("isolated active encoder", active_encoder, seconds=8)
        descriptor = os.pidfd_open(encoder)
        try:
            if active_encoder() != encoder:
                raise RuntimeError("Isolated encoder changed before the fault injection")
            signal.pidfd_send_signal(descriptor, signal.SIGKILL)
        finally:
            os.close(descriptor)
        read_for(reader, output, 24)
    print("PASS Native viewer stayed connected after the isolated FFmpeg worker was terminated.", flush=True)
finally:
    close(live)
    capture.unlink(missing_ok=True)

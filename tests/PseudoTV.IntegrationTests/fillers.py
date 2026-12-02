"""Qualify a real filler through schedule and native MPEG-TS audio."""
import array
import json
import subprocess
import sys
import time
from urllib.parse import urlencode
from uuid import UUID

from smoke import api, request, root, wait

ffmpeg = sys.argv[3]
target = json.loads((root / "smoke-channel.json").read_text())
native, station = target["native"], target["configured"]
config = api("PseudoTV/Configuration")
channel = next(c for c in config["Channels"] if UUID(c["Id"]) == UUID(station))
original_rules = channel["Rules"]
library = channel["Sources"]["LibraryIds"][0]
last = next(item for item in api("PseudoTV/Items?" + urlencode({"libraryId": library}))["Items"]
            if item["Title"].endswith("Fixture C"))
channel["Rules"] = {**original_rules, "Fillers": {"Pools": [{
    "Sources": {"ItemIds": [last["Id"]]}, "Position": "PostRoll", "MaximumSeconds": 25,
}]}}
capture = root / "filler-playout.ts"
try:
    api("PseudoTV/Configuration", "PUT", config)
    timeline = api(f"PseudoTV/Preview/{station}?hours=1")
    assert any(entry["Kind"] == "Filler" and entry["MediaId"] == last["Id"] for entry in timeline)
    media = next(item for item in api(f"Items/{native}/PlaybackInfo")["MediaSources"] if item.get("OpenToken"))
    source = api("LiveStreams/Open", "POST", {"OpenToken": media["OpenToken"], "ItemId": native})["MediaSource"]
    live = source["LiveStreamId"]
    try:
        path = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})
        with request(path) as response, capture.open("wb") as output:
            end = time.monotonic() + 63
            while time.monotonic() < end:
                data = response.read(188 * 112)
                assert len(data) == 188 * 112 and data[::188] == b"G" * 112
                output.write(data)
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)
        wait("filler playout cleanup", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0, 20)

    # The packet-bounded capture can end inside an AAC PES packet. Decode the
    # earlier full minute strictly and leave the final capture margin unread.
    samples = array.array("h")
    samples.frombytes(subprocess.check_output(
        [ffmpeg, "-v", "error", "-xerror", "-i", str(capture), "-t", "60", "-vn", "-ac", "1", "-ar", "8000",
         "-f", "s16le", "pipe:1"],
    ))
    frequencies = []
    for index in range(8000, len(samples) - 8000, 8000):
        block = samples[index:index + 8000]
        crossings = sum(1 for a, b in zip(block, block[1:]) if a < 0 <= b)
        frequencies.append(crossings)
    assert sum(1 for value in frequencies if 870 <= value <= 890) >= 5
    assert sum(1 for value in frequencies if 430 <= value <= 450 or 650 <= value <= 670) >= 5
    print("PASS Native scheduled post-roll filler was present in the decoded transport between programmes.")
finally:
    capture.unlink(missing_ok=True)
    restore = api("PseudoTV/Configuration")
    next(channel for channel in restore["Channels"] if UUID(channel["Id"]) == UUID(station))["Rules"] = original_rules
    api("PseudoTV/Configuration", "PUT", restore)

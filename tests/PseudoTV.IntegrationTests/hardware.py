"""Verify the native tuner uses a working encoder and safely falls back."""
import json
import time
from urllib.parse import urlencode

from smoke import api, request, root, wait

channel = json.loads((root / "smoke-channel.json").read_text())["native"]
initial = api("PseudoTV/Configuration")["Broadcast"]["HardwareAcceleration"]


def select(mode):
    config = api("PseudoTV/Configuration")
    config["Broadcast"]["HardwareAcceleration"] = mode
    api("PseudoTV/Configuration", "PUT", config)


def status():
    return api("PseudoTV/Diagnostics")["Streaming"]


try:
    for mode, expected in [("Vaapi", "Vaapi"), ("Nvenc", "Software fallback")]:
        select(mode)
        source = next(item for item in api(f"Items/{channel}/PlaybackInfo")["MediaSources"] if item.get("OpenToken"))
        opened = api("LiveStreams/Open", "POST", {"OpenToken": source["OpenToken"], "ItemId": channel})["MediaSource"]
        live = opened["LiveStreamId"]
        path = f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})
        try:
            with request(path) as response:
                # The longest fixture programme is 20 seconds. Follow fallback into the next segment.
                hold = 22 if mode == "Nvenc" else 0
                expected_since = None
                timeout = time.monotonic() + 47
                while time.monotonic() < timeout:
                    data = response.read(188 * 128)
                    assert len(data) == 188 * 128 and data[::188] == b"G" * 128
                    observed = status()["HardwareAcceleration"]
                    now = time.monotonic()
                    if expected_since is None and observed == expected:
                        expected_since = now
                    if expected_since is not None:
                        assert observed == expected, f"Runtime acceleration changed from {expected} to {observed}"
                    if expected_since is not None and now - expected_since >= hold:
                        print(f"PASS Native {mode} selection delivered MPEG-TS with runtime status {expected}.", flush=True)
                        break
                else:
                    raise AssertionError(f"Expected runtime acceleration {expected}")
        finally:
            api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)
            wait("hardware worker cleanup", lambda: status()["FfmpegProcesses"] == 0, seconds=20)
finally:
    select(initial)

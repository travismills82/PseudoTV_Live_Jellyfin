"""Exercise native Jellyfin stream ownership and live MPEG-TS on isolated media."""

import concurrent.futures
import json
import secrets
import subprocess
import sys
import time
from urllib.parse import urlencode

from smoke import admin, api, request, root, wait

ffprobe = sys.argv[3]
target = json.loads((root / "smoke-channel.json").read_text())
native = target["native"]
fixture = root / "native-playback.ts"


def stream_url(channel, live_id):
    return f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})


def open_stream(channel, token):
    info = api(f"Items/{channel}/PlaybackInfo", token=token)
    source = next(source for source in info["MediaSources"] if source.get("OpenToken"))
    return api("LiveStreams/Open", "POST", {"OpenToken": source["OpenToken"], "ItemId": channel},
               token=token)["MediaSource"]


def clean():
    stream = api("PseudoTV/Diagnostics")["Streaming"]
    return stream["Reservations"] == stream["ActiveReaders"] == stream["FfmpegProcesses"] == 0


channels = api("LiveTv/Channels")["Items"]
other = next(channel["Id"] for channel in channels if channel["Id"] != native)
username = "PseudoTV smoke viewer " + secrets.token_hex(5)
password = secrets.token_urlsafe(24)
viewer = api("Users/New", "POST", {"Name": username, "Password": password})
viewer_id = viewer["Id"]
try:
    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
    assert api("PseudoTV/Configuration", token=token, status=403) is None
    assert api("PseudoTV/Migration/Preview", "POST", {}, token=token, status=403) is None
    for path in ["PseudoTV/Diagnostics", "PseudoTV/Sources", "PseudoTV/Items"]:
        api(path, token=None, status=401)
        api(path, token=token, status=403)

    admin_source = open_stream(native, admin)
    admin_stream = admin_source["LiveStreamId"]
    assert "/PseudoTv/Transport/" not in (admin_source.get("Path") or "")
    assert "/PseudoTv/Transport/" not in json.dumps(api(
        f"Items/{native}/PlaybackInfo?liveStreamId={admin_stream}", "POST", {}
    ))
    api(f"Items/{native}/PlaybackInfo?liveStreamId={admin_stream}", "POST", {}, token=token, status=404)
    api(stream_url(native, admin_stream), token=None, status=404)
    api(stream_url(native, admin_stream), token=token, status=404)
    now = time.monotonic()
    with request(stream_url(native, admin_stream)) as first, fixture.open("wb") as output:
        first_size = 188 * 112
        initial = first.read(first_size)
        first_seconds = time.monotonic() - now
        assert len(initial) == first_size and initial[::188] == b"G" * 112
        output.write(initial)

        def second_viewer():
            second = open_stream(other, token)
            with request(stream_url(other, second["LiveStreamId"]), token=token) as reader:
                assert reader.read(188 * 112)[::188] == b"G" * 112
                assert api("PseudoTV/Diagnostics")["Streaming"]["ActiveReaders"] == 2
            # Client disconnect is the only signal on this path.
            return second["LiveStreamId"]

        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as concurrent_viewer:
            second = concurrent_viewer.submit(second_viewer)
            until = time.monotonic() + 43
            while time.monotonic() < until:
                data = first.read(188 * 112)
                assert data, "Native stream ended before the two scheduled transition boundaries"
                output.write(data)
            second.result()

    wait("native stream cleanup after both readers disconnect", clean, seconds=20)
    probe = subprocess.run([ffprobe, "-v", "error", "-show_streams", "-show_packets", "-of", "json", str(fixture)],
                           check=True, capture_output=True, text=True)
    payload = json.loads(probe.stdout)
    assert [stream["codec_name"] for stream in payload["streams"]] == ["h264", "aac"]
    for track in (0, 1):
        timestamps = [float(packet["dts_time"]) for packet in payload["packets"] if packet["stream_index"] == track]
        gaps = [b - a for a, b in zip(timestamps, timestamps[1:])]
        assert timestamps[-1] - timestamps[0] > 38 and min(gaps) >= -0.001 and max(gaps) < 0.45, (track, min(gaps), max(gaps))
        print(f"Native track {track}: {timestamps[-1] - timestamps[0]:.2f} s decoded timeline, max DTS gap {1000 * max(gaps):.1f} ms")

    policy = api("Users/" + viewer_id)["Policy"]
    policy["EnableLiveTvAccess"] = False
    api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
    api("LiveTv/Channels", token=token, status=403)

    print(f"PASS Native software playback, user-bound stream IDs, concurrent channel reads, {first_seconds:.2f} s to first "
          "transport bytes, multiple programme boundaries, cleanup, administrator and Live TV permission checks.")
finally:
    fixture.unlink(missing_ok=True)
    api("Users/" + viewer_id, "DELETE", status=204)

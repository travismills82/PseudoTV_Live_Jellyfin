"""Decode captions from a real native Live TV session across a filler and codec switch."""

from datetime import datetime
import json
import re
import secrets
import subprocess
import sys
import time
from urllib.error import HTTPError
from urllib.parse import urlencode, urljoin, urlsplit
from uuid import UUID

from smoke import api, refresh_guide, request, root, wait

FFMPEG = sys.argv[3]
LIBRARY = "PseudoTV Live Subtitle Timing"
NUMBER = 875
CHANNEL = str(UUID(int=NUMBER))
WIDTH = 160
HEIGHT = 90


def make_video(path, color, seconds, codec, embedded=()):
    arguments = [FFMPEG, "-v", "error", "-nostdin", "-y", "-threads", "2",
                 "-f", "lavfi", "-i", f"color=c={color}:s=320x180:r=25:d={seconds}",
                 "-f", "lavfi", "-i", f"sine=f=400:r=48000:d={seconds}"]
    for caption in embedded:
        arguments.extend(("-i", str(caption)))
    arguments.extend(("-map", "0:v", "-map", "1:a"))
    for position, _ in enumerate(embedded):
        arguments.extend(("-map", f"{position + 2}:s", f"-metadata:s:s:{position}",
                          "language=eng" if position == 0 else "language=deu"))
    arguments.extend(("-c:v", codec, "-preset", "ultrafast", "-threads:v", "2", "-c:a", "aac"))
    if codec == "libx265":
        arguments.extend(("-x265-params", "pools=1:frame-threads=1:log-level=error"))
    if embedded:
        arguments.extend(("-c:s", "ass"))
    subprocess.run([*arguments, str(path)], check=True, timeout=60)


def fixture():
    library_path = root / "live-subtitle-timing-media"
    scratch = root / "live-subtitle-inputs"
    for folder in (library_path, scratch):
        folder.mkdir(exist_ok=True)
        assert folder.resolve() == folder
    a = library_path / "Subtitle Alpha.mkv"
    b = library_path / "Subtitle Beta.mkv"
    filler = library_path / "Subtitle Commercial.mkv"
    allowed_srt = "1\n00:00:02,000 --> 00:00:08,000\n[Music] Allowed English caption\n\n"
    unwanted_srt = "1\n00:00:00,000 --> 00:00:12,000\nUnauthorized or wrong-language caption\n\n"
    (library_path / "Subtitle Alpha.en.srt").write_text(allowed_srt)
    (scratch / "outside.srt").write_text(unwanted_srt)
    symlink = library_path / "Subtitle Alpha.en.sdh.srt"
    if not symlink.is_symlink():
        symlink.symlink_to(scratch / "outside.srt")
    (library_path / "Subtitle Commercial.en.srt").write_text(unwanted_srt)
    (library_path / "Subtitle Beta.de.srt").write_text(unwanted_srt)
    main = scratch / "eng.srt"
    alternate = scratch / "deu.srt"
    main.write_text("1\n00:00:02,500 --> 00:00:07,000\nNext programme caption\n\n")
    alternate.write_text(unwanted_srt)
    for path, color, length, codec, embedded in (
        (a, "black", 12, "libx264", ()),
        (b, "0x404040", 12, "libx265", (main, alternate)),
        (filler, "0x808080", 3, "libx264", ()),
    ):
        if not path.is_file():
            make_video(path, color, length, codec, embedded)
    if not any(folder["Name"] == LIBRARY for folder in api("Library/VirtualFolders")):
        query = urlencode({"name": LIBRARY, "collectionType": "movies", "paths": library_path,
                           "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
            "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
            "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
        }}, status=204)

    def indexed():
        for library in api("PseudoTV/Sources")["Sources"]:
            if library["Name"] == LIBRARY:
                items = api("PseudoTV/Items?" + urlencode({"libraryId": library["Id"]}))["Items"]
                names = {item["Title"]: item["Id"] for item in items}
                if set(names) == {"Subtitle Alpha", "Subtitle Beta", "Subtitle Commercial"}:
                    return library["Id"], names
        return None

    return wait("three indexed subtitle fixture items", indexed)


def open_channel(channel, token=None):
    options = {} if token is None else {"token": token}
    offered = api(f"Items/{channel}/PlaybackInfo", **options)["MediaSources"]
    source = next(row for row in offered if row.get("OpenToken"))
    result = api("LiveStreams/Open", "POST", {"ItemId": channel, "OpenToken": source["OpenToken"]}, **options)["MediaSource"]
    return result["LiveStreamId"]


def position(value):
    return datetime.fromisoformat(value).timestamp()


def decode_stream(file):
    raw = subprocess.check_output(
        [FFMPEG, "-v", "error", "-i", str(file), "-map", "0:v:0",
         "-vf", f"fps=10,scale={WIDTH}:{HEIGHT},format=gray", "-threads:v", "1", "-f", "rawvideo", "pipe:1"],
        timeout=40,
    )
    size = WIDTH * HEIGHT
    runs = []
    for i in range(0, len(raw), size):
        image = raw[i:i + size]
        code = image[WIDTH * 4 + 4]
        kind = "Alpha" if code < 32 else "Beta" if code < 96 else "Commercial"
        visible = sum(value > 145 for value in image[WIDTH * 64:]) >= 4
        if not runs or runs[-1][0] != kind:
            runs.append((kind, []))
        runs[-1][1].append(visible)
    return runs


def tune_point(lead_id):
    slots = api(f"PseudoTV/Preview/{CHANNEL}?hours=1")
    now = time.time()
    starts = [position(slot["Start"]) + 4 for slot in slots
              if slot.get("MediaId") and UUID(slot["MediaId"]) == UUID(lead_id)
              and position(slot["Start"]) + 4 > now + 2]
    assert starts and starts[0] - now < 45
    time.sleep(max(0, starts[0] - time.time()))


def verify_hls(channel, user_id, token, lead_id, *, expect_captions, revoke=False):
    tune_point(lead_id)
    live_id = open_channel(channel, token)
    master = f"Videos/{channel}/master.m3u8?" + urlencode({"liveStreamId": live_id})
    revoked = False
    try:
        variant = next(line for line in api(master, token=token).decode().splitlines()
                       if line and not line.startswith("#"))
        media = urlsplit(variant).path
        text = api(media, token=token).decode()
        init = urlsplit(urljoin(media, re.search(r'#EXT-X-MAP:URI="([^"]+)', text)[1])).path
        raw = next(line for line in text.splitlines() if line and not line.startswith("#"))
        fragment = urlsplit(urljoin(media, raw)).path
        init_bytes, fragment_bytes = api(init, token=token), api(fragment, token=token)
        assert init_bytes[4:8] == b"ftyp" and fragment_bytes[4:8] == b"moof"
        captured = root / "native-live-subtitle-fragment.mp4"
        captured.write_bytes(init_bytes + fragment_bytes)
        runs = decode_stream(captured)
        assert runs and runs[0][0] == "Alpha" and any(runs[0][1]) == expect_captions, runs

        if revoke:
            policy = api("Users/" + user_id)["Policy"]
            policy["EnableLiveTvAccess"] = False
            api("Users/" + user_id + "/Policy", "POST", policy, status=204)
            revoked = True
            for path, credentials in ((media, token), (init, token), (fragment, token), (fragment, None)):
                try:
                    with request(path, token=credentials):
                        raise AssertionError("Revoked subtitle-bearing HLS resource remained accessible")
                except HTTPError as error:
                    assert error.code in (401, 403, 404)
    finally:
        if not revoked:
            api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", token=token, status=204)
    wait("subtitle HLS cleanup", lambda: api("PseudoTV/Diagnostics")["Hls"]["ActivePlaylists"] == 0, 15)


def run():
    library, items = fixture()
    original = api("PseudoTV/Configuration")
    initial_channel = next((c for c in original["Channels"] if UUID(c["Id"]) == UUID(CHANNEL)), None)
    assert initial_channel is None
    draft = {**original, "Channels": [{
        "Id": CHANNEL, "Number": NUMBER, "Name": "Subtitle qualification",
        "Sources": {"ItemIds": [items["Subtitle Alpha"], items["Subtitle Beta"]]},
        "Subtitles": {"Mode": "Preferred", "Language": "en", "PreferHearingImpaired": True},
        "Rules": {"Order": "Sequential", "Fillers": {"Pools": [
            {"Position": "PostRoll", "Sources": {"ItemIds": [items["Subtitle Commercial"]]}, "MaximumSeconds": 4}
        ]}},
    }], "Schedule": {**original["Schedule"], "GuideDays": 1, "ProtectedMinutes": 0,
                     "HistoryHours": 0, "MaximumEntriesPerChannel": 600},
        "Broadcast": {**original["Broadcast"], "Enabled": True, "Width": 640, "Height": 360,
                      "SharedLibraryIds": [library], "HardwareAcceleration": "Software"}}
    invalid = {**draft, "Channels": [{**draft["Channels"][0], "Subtitles": {"Mode": "Preferred", "Language": "../en"}}]}
    api("PseudoTV/Configuration", "PUT", invalid, status=400)

    user_id = None
    live_id = None
    captured = root / "native-live-subtitle-fixture.ts"
    try:
        api("PseudoTV/Configuration", "PUT", draft)
        refresh_guide()
        number = str(NUMBER)
        native = wait("native subtitle station", lambda: next(
            (c["Id"] for c in api("LiveTv/Channels")["Items"] if c["ChannelNumber"] == number), None))
        username = "Subtitle qualification " + secrets.token_hex(4)
        password = secrets.token_urlsafe(24)
        user = api("Users/New", "POST", {"Name": username, "Password": password})
        user_id = user["Id"]
        token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
        assert api("PseudoTV/Configuration", token=token, status=403) is None
        live_id = open_channel(native)
        replay = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})
        api(replay, token=None, status=404)
        api(replay, token=token, status=404)
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", status=204)
        live_id = None

        tune_point(items["Subtitle Alpha"])
        live_id = open_channel(native)
        stream = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})
        with request(stream) as response, captured.open("wb") as output:
            end = time.monotonic() + 16
            while time.monotonic() < end:
                payload = response.read(188 * 112)
                assert payload and payload[::188] == b"G" * (len(payload) // 188)
                output.write(payload)
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", status=204)
        live_id = None
        runs = decode_stream(captured)
        assert [kind for kind, _ in runs[:3]] == ["Alpha", "Commercial", "Beta"], runs
        (alpha, commercial, beta) = [frames for _, frames in runs[:3]]
        assert len(alpha) > 60 and all(alpha[:18]) and not any(alpha[-18:]), runs
        assert len(commercial) >= 27 and not any(commercial), runs
        assert len(beta) >= 30 and not any(beta[:5]) and any(beta[15:35]), runs

        preferences = api("Users/Me", token=token)["Configuration"]
        preferences.update(SubtitleLanguagePreference="eng", SubtitleMode="Always")
        api("Users/Configuration", "POST", preferences, token=token, status=204)
        updated = api("PseudoTV/Configuration")
        updated["Broadcast"]["UseViewerSubtitlePreferences"] = True
        updated["Channels"][0]["Subtitles"] = {"Mode": "Off"}
        api("PseudoTV/Configuration", "PUT", updated)
        verify_hls(native, user_id, token, items["Subtitle Alpha"], expect_captions=False)
        updated = api("PseudoTV/Configuration")
        updated["Channels"][0].pop("Subtitles")
        api("PseudoTV/Configuration", "PUT", updated)
        verify_hls(native, user_id, token, items["Subtitle Alpha"], expect_captions=True, revoke=True)
        wait("caption worker cleanup", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0, 15)
        directory = root / "cache/pseudotv-subtitles-v1"
        assert not list(directory.glob("caption-*.srt"))
        result = {"video_runs": [{"programme": name, "frames": len(frames), "caption_frames": sum(frames)}
                                  for name, frames in runs]}
        (root / "live-subtitles-result.json").write_text(json.dumps(result, indent=2) + "\n")
        print("PASS Native subtitle timing and language, filler clearing, HEVC transition, symlink exclusion, "
              "stream ownership, viewer subtitle default, explicit channel Off, captioned HLS revocation and cleanup.", flush=True)
    finally:
        if live_id:
            api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", status=204)
        if user_id:
            api("Users/" + user_id, "DELETE", status=204)
        current = api("PseudoTV/Configuration")
        original["Revision"] = current["Revision"]
        api("PseudoTV/Configuration", "PUT", original)


if __name__ == "__main__":
    run()

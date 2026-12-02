"""Qualify the plugin-owned rolling HLS output in the synthetic instance."""

import json
import re
import secrets
import sys
import time
from urllib.error import HTTPError
from urllib.parse import urlencode, urljoin, urlsplit

from smoke import admin, api, request, root, wait

native = json.loads((root / "smoke-channel.json").read_text())["native"]
saved = api("PseudoTV/Configuration")["Broadcast"]["Hls"]
users = []


def viewer():
    name, password = "PseudoTV HLS test " + secrets.token_hex(5), secrets.token_urlsafe(24)
    record = api("Users/New", "POST", {"Name": name, "Password": password})
    users.append(record["Id"])
    token = api("Users/AuthenticateByName", "POST", {"Username": name, "Pw": password}, token=None)["AccessToken"]
    return record["Id"], token


def configure(hls):
    config = api("PseudoTV/Configuration")
    config["Broadcast"]["Hls"] = hls
    api("PseudoTV/Configuration", "PUT", config)


def open_live(token):
    info = api(f"Items/{native}/PlaybackInfo", token=token)
    offer = next(source for source in info["MediaSources"] if source.get("OpenToken"))
    return api("LiveStreams/Open", "POST", {"OpenToken": offer["OpenToken"], "ItemId": native},
               token=token)["MediaSource"]["LiveStreamId"]


def reject(path, token):
    try:
        with request(path, token=token):
            raise AssertionError("A restricted HLS request served content")
    except HTTPError as error:
        if error.code not in (401, 403, 404):
            raise AssertionError(f"Unexpected HLS authorization status: {error.code}") from None


def get_playlist(path, token):
    with request(path, token=token) as result:
        assert "no-store" in result.headers.get("Cache-Control", "")
        return result.read().decode()


def diagnostics():
    return api("PseudoTV/Diagnostics")["Hls"]


def stock_segments():
    folder = root / "cache" / "transcodes"
    return {p.name for p in folder.iterdir() if p.is_file()} if folder.exists() else set()


def child(base, relative):
    return urlsplit(urljoin(base, relative)).path


try:
    viewer_id, owner = viewer()
    _, other = viewer()
    configure({**saved, "Enabled": True, "PlaylistSegments": 8, "RetentionSeconds": 10,
               "IdleTimeoutSeconds": 12, "CleanupIntervalSeconds": 1,
               "MaximumChannelMiB": 16, "MaximumTotalMiB": 32, "MinimumFreeMiB": 64})
    before = stock_segments()
    live_id = open_live(owner)
    master = f"Videos/{native}/master.m3u8?" + urlencode({"liveStreamId": live_id})
    reject(master, other)
    reject(master, None)
    began = time.monotonic()
    master_text = get_playlist(master, owner)
    assert re.search(r'CODECS="avc3\.[0-9A-F]{6},mp4a\.40\.2"', master_text)
    media_full = next(line for line in master_text.splitlines() if line and not line.startswith("#"))
    assert "/PseudoTV/Hls/" in media_full
    media = urlsplit(media_full).path
    # Only the legitimate client's returned HLS URL can carry the existing Jellyfin authentication.
    first = get_playlist(media_full, None)
    startup = time.monotonic() - began
    init = child(media, re.search(r'#EXT-X-MAP:URI="([^"]+)', first)[1])
    fragments = [child(media, line) for line in first.splitlines() if line and not line.startswith("#")]
    assert len(fragments) >= 5
    assert api(init, token=owner)[4:8] == b"ftyp"
    assert api(fragments[0], token=owner)[4:8] == b"moof"
    for endpoint in (media, init, fragments[0]):
        reject(endpoint, None)
        reject(endpoint, other)

    first_sequence = int(re.search(r"#EXT-X-MEDIA-SEQUENCE:(\d+)", first)[1])
    measurements = []
    duration = int(sys.argv[3]) if len(sys.argv) > 3 else 38
    for elapsed in range(duration):
        text = get_playlist(media, owner)
        sequence = int(re.search(r"#EXT-X-MEDIA-SEQUENCE:(\d+)", text)[1])
        cache = diagnostics()["Cache"]
        measurements.append((elapsed, sequence, cache["Segments"], cache["Bytes"]))
        assert cache["Bytes"] <= 16 * 1024 * 1024
        if elapsed > 18:
            assert cache["Segments"] <= 34, cache["Segments"]
        time.sleep(1)
    assert sequence >= first_sequence + 12 and stock_segments() <= before
    assert max(row[3] for row in measurements[-10:]) < 10 * 1024 * 1024
    assert measurements[-1][2] <= max(row[2] for row in measurements[-15:-5]) + 2
    reject(fragments[0], owner)
    current = [child(media, line) for line in text.splitlines() if line and not line.startswith("#")][-1]
    assert api(current, token=owner)[4:8] == b"moof"

    policy = api("Users/" + viewer_id)["Policy"]
    policy["EnableLiveTvAccess"] = False
    api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
    for endpoint in (master, media, init, current):
        reject(endpoint, owner)
    wait("revoked HLS cleanup", lambda: diagnostics()["ActivePlaylists"] == 0 and diagnostics()["Cache"]["Bytes"] == 0, seconds=15)

    abandoned = open_live(admin)
    abandonment = f"Videos/{native}/live.m3u8?" + urlencode({"liveStreamId": abandoned})
    get_playlist(abandonment, admin)
    wait("abandoned HLS cleanup", lambda: diagnostics()["ActivePlaylists"] == 0 and diagnostics()["Cache"]["Bytes"] == 0, seconds=25)
    (root / "bounded-hls-results.json").write_text(json.dumps({
        "SecondsToFirstMediaPlaylist": startup,
        "Measurements": measurements,
        "PeakBytes": max(row[3] for row in measurements),
        "PeakSegments": max(row[2] for row in measurements),
        "SteadyState": measurements[-10:],
    }, indent=2))
    print(f"PASS authorized HLS master, media, init and segments; cross-user, anonymous and revocation denial; "
          f"{startup:.2f} s first playlist, {duration} s rolling cache plateau, "
          f"{max(row[2] for row in measurements)} retained segments, "
          f"{max(row[3] for row in measurements)} peak bytes, idle and revocation cleanup.")
finally:
    for viewer_id in users:
        api("Users/" + viewer_id, "DELETE", status=204)
    configure(saved)

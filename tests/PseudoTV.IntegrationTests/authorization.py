"""Exercise authenticated and denied requests against known isolated fixture resources."""
import json
import secrets
import time
from http.client import IncompleteRead
from urllib.error import HTTPError
from urllib.parse import urlencode

from smoke import admin, api, refresh_guide, request, root, wait

channel = json.loads((root / "smoke-channel.json").read_text())["native"]
fixture = api("LiveTv/Programs?" + urlencode({"channelIds": channel, "limit": 1}))["Items"][0]["Id"]
users = []
restore = api("PseudoTV/Configuration")["Broadcast"]["PublishProgrammeMetadata"]
restricted_audience = False


def create(name):
    password = secrets.token_hex(24)
    username = "PseudoTV policy " + name + " " + secrets.token_hex(4)
    user = api("Users/New", "POST", {"Name": username, "Password": password})
    users.append(user["Id"])
    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
    return user["Id"], token


def policy(user, **values):
    current = api("Users/" + user)["Policy"]
    current.update(values)
    api("Users/" + user + "/Policy", "POST", current, status=204)


def denied(path, token, method="GET", data=None):
    try:
        with request(path, method, data, token) as response:
            raise AssertionError(f"{method} {path.split('?')[0]} returned {response.status} for a denied viewer")
    except HTTPError as error:
        if error.code not in (401, 403, 404):
            raise AssertionError(f"{path.split('?')[0]} returned {error.code} for a denied viewer") from None


def make_stream(token=admin):
    info = api(f"Items/{channel}/PlaybackInfo", token=token)
    source = next(source for source in info["MediaSources"] if source.get("OpenToken"))
    opened = api("LiveStreams/Open", "POST", {"OpenToken": source["OpenToken"], "ItemId": channel}, token=token)
    return opened["MediaSource"]["LiveStreamId"]


def stream_path(live):
    return f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})


try:
    authorized_id, authorized = create("authorized")
    no_live_id, no_live = create("without-tv")
    policy(no_live_id, EnableLiveTvAccess=False)
    disabled_id, disabled = create("disabled")
    policy(disabled_id, IsDisabled=True)

    assert any(item["Id"] == channel for item in api("LiveTv/Channels", token=authorized)["Items"])
    assert api(f"LiveTv/Programs/{fixture}", token=authorized)["Id"] == fixture
    for viewer in (None, no_live, disabled):
        denied("LiveTv/Channels", viewer)
        denied(f"LiveTv/Programs/{fixture}", viewer)
        denied(f"Items/{channel}/PlaybackInfo", viewer)

    for viewer in (None, authorized, no_live, disabled):
        for path in ("PseudoTV/Configuration", "PseudoTV/Diagnostics", "PseudoTV/Export/M3u", "PseudoTV/Export/Xmltv"):
            denied(path, viewer)
        denied("PseudoTV/Migration/Preview", viewer, "POST", {"ChannelsJson": "{\"channels\":[]}"})

    live = make_stream()
    try:
        denied(stream_path(live), authorized)
        denied(stream_path(live), None)
        denied("LiveStreams/Close?" + urlencode({"liveStreamId": live}), authorized, "POST")
        with request(stream_path(live)) as reader:
            sample = reader.read(188 * 128)
            assert len(sample) == 188 * 128 and sample[::188] == b"G" * 128
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)

    other_live = make_stream()
    try:
        live = make_stream(authorized)
        with request(stream_path(other_live)) as unaffected, request(stream_path(live), token=authorized) as reader:
            assert len(unaffected.read(188 * 128)) == len(reader.read(188 * 128)) == 188 * 128
            revoked = time.monotonic()
            policy(authorized_id, EnableLiveTvAccess=False)
            denied(stream_path(live), authorized)
            try:
                while time.monotonic() - revoked < 5:
                    if not reader.read(188 * 128):
                        break
                else:
                    raise AssertionError("Direct MPEG-TS stayed open after Live TV access was revoked")
            except (IncompleteRead, ConnectionResetError):
                # An aborted response can end before the chunk terminator.
                pass
            assert time.monotonic() - revoked < 5, "Direct MPEG-TS response did not close within five seconds"
            assert len(unaffected.read(188 * 128)) == 188 * 128
            assert api("PseudoTV/Diagnostics")["Streaming"]["ActiveReaders"] == 1
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": other_live}), "POST", status=204)
    policy(authorized_id, EnableLiveTvAccess=True)
    wait("revoked MPEG-TS worker cleanup", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0,
         seconds=10)
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["PublishProgrammeMetadata"] = True
    api("PseudoTV/Configuration", "PUT", latest)
    assert any(item["Name"] == "Synthetic Linear" for item in api("LiveTv/Channels", token=authorized)["Items"])

    restricted_id, restricted = create("restricted")
    policy(restricted_id, EnableAllFolders=False, EnabledFolders=[])
    restricted_audience = True
    assert api(f"LiveTv/Programs/{fixture}", token=restricted)["Name"] == "Scheduled programming"
    assert all(item["Name"] != "Synthetic Linear" for item in api("LiveTv/Channels", token=authorized)["Items"])

    parent_id, parent = create("parental")
    policy(parent_id, BlockUnratedItems=["Movie"])
    assert api(f"LiveTv/Programs/{fixture}", token=parent)["Name"] == "Scheduled programming"
    print("PASS Native TS ownership, active revocation, and administration, disabled, anonymous, Live TV and library policy matrix.", flush=True)
finally:
    for user in reversed(users):
        api("Users/" + user, "DELETE", status=204)
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["PublishProgrammeMetadata"] = restore
    api("PseudoTV/Configuration", "PUT", latest)
    if restricted_audience:
        refresh_guide()

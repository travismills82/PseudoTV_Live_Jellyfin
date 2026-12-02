"""Qualify group-owned native DVR with isolated synthetic media and account policies."""

import json
import secrets
import subprocess
import sys
import time
from contextlib import contextmanager
from datetime import datetime, timedelta, timezone
from http.client import IncompleteRead
from urllib.parse import urlencode

from smoke import api, request, root, wait

native = json.loads((root / "smoke-channel.json").read_text())["native"]
ffprobe = sys.argv[3]
destination = root / "data/data/pseudotv-recordings"
destination.mkdir(exist_ok=True)
config = api("PseudoTV/Configuration")
prior_flag = config["Broadcast"]["AllowNativeRecordings"]
native_options = api("System/Configuration/livetv")
shared_folders = config["Broadcast"]["SharedLibraryIds"]
actors = []
timers = []


def mutate_policy(user, **changes):
    policy = api("Users/" + user)["Policy"]
    policy.update(changes)
    api("Users/" + user + "/Policy", "POST", policy, status=204)


def create_actor(label, **policy):
    username = "PseudoTV DVR " + label + " " + secrets.token_hex(4)
    password = secrets.token_hex(24)
    user = api("Users/New", "POST", {"Name": username, "Password": password})["Id"]
    actors.append(user)
    if policy:
        mutate_policy(user, **policy)

    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password},
                token=None)["AccessToken"]
    return user, token


def enable_recordings(value):
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["AllowNativeRecordings"] = value
    api("PseudoTV/Configuration", "PUT", latest)


def dedicated_library():
    return next((folder for folder in api("Library/VirtualFolders")
                 if str(destination) in folder["Locations"]), None)


def next_program(delay):
    start = datetime.now(timezone.utc) + timedelta(seconds=delay)
    rows = api("LiveTv/Programs?" + urlencode({"channelIds": native, "minStartDate": start.isoformat(),
                                             "limit": 1, "sortBy": "StartDate", "sortOrder": "Ascending"}))["Items"]
    assert rows, "Isolated native guide has no upcoming programmes"
    program = rows[0]
    payload = api("LiveTv/Timers/Defaults?" + urlencode({"programId": program["Id"]}))
    payload.update({"PrePaddingSeconds": 0, "PostPaddingSeconds": 0, "IsPrePaddingRequired": False,
                    "IsPostPaddingRequired": False, "ProgramId": program["Id"], "ChannelId": native,
                    "StartDate": program["StartDate"], "EndDate": program["EndDate"]})
    return payload


def schedule(payload):
    api("LiveTv/Timers", "POST", payload, status=204)
    timer = next((item for item in api("LiveTv/Timers")["Items"] if item.get("ProgramId") == payload["ProgramId"]), None)
    assert timer, "Native DVR timer was not created"
    timers.append(timer["Id"])
    return timer


def get_timer(timer_id):
    return next((item for item in api("LiveTv/Timers")["Items"] if item["Id"] == timer_id), None)


def cancel(timer_id):
    current = get_timer(timer_id)
    if current and current.get("Status") in {"New", "InProgress"}:
        api("LiveTv/Timers/" + timer_id, "DELETE", status=204)


def reader_count():
    return api("PseudoTV/Diagnostics")["Streaming"]["ActiveReaders"]


def idle():
    workers = api("PseudoTV/Diagnostics")["Streaming"]
    return workers["ActiveReaders"] == workers["FfmpegProcesses"] == 0


def files():
    return set(destination.rglob("*.ts"))


@contextmanager
def viewer(token):
    info = api(f"Items/{native}/PlaybackInfo", token=token)
    offer = next(source for source in info["MediaSources"] if source.get("OpenToken"))
    live = api("LiveStreams/Open", "POST", {"OpenToken": offer["OpenToken"], "ItemId": native},
               token=token)["MediaSource"]["LiveStreamId"]
    try:
        direct = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})
        with request(direct, token=token) as stream:
            yield stream
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", token=token, status=204)


def assert_ts(stream):
    packet = stream.read(188)
    assert len(packet) == 188 and packet[0] == 0x47
    return packet


def check_recording_playback_plan(item, owner_token, denied_token):
    # The official Android 2.7.3 integrated player advertises MPEG-TS as
    # "mpegts", but Jellyfin 12.4 reports recording files as "ts".
    audio_codecs = "aac,ac3"
    direct = {"Type": "Video", "Container": "mpegts", "VideoCodec": "h264", "AudioCodec": audio_codecs}
    fallback = {"Type": "Video", "Container": "ts", "VideoCodec": "h264", "AudioCodec": audio_codecs,
                "Protocol": "hls", "Context": "Streaming"}
    profile = {"Name": "PseudoTV Android profile fixture", "MaxStreamingBitrate": 140000000,
               "DirectPlayProfiles": [direct], "TranscodingProfiles": [fallback]}

    def plan(device_profile, **options):
        response = api(item + "/PlaybackInfo", "POST", {"DeviceProfile": device_profile, **options}, token=owner_token)
        source, = response["MediaSources"]
        assert source["Container"] == "ts" and source["Protocol"] == "File"
        return response["PlaySessionId"], source

    api(item + "/PlaybackInfo", "POST", {"DeviceProfile": profile}, token=denied_token, status=404)
    session, source = plan(profile)
    assert source["SupportsDirectPlay"], "Native negotiation must select DirectPlay for an advertised MPEG-TS codec pair"
    source_query = {"mediaSourceId": source["Id"], "playSessionId": session}
    video = "Videos/" + item.removeprefix("Items/")
    stream = video + "/stream?" + urlencode({**source_query, "static": "true"})
    with request(stream, token=owner_token, headers={"Range": "bytes=0-187"}) as playback:
        assert playback.status == 206 and playback.headers["Content-Range"].startswith("bytes 0-187/")
        assert playback.headers.get_content_type() == "video/mp2t"
        assert playback.headers["Cache-Control"] == "private, no-store"
        assert_ts(playback)
    api(stream, token=denied_token, status=404)
    api(video + "/stream", token=owner_token, status=404)
    api(video + "/master.m3u8?" + urlencode({**source_query, "segmentContainer": "ts"}), token=owner_token, status=404)

    for field, wrong_value in (("Container", "mp4,mpegts-other"), ("Container", "-webm,MPEGTS"),
                               ("VideoCodec", "hevc"), ("AudioCodec", "opus")):
        restricted_profile = {**profile, "DirectPlayProfiles": [{**direct, field: wrong_value}]}
        assert not plan(restricted_profile)[1]["SupportsDirectPlay"], field
    assert not plan(profile, EnableDirectPlay=False)[1]["SupportsDirectPlay"]
    assert not plan(profile, MaxStreamingBitrate=64_000)[1]["SupportsDirectPlay"]

    # Aliasing must preserve constraints attached to the original name.
    width_limit = {"Condition": "LessThanEqual", "Property": "Width", "Value": "128", "IsRequired": True}
    container = {"Type": "Video", "Container": "mpegts", "Conditions": [width_limit]}
    codec = {**container, "Codec": "h264"}
    assert not plan({**profile, "ContainerProfiles": [container]})[1]["SupportsDirectPlay"]
    assert not plan({**profile, "CodecProfiles": [codec]})[1]["SupportsDirectPlay"]
    mono = {"Condition": "Equals", "Property": "AudioChannels", "Value": "1", "IsRequired": True}
    audio = {"Type": "VideoAudio", "Container": "mpegts", "Codec": "aac", "Conditions": [mono]}
    assert not plan({**profile, "CodecProfiles": [audio]})[1]["SupportsDirectPlay"]
    stereo = {**audio, "Conditions": [{**mono, "Value": "2"}]}
    assert plan({**profile, "CodecProfiles": [stereo]})[1]["SupportsDirectPlay"]
    print("PASS Completed MPEG-TS recording accepts the Android container alias and authorized static byte ranges. "
          "Unsupported capabilities and unauthorized requests remain denied.", flush=True)


try:
    settings = {**native_options, "RecordingPath": str(destination), "MovieRecordingPath": str(destination),
                "SeriesRecordingPath": str(destination)}
    api("System/Configuration/livetv", "POST", settings, status=204)
    enable_recordings(True)
    if not dedicated_library():
        query = urlencode({"name": "PseudoTV isolated recordings", "collectionType": "homevideos",
                           "paths": str(destination), "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {
            "LibraryOptions": {"EnableRealtimeMonitor": False, "EnableInternetProviders": False},
        }, status=204)
    wait("dedicated Jellyfin recording library", dedicated_library)

    manager_id, manager = create_actor("manager", EnableLiveTvManagement=True, EnableContentDeletion=True)
    standard_id, standard = create_actor("viewer", EnableLiveTvManagement=False, EnableAllFolders=False, EnabledFolders=shared_folders)
    second_admin_id, second_admin = create_actor("administrator", IsAdministrator=True, EnableLiveTvManagement=True)
    parental_id, parental = create_actor("parental administrator", IsAdministrator=True, EnableLiveTvManagement=True, MaxParentalRating=1)

    payload = next_program(100)
    api("LiveTv/Timers", "POST", payload, token=standard, status=403)
    api("LiveTv/Timers", "POST", payload, token=manager, status=404)
    api("LiveTv/Timers", "POST", payload, token=parental, status=404)
    api("LiveTv/Timers", "POST", payload, status=409)

    mutate_policy(manager_id, EnableAllFolders=False, EnabledFolders=shared_folders)
    # The parental administrator is part of the source audience. Remove the account
    # after validating its denial so it cannot affect tests that require source media.
    api("Users/" + parental_id, "DELETE", status=204)
    actors.remove(parental_id)
    api("LiveTv/SeriesTimers", "POST", payload, status=409)

    scheduled = schedule(payload)
    timer_route = "LiveTv/Timers/" + scheduled["Id"]
    api(timer_route, token=manager, status=404)
    assert api(timer_route, token=second_admin)["Id"] == scheduled["Id"]
    assert all(candidate["Id"] != scheduled["Id"] for candidate in api("LiveTv/Timers", token=manager)["Items"])
    api(timer_route, "POST", scheduled, token=manager, status=404)
    api(timer_route, "DELETE", token=manager, status=404)
    api(timer_route, "DELETE", token=second_admin, status=204)
    assert get_timer(scheduled["Id"]) is None
    print("PASS Viewer, delegated manager, parental administrator and series create policy. "
          "Administrator-group timer visibility and cancellation.", flush=True)

    pending = next_program(18)
    deferred = schedule(pending)
    prior = files()
    enable_recordings(False)
    begins = datetime.fromisoformat(pending["StartDate"].replace("Z", "+00:00"))
    wait("disabled recorder reaches timer start", lambda: datetime.now(timezone.utc) > begins + timedelta(seconds=3), seconds=55)
    assert idle() and files() == prior
    cancel(deferred["Id"])
    enable_recordings(True)
    print("PASS Recorder permission revoked before timer fire leaves no worker or output.", flush=True)

    programme = next_program(12)
    interrupted = schedule(programme)
    wait("recording starts before active revocation", lambda: reader_count() == 1, seconds=45)
    capture_route = "LiveTv/LiveRecordings/" + interrupted["ExternalId"] + "/stream"
    api(capture_route, token=manager, status=404)
    with request(capture_route, token=second_admin) as recording_stream:
        assert_ts(recording_stream)
        mutate_policy(manager_id, EnableAllFolders=True)
        api(capture_route, token=second_admin, status=404)
        wait("recording worker exits after library access changes", idle, seconds=7)
    mutate_policy(manager_id, EnableAllFolders=False, EnabledFolders=shared_folders)
    print("PASS An unsafe recording-library permission change stops a live recorder.", flush=True)

    programme = next_program(8)
    restricted = schedule(programme)
    wait("recording starts before source revocation", lambda: reader_count() == 1, seconds=40)
    capture_route = "LiveTv/LiveRecordings/" + restricted["ExternalId"] + "/stream"
    with request(capture_route) as recording_stream:
        assert_ts(recording_stream)
        mutate_policy(standard_id, EnabledFolders=[])
        wait("restricted source stops producing recorded bytes", idle, seconds=7)
    mutate_policy(standard_id, EnabledFolders=shared_folders)
    print("PASS Revoking a shared source library stops recording the restricted content.", flush=True)

    prior = files()
    programme = next_program(14)
    recording_timer = schedule(programme)
    wait("active recording", lambda: reader_count() == 1, seconds=45)
    capture_route = "LiveTv/LiveRecordings/" + recording_timer["ExternalId"] + "/stream"
    with viewer(standard) as live_stream:
        assert_ts(live_stream)
        wait("two isolated readers for viewer and recorder", lambda: reader_count() == 2, seconds=6)
        api(capture_route, token=standard, status=404)
        api(capture_route, token=manager, status=404)
        api(capture_route, token=None, status=404)
        with request(capture_route, token=second_admin) as active_file:
            assert_ts(active_file)
            started = time.monotonic()
            mutate_policy(second_admin_id, EnableLiveTvAccess=False)
            try:
                api(capture_route, token=second_admin, status=404)
                try:
                    while active_file.read1(65536):
                        assert time.monotonic() - started < 7, "Revoked HTTP reader kept receiving data"
                except (ConnectionResetError, IncompleteRead):
                    # Kestrel aborts a protected active response when the current user loses access.
                    pass
                assert time.monotonic() - started < 7, "Revoked HTTP reader did not close promptly"
                assert reader_count() == 2
                assert_ts(live_stream)
            finally:
                mutate_policy(second_admin_id, EnableLiveTvAccess=True)

    def complete():
        recorded = [path for path in files() - prior if path.stat().st_size > 65536]
        return recorded[0] if recorded and idle() else None

    recording = wait("scheduled native recording completion", complete, seconds=55)
    metadata = json.loads(subprocess.check_output(
        [ffprobe, "-v", "error", "-show_format", "-show_streams", "-of", "json", str(recording)],
    ))
    assert {stream["codec_name"] for stream in metadata["streams"]} == {"h264", "aac"}
    duration = float(metadata["format"]["duration"])
    assert 15 < duration < 26, duration
    api("Library/Refresh", "POST", status=204)

    def indexed_recording():
        result = api("LiveTv/Recordings?limit=50&fields=Path")["Items"]
        return next((item for item in result if item.get("Path") == str(recording)), None)

    completed = wait("completed recording in Jellyfin", indexed_recording, seconds=60)
    completed_id = completed["Id"]
    item = "Items/" + completed_id
    recorded = "LiveTv/Recordings/" + completed_id
    direct = "Videos/" + completed_id + "/stream.ts?static=true"
    for denied in (manager, standard):
        api(recorded, token=denied, status=404)
        api(item + "/PlaybackInfo", token=denied, status=404)
        api(item + "/Download", token=denied, status=404)
        api(direct, token=denied, status=404)
    api(item + "/Images/Primary", token=None, status=404)
    api(recorded, "DELETE", token=manager, status=404)
    api(item, "DELETE", token=manager, status=404)
    api("Items?" + urlencode({"ids": completed_id}), "DELETE", token=manager, status=404)
    with request(direct, token=second_admin) as playback:
        packet = assert_ts(playback)
    with request(item + "/Download", token=second_admin) as downloaded:
        assert downloaded.read(188) == packet
    assert all(candidate["Id"] != completed_id for candidate in api("LiveTv/Recordings", token=manager)["Items"])
    check_recording_playback_plan(item, second_admin, manager)

    # A recording does not retroactively lose the frames it has saved. The current
    # reader must still meet the policy before each new request.
    mutate_policy(second_admin_id, EnableLiveTvAccess=False)
    api(item + "/Download", token=second_admin, status=404)
    api(direct, token=second_admin, status=404)
    mutate_policy(second_admin_id, EnableLiveTvAccess=True, EnableAllFolders=False, EnabledFolders=[dedicated_library()["ItemId"]])
    api(item + "/Download", token=second_admin, status=404)
    api(direct, token=second_admin, status=404)
    mutate_policy(second_admin_id, EnableAllFolders=True, EnabledFolders=[], MaxParentalRating=1)
    api(item + "/Download", token=second_admin, status=404)
    api(direct, token=second_admin, status=404)
    mutate_policy(second_admin_id, MaxParentalRating=None, EnableAllChannels=False, EnabledChannels=[])
    api(direct, token=second_admin, status=404)
    mutate_policy(second_admin_id, EnableAllChannels=True, IsAdministrator=False, EnableAllFolders=False, EnabledFolders=shared_folders)
    api(recorded, token=second_admin, status=404)
    assert recording.is_file()
    api(item, "DELETE", status=204)
    wait("authorized administrator deletes the isolated recording", lambda: not recording.exists(), seconds=10)
    print(f"PASS Jellyfin DVR recorded the scheduled synthetic programme ({duration:.2f} s, H.264/AAC).")
    print("PASS Concurrent viewing, active response revocation, recorded playback and download, "
          "administrator removal, and completed-recording revocation for live TV, folder, rating, channel and role changes.")
finally:
    for timer_id in timers:
        cancel(timer_id)
    for user in reversed(actors):
        api("Users/" + user, "DELETE", status=204)
    enable_recordings(prior_flag)
    api("System/Configuration/livetv", "POST", native_options, status=204)

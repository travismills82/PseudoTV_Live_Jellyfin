"""Record one synthetic programme through Jellyfin's built-in DVR."""
import json
import secrets
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from urllib.parse import urlencode

from smoke import api, request, root, wait

native = json.loads((root / "smoke-channel.json").read_text())["native"]
ffprobe = sys.argv[3]
destination = root / "data/data/pseudotv-recordings"
destination.mkdir(exist_ok=True)
prior = {str(path) for path in destination.rglob("*.ts")}
config = api("PseudoTV/Configuration")
prior_flag = config["Broadcast"]["AllowNativeRecordings"]
native_options = api("System/Configuration/livetv")
timer = None
viewer_id = None
try:
    settings = {**native_options, "RecordingPath": str(destination), "MovieRecordingPath": str(destination),
                "SeriesRecordingPath": str(destination)}
    api("System/Configuration/livetv", "POST", settings, status=204)
    config["Broadcast"]["AllowNativeRecordings"] = True
    api("PseudoTV/Configuration", "PUT", config)
    def dedicated_library():
        return next((folder for folder in api("Library/VirtualFolders")
                     if str(destination) in folder["Locations"]), None)

    if not dedicated_library():
        query = urlencode({"name": "PseudoTV isolated recordings", "collectionType": "homevideos",
                           "paths": str(destination), "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {
            "LibraryOptions": {"EnableRealtimeMonitor": False, "EnableInternetProviders": False},
        }, status=204)
    wait("dedicated Jellyfin recording library", dedicated_library)

    start = datetime.now(timezone.utc) + timedelta(seconds=25)
    rows = api("LiveTv/Programs?" + urlencode({"channelIds": native, "minStartDate": start.isoformat(),
                                             "limit": 4, "sortBy": "StartDate", "sortOrder": "Ascending"}))["Items"]
    assert rows
    program = rows[0]
    payload = api("LiveTv/Timers/Defaults?" + urlencode({"programId": program["Id"]}))
    payload.update({"PrePaddingSeconds": 0, "PostPaddingSeconds": 0, "IsPrePaddingRequired": False,
                    "IsPostPaddingRequired": False, "ProgramId": program["Id"], "ChannelId": native,
                    "StartDate": program["StartDate"], "EndDate": program["EndDate"]})
    username = "PseudoTV DVR viewer " + secrets.token_hex(5)
    password = secrets.token_hex(24)
    viewer = api("Users/New", "POST", {"Name": username, "Password": password})
    viewer_id = viewer["Id"]
    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
    policy = api("Users/" + viewer_id)["Policy"]
    policy["EnableLiveTvManagement"] = True
    api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
    api("LiveTv/Timers", "POST", payload, token=token, status=404)
    api("LiveTv/Timers", "POST", payload, status=409)

    policy.update({"EnableAllFolders": False, "EnabledFolders": config["Broadcast"]["SharedLibraryIds"]})
    api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
    api("LiveTv/Timers", "POST", payload, status=204)
    timer = next((item for item in api("LiveTv/Timers")["Items"] if item.get("ProgramId") == program["Id"]), None)
    assert timer, "Native DVR timer was not created"
    api("LiveTv/Timers/" + timer["Id"], token=token, status=404)
    assert all(candidate["Id"] != timer["Id"] for candidate in api("LiveTv/Timers", token=token)["Items"])

    def active():
        return api("PseudoTV/Diagnostics")["Streaming"]["ActiveReaders"] == 1

    wait("active recording", active, seconds=55)
    timer_id = timer["ExternalId"]
    capture_route = "LiveTv/LiveRecordings/" + timer_id + "/stream"
    api(capture_route, token=token, status=404)
    api(capture_route, token=None, status=404)
    with request(capture_route) as active_file:
        packet = active_file.read(188)
        assert len(packet) == 188 and packet[0] == 0x47

    def complete():
        files = [path for path in destination.rglob("*.ts") if str(path) not in prior and path.stat().st_size > 65536]
        workers = api("PseudoTV/Diagnostics")["Streaming"]
        return files[0] if files and workers["ActiveReaders"] == workers["FfmpegProcesses"] == 0 else None

    recording = wait("the scheduled native recording to finish", complete, seconds=65)
    result = json.loads(subprocess.check_output(
        [ffprobe, "-v", "error", "-show_format", "-show_streams", "-of", "json", str(recording)],
    ))
    assert {stream["codec_name"] for stream in result["streams"]} == {"h264", "aac"}
    duration = float(result["format"]["duration"])
    assert 15 < duration < 26, duration
    api("Library/Refresh", "POST", status=204)

    def indexed_recording():
        result = api("LiveTv/Recordings?limit=30&fields=Path")["Items"]
        return next((item for item in result if item.get("Path") == str(recording)), None)

    completed = wait("completed recording in Jellyfin", indexed_recording, seconds=60)
    completed_id = completed["Id"]
    api("LiveTv/Recordings/" + completed_id, token=token, status=404)
    api("Items/" + completed_id + "/PlaybackInfo", token=token, status=404)
    api("Items/" + completed_id + "/Download", token=token, status=404)
    api("Items/" + completed_id + "/Images/Primary", token=None, status=404)
    direct = "Videos/" + completed_id + "/stream.ts?static=true"
    api(direct, token=token, status=404)
    with request(direct) as playback:
        packet = playback.read(188)
        assert len(packet) == 188 and packet[0] == 0x47
    with request("Items/" + completed_id + "/Download") as downloaded:
        assert downloaded.read(188) == packet
    assert all(item["Id"] != completed_id for item in api("LiveTv/Recordings", token=token)["Items"])
    print(f"PASS Jellyfin DVR recorded the scheduled synthetic programme ({duration:.2f} s, H.264/AAC).")
    print("PASS Dedicated recording ACL and administrator ownership for timer scheduling, active bytes, recorded metadata and download.")
finally:
    if timer is not None:
        current = next((item for item in api("LiveTv/Timers")["Items"] if item["Id"] == timer["Id"]), None)
        if current and current.get("Status") in {"New", "InProgress"}:
            api("LiveTv/Timers/" + timer["Id"], "DELETE", status=204)
    if viewer_id is not None:
        api("Users/" + viewer_id, "DELETE", status=204)
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["AllowNativeRecordings"] = prior_flag
    api("PseudoTV/Configuration", "PUT", latest)
    api("System/Configuration/livetv", "POST", native_options, status=204)

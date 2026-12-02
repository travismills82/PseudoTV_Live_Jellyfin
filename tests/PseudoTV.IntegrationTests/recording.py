"""Record one synthetic programme through Jellyfin's built-in DVR."""
import json
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from urllib.parse import urlencode

from smoke import api, root, wait

native = json.loads((root / "smoke-channel.json").read_text())["native"]
ffprobe = sys.argv[3]
destination = root / "recording-fixtures"
destination.mkdir(exist_ok=True)
prior = {str(path) for path in destination.rglob("*.ts")}
config = api("PseudoTV/Configuration")
prior_flag = config["Broadcast"]["AllowNativeRecordings"]
native_options = api("System/Configuration/livetv")
timer = None
try:
    settings = {**native_options, "RecordingPath": str(destination), "MovieRecordingPath": str(destination),
                "SeriesRecordingPath": str(destination)}
    api("System/Configuration/livetv", "POST", settings, status=204)
    config["Broadcast"]["AllowNativeRecordings"] = True
    api("PseudoTV/Configuration", "PUT", config)
    start = datetime.now(timezone.utc) + timedelta(seconds=10)
    rows = api("LiveTv/Programs?" + urlencode({"channelIds": native, "minStartDate": start.isoformat(),
                                             "limit": 4, "sortBy": "StartDate", "sortOrder": "Ascending"}))["Items"]
    assert rows
    program = rows[0]
    payload = api("LiveTv/Timers/Defaults?" + urlencode({"programId": program["Id"]}))
    payload.update({"PrePaddingSeconds": 0, "PostPaddingSeconds": 0, "IsPrePaddingRequired": False,
                    "IsPostPaddingRequired": False, "ProgramId": program["Id"], "ChannelId": native,
                    "StartDate": program["StartDate"], "EndDate": program["EndDate"]})
    api("LiveTv/Timers", "POST", payload, status=204)
    timer = next((item for item in api("LiveTv/Timers")["Items"] if item.get("ProgramId") == program["Id"]), None)
    assert timer, "Native DVR timer was not created"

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
    print(f"PASS Jellyfin DVR recorded the scheduled synthetic programme ({duration:.2f} s, H.264/AAC).")
finally:
    if timer is not None:
        current = next((item for item in api("LiveTv/Timers")["Items"] if item["Id"] == timer["Id"]), None)
        if current and current.get("Status") in {"New", "InProgress"}:
            api("LiveTv/Timers/" + timer["Id"], "DELETE", status=204)
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["AllowNativeRecordings"] = prior_flag
    api("PseudoTV/Configuration", "PUT", latest)
    api("System/Configuration/livetv", "POST", native_options, status=204)

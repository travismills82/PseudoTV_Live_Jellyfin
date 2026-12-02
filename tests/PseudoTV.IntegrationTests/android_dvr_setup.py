"""Prepare or restore a synthetic DVR fixture for stock physical Android."""

import argparse
import json
import os
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import urlencode

from smoke import api, root, wait


def require_isolation():
    port = int(sys.argv[2])
    assert 10240 <= port <= 65535 and port not in (18096, 18496)
    pid = (root / "server.pid").read_text().strip()
    args = (Path("/proc") / pid / "cmdline").read_bytes().split(b"\0")
    assert os.fsencode(f"--datadir={root / 'data'}") in args
    assert api("PseudoTV/Diagnostics")["BroadcastEnabled"]
    assert (root / "accuracy-channels.json").is_file()


def set_recording(value):
    settings = api("PseudoTV/Configuration")
    settings["Broadcast"]["AllowNativeRecordings"] = value
    api("PseudoTV/Configuration", "PUT", settings)


def prepare(backup):
    os.umask(0o077)
    with backup.open("x") as output:
        json.dump({"live_tv": api("System/Configuration/livetv"),
                   "enabled": api("PseudoTV/Configuration")["Broadcast"]["AllowNativeRecordings"]}, output)
    scope = root / "data/data/pseudotv-recordings"
    assert scope.resolve() == scope
    scope.mkdir(exist_ok=True)
    options = json.loads(backup.read_text())["live_tv"]
    options.update({field: str(scope) for field in ("RecordingPath", "MovieRecordingPath", "SeriesRecordingPath")})
    api("System/Configuration/livetv", "POST", options, status=204)
    set_recording(True)
    fixture = json.loads((root / "accuracy-channels.json").read_text())
    channel = next(c["native"] for c in fixture["channels"] if c["number"] == 873)

    soon = datetime.now(timezone.utc) + timedelta(seconds=15)
    path = "LiveTv/Programs?" + urlencode({"channelIds": channel, "minStartDate": soon.isoformat(),
                                            "limit": 3, "sortBy": "StartDate", "sortOrder": "Ascending"})
    expected = api(path)["Items"][0]
    timer = api("LiveTv/Timers/Defaults?" + urlencode({"programId": expected["Id"]}))
    timer.update({"ChannelId": channel, "ProgramId": expected["Id"], "StartDate": expected["StartDate"],
                  "EndDate": expected["EndDate"], "PrePaddingSeconds": 0, "PostPaddingSeconds": 0})
    previous = {file.name for file in scope.rglob("*.ts")}
    api("LiveTv/Timers", "POST", timer, status=204)
    print("Scheduled an administrator-owned recording of the synthetic movie.", flush=True)

    def capture():
        for file in scope.rglob("*.ts"):
            if file.name not in previous and file.stat().st_size > 65536:
                if api("PseudoTV/Diagnostics")["Streaming"]["ActiveReaders"] == 0:
                    return file
        return None

    recorded = wait("the synthetic Android recording", capture, seconds=95)
    api("Library/Refresh", "POST", status=204)

    def indexed():
        for item in api("LiveTv/Recordings?limit=30&fields=Path")["Items"]:
            if item.get("Path") == str(recorded):
                return item
        return None

    result = wait("the recording in the native Android library", indexed, seconds=90)
    print(json.dumps({"id": result["Id"], "name": result["Name"]}), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root")
    parser.add_argument("port")
    parser.add_argument("settings_backup", type=Path)
    parser.add_argument("--restore", action="store_true")
    args = parser.parse_args()
    require_isolation()
    if args.restore:
        before = json.loads(args.settings_backup.read_text())
        set_recording(before["enabled"])
        api("System/Configuration/livetv", "POST", before["live_tv"], status=204)
        print("Restored the isolated recording settings.")
    else:
        prepare(args.settings_backup)

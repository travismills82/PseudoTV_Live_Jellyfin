"""Read one native station continuously and record bounded evidence."""
import json
import sys
import time
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlencode

from smoke import api, request, root, wait

seconds = int(sys.argv[3])
evidence = Path(sys.argv[4])
report = evidence / "endurance.result.json"
observations = evidence / "endurance.samples.jsonl"
channel = json.loads((root / "smoke-channel.json").read_text())["native"]

if not 1 <= seconds <= 86400:
    raise ValueError("Duration must be in 1 to 86400 seconds")

evidence.mkdir(parents=True, exist_ok=True)
if report.exists() or observations.exists():
    raise FileExistsError("Select a new output directory for each endurance run")


def record(path, value, mode):
    with path.open(mode, encoding="utf-8") as output:
        output.write(json.dumps(value) + "\n")


def stamp():
    return datetime.now(timezone.utc).isoformat()


def clean():
    diagnostics = api("PseudoTV/Diagnostics")["Streaming"]
    return all(diagnostics[key] == 0 for key in ("Reservations", "ActiveReaders", "FfmpegProcesses"))


info = api(f"Items/{channel}/PlaybackInfo")
source = next(item for item in info["MediaSources"] if item.get("OpenToken"))
opened = api("LiveStreams/Open", "POST", {"OpenToken": source["OpenToken"], "ItemId": channel})["MediaSource"]
live_id = opened["LiveStreamId"]
url = f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})
started = time.monotonic()
next_sample = started
total = 0
maximum_read_latency = 0.0
start = stamp()
state = {"status": "FAIL", "requested_seconds": seconds, "started_utc": start}
try:
    with request(url) as stream:
        while time.monotonic() - started < seconds:
            begin_read = time.monotonic()
            chunk = stream.read(188 * 128)
            if len(chunk) != 188 * 128 or chunk[::188] != b"G" * 128:
                raise ValueError("MPEG-TS ended or lost packet alignment")
            now = time.monotonic()
            total += len(chunk)
            maximum_read_latency = max(maximum_read_latency, now - begin_read)
            if now >= next_sample:
                diag = api("PseudoTV/Diagnostics")
                if diag["Streaming"]["ActiveReaders"] != 1 or diag["Streaming"]["FfmpegProcesses"] not in (0, 1):
                    raise RuntimeError("Expected one reader and at most one PseudoTV FFmpeg worker")
                record(observations, {"time_utc": stamp(), "elapsed_seconds": round(now - started, 3),
                                      "bytes": total, "processes": diag["Streaming"]["FfmpegProcesses"]}, "a")
                next_sample = now + 300
    wait("all tuner reservations and workers to close", lambda: clean(), seconds=25)
    state["status"] = "PASS"
except Exception as error:
    state["error"] = type(error).__name__
    raise
finally:
    state.update({"finished_utc": stamp(), "elapsed_seconds": round(time.monotonic() - started, 3),
                  "bytes": total, "max_read_seconds": round(maximum_read_latency, 3)})
    record(report, state, "x")
    api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", status=204)

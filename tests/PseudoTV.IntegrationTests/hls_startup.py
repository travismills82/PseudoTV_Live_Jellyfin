"""Verify that a valid programme with delayed audio starts without a fallback slate."""

from datetime import datetime, timedelta, timezone
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from urllib.parse import urlencode, urljoin, urlsplit
from uuid import UUID

from autotune_lifecycle import require_isolation, source_id
from smoke import api, refresh_guide, root, wait


ffmpeg = sys.argv[3]
station = "596a24fa-f02e-47e1-993d-fc43e46cff02"
station_number = 601


def tune():
    native = next(channel["Id"] for channel in api("LiveTv/Channels")["Items"]
                  if str(channel["ChannelNumber"]) == str(station_number))
    options = api(f"Items/{native}/PlaybackInfo")["MediaSources"]
    token = next(source["OpenToken"] for source in options if source.get("OpenToken"))

    # Tune near a programme boundary so the eight-second audio delay is still ahead of the seek point.
    now = datetime.now(timezone.utc)
    preview = api(f"PseudoTV/Preview/{station}?hours=1")
    start = next(datetime.fromisoformat(slot["Start"]) for slot in preview
                 if datetime.fromisoformat(slot["Start"]) > now + timedelta(seconds=1))
    time.sleep(max(0, (start - datetime.now(timezone.utc)).total_seconds() + 0.1))

    began = time.monotonic()
    opened = api("LiveStreams/Open", "POST", {"OpenToken": token, "ItemId": native})
    live = opened["MediaSource"]["LiveStreamId"]
    try:
        master = api(f"Videos/{native}/master.m3u8?" + urlencode({"liveStreamId": live})).decode()
        media = urlsplit(next(line for line in master.splitlines() if line and not line.startswith("#"))).path
        playlist = api(media).decode()
        init = re.search(r'#EXT-X-MAP:URI="([^"]+)', playlist)[1]
        fragment = next(line for line in playlist.splitlines() if line and not line.startswith("#"))
        sample = api(urlsplit(urljoin(media, init)).path) + api(urlsplit(urljoin(media, fragment)).path)
        frame = subprocess.run(
            [ffmpeg, "-v", "error", "-xerror", "-f", "mov", "-i", "pipe:0", "-map", "0:v:0",
             "-frames:v", "1", "-vf", "scale=32:18", "-pix_fmt", "rgb24", "-f", "rawvideo", "-threads", "1", "pipe:1"],
            input=sample, capture_output=True, check=True, timeout=12).stdout
        assert len(frame) == 32 * 18 * 3
        distinct_colors = len({frame[index:index + 3] for index in range(0, len(frame), 3)})
        elapsed = time.monotonic() - began
        assert distinct_colors > 16, "Delayed audio triggered a fallback slate instead of the scheduled video"
        print(f"PASS Native HLS decoded delayed-audio programme video in {elapsed:.2f} s.", flush=True)
    finally:
        api("LiveStreams/Close?" + urlencode({"liveStreamId": live}), "POST", status=204)
        wait("the delayed-audio stream to close", lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0,
             seconds=15)


def exercise(directory, previous):
    path = directory / "PseudoTV delayed audio fixture (2026).mkv"
    subprocess.run(
        [ffmpeg, "-nostdin", "-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=30",
         "-itsoffset", "8", "-f", "lavfi", "-i", "sine=frequency=550:sample_rate=48000", "-map", "0:v:0", "-map", "1:a:0",
         "-t", "32", "-c:v", "libx264", "-preset", "ultrafast", "-g", "30", "-threads:v", "2", "-c:a", "aac", str(path)],
        check=True, timeout=30)
    name = f"PseudoTV delayed audio {directory.name}"
    library_query = urlencode({"name": name, "collectionType": "movies", "paths": str(directory), "refreshLibrary": "true"})
    api("Library/VirtualFolders?" + library_query, "POST", {"LibraryOptions": {
        "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
        "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
    }}, status=204)
    try:
        library = wait("the isolated delayed-audio library", lambda: source_id(name))
        items_query = "PseudoTV/Items?" + urlencode({"libraryId": library})
        item = wait("PseudoTV to index the delayed-audio episode", lambda: next(iter(api(items_query)["Items"]), None))
        config = api("PseudoTV/Configuration")
        config.update({
            "Channels": [{
                "Id": station, "Number": station_number, "Name": "Delayed audio station",
                "Sources": {"ItemIds": [str(UUID(item["Id"]))]},
            }],
            "RefreshAutomaticChannels": False, "PublishGuideOnLineupRefresh": False,
            "Schedule": {**config["Schedule"], "GuideDays": 1, "ProtectedMinutes": 0,
                         "HistoryHours": 0, "MaximumEntriesPerChannel": 500},
            "Broadcast": {**config["Broadcast"], "Enabled": True, "SharedLibraryIds": [library], "AllowNativeRecordings": False,
                          "Width": 320, "Height": 180, "HardwareAcceleration": "Software", "Deinterlace": False,
                          "Hls": {**config["Broadcast"]["Hls"], "Enabled": True}},
        })
        api("PseudoTV/Configuration", "PUT", config)
        refresh_guide()
        tune()
    finally:
        previous["Revision"] = api("PseudoTV/Configuration")["Revision"]
        api("PseudoTV/Configuration", "PUT", previous)
        delete = urlencode({"name": name, "refreshLibrary": "false"})
        api("Library/VirtualFolders?" + delete, "DELETE", status=204)
        refresh_guide()


if __name__ == "__main__":
    require_isolation()
    previous = api("PseudoTV/Configuration")
    with tempfile.TemporaryDirectory(prefix="hls-startup-", dir=root) as directory:
        exercise(Path(directory), previous)

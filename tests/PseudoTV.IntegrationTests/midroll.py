"""Decode the lead-in, filler and resumed source during a real scheduled mid-roll."""

import json
import sys
import time
from urllib.parse import urlencode
from uuid import UUID

from accuracy_markers import CLIPS, generate
from accuracy_probe import capture, schedule
from android_dvr_setup import require_isolation
from smoke import api, refresh_guide, root, wait


def run(ffmpeg):
    require_isolation()
    previous = api("PseudoTV/Configuration")
    native_fixture = json.loads((root / "accuracy-channels.json").read_text())
    library_path = root / "accuracy-media/midroll"
    library_name = "PseudoTV Mid-roll Synthetic"
    station_number = 874
    station_id = str(UUID(int=station_number))

    assert not any(c["Number"] == station_number for c in previous["Channels"])
    assert not any(f["Name"] == library_name for f in api("Library/VirtualFolders"))
    _, _, size, rate, video, audio, _ = CLIPS[1]
    movie = ("Accuracy Mid-roll Feature (2026).mkv", "Accuracy Mid-roll Feature", size, rate, video, audio, 76)
    # The decoder checks each source's clock against the asset's known duration.
    CLIPS[1] = movie
    generate(library_path, ffmpeg, {1: movie})
    query = urlencode({"name": library_name, "collectionType": "movies", "paths": library_path,
                       "refreshLibrary": "true"})
    api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
        "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
        "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
    }}, status=204)

    def indexed():
        for library in api("PseudoTV/Sources")["Sources"]:
            if library["Name"] == library_name:
                items = api("PseudoTV/Items?" + urlencode({"libraryId": library["Id"]}))["Items"]
                if items:
                    return library["Id"], items[0]["Id"]
        return None

    library, feature = wait("indexed mid-roll feature", indexed)
    filler = next(item_id for item_id, clip in native_fixture["clips"].items() if clip == 3)
    config = api("PseudoTV/Configuration")
    config["Broadcast"]["SharedLibraryIds"].append(library)
    config["Channels"].append({
        "Id": station_id, "Name": "Accuracy Mid-roll", "Number": station_number,
        "Sources": {"ItemIds": [feature]}, "Rules": {"Order": "Sequential", "Fillers": {
            "MidRollAfterMinutes": 1,
            "Pools": [{"Position": "MidRoll", "Sources": {"ItemIds": [filler]}, "MaximumSeconds": 10}],
        }},
    })

    try:
        api("PseudoTV/Configuration", "PUT", config)
        refresh_guide()
        native = wait("mid-roll native channel", lambda: next(
            (c["Id"] for c in api("LiveTv/Channels")["Items"] if c["ChannelNumber"] == str(station_number)), None))
        slots = schedule(station_id, {feature: 1, filler: 3})
        now = time.time()
        where = next(index for index, item in enumerate(slots)
                     if item["media"] == 3 and item["start"] > now + 6)
        lead, advert, resumed = slots[where - 1:where + 2]
        assert (lead["media"], advert["media"], resumed["media"]) == (1, 3, 1)
        assert lead["end"] == advert["start"] and advert["end"] == resumed["start"]
        assert resumed["offset"] == 60
        delay = advert["start"] - time.time() - 5
        assert 0 < delay < 100, "The next synthetic break is outside the test horizon"
        time.sleep(delay)
        _, _, _, _, _, frames, _ = capture(ffmpeg, native, 19)
        changes = []
        for pts, _, marker in frames:
            if marker and (not changes or changes[-1][1] != marker[0]):
                changes.append((pts, *marker))

        initial, bumper, resumed = changes[:3]
        assert (initial[1], bumper[1], resumed[1]) == (1, 3, 1), changes
        assert 53 <= initial[2] < 59 and bumper[2] < 1 and 60 <= resumed[2] < 61, changes
        assert abs((resumed[0] - bumper[0]) - (advert["end"] - advert["start"])) < 0.6, changes
        (root / "midroll-evidence.json").write_text(json.dumps({
            "first_feature_seconds": initial[2], "first_filler_seconds": bumper[2],
            "resumed_feature_seconds": resumed[2], "filler_pts_duration": resumed[0] - bumper[0],
        }, indent=2) + "\n")
        print(f"PASS native mid-roll decoded feature -> filler -> same feature at {resumed[2]:.3f} s.")
    finally:
        current = api("PseudoTV/Configuration")
        for key in ("Channels", "Broadcast"):
            current[key] = previous[key]
        api("PseudoTV/Configuration", "PUT", current)


if __name__ == "__main__":
    run(sys.argv[3])

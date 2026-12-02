"""Set up instrumented mixed-media native channels inside a synthetic test instance."""

import json
import sys
from urllib.parse import urlencode
from uuid import UUID

from accuracy_markers import generate
from smoke import api, refresh_guide, root, wait


LIBRARIES = {
    1: ("movies", "Accuracy Movies", "movies", ("Movie",)),
    2: ("television", "Accuracy Television", "tvshows", ("Series", "Season", "Episode")),
    3: ("fillers", "Accuracy Fillers", "movies", ("Movie",)),
}
CHANNELS = {
    871: ("Accuracy Movies and Episodes", (1, 2), False),
    872: ("Accuracy Commercial Breaks", (1, 2), True),
    873: ("Accuracy Movie Loop", (1,), False),
}


def configure():
    streaming = api("PseudoTV/Diagnostics")["Streaming"]
    assert streaming["Reservations"] == streaming["ActiveReaders"] == streaming["FfmpegProcesses"] == 0
    fixture = root / "accuracy-media"
    assert fixture.resolve() == fixture, "Refusing a redirected fixture directory"
    generate(fixture, sys.argv[3])
    folders = {folder["Name"]: folder for folder in api("Library/VirtualFolders")}
    for folder, name, kind, metadata_types in LIBRARIES.values():
        location = str(fixture / folder)
        if name in folders:
            assert folders[name]["Locations"] == [location], "Require an isolated fixture library"
            continue
        query = urlencode({"name": name, "collectionType": kind, "paths": location, "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {
            "LibraryOptions": {"EnableRealtimeMonitor": False, "EnableInternetProviders": False,
                               "TypeOptions": [{"Type": t, "MetadataFetchers": [], "ImageFetchers": []}
                                               for t in metadata_types]},
        }, status=204)

    def sources():
        result = {entry["Name"]: entry["Id"] for entry in api("PseudoTV/Sources")["Sources"]
                  if entry["Kind"] == "Library"}
        return {clip: result[info[1]] for clip, info in LIBRARIES.items()} if all(
            info[1] in result for info in LIBRARIES.values()
        ) else None

    libraries = wait("instrumented libraries", sources)

    def only_item(library):
        entries = api("PseudoTV/Items?" + urlencode({"libraryId": library}))["Items"]
        return entries[0] if len(entries) == 1 else None

    items = {clip: wait(f"instrumented item {clip}", lambda: only_item(library)) for clip, library in libraries.items()}
    assert items[1]["Kind"] == "Movie" and items[2]["Kind"] == "Episode"
    config = api("PseudoTV/Configuration")
    existing = [entry for entry in config["Channels"] if entry["Number"] in CHANNELS]
    assert all(UUID(entry["Id"]) == UUID(int=entry["Number"]) for entry in existing), "An accuracy channel number is already in use"
    config["Channels"] = [entry for entry in config["Channels"] if entry not in existing]
    for number, (name, clips, with_filler) in CHANNELS.items():
        rules = {"Order": "Sequential"}
        if with_filler:
            rules["Fillers"] = {"Pools": [{
                "Sources": {"ItemIds": [items[3]["Id"]]}, "Position": "PostRoll", "MaximumSeconds": 10,
            }]}
        config["Channels"].append({"Id": str(UUID(int=number)), "Number": number, "Name": name,
                                   "Sources": {"ItemIds": [items[clip]["Id"] for clip in clips]},
                                   "Rules": rules})
    config["Schedule"].update({"GuideDays": 1, "ProtectedMinutes": 0, "MaximumEntriesPerChannel": 600})
    broadcast = config["Broadcast"]
    broadcast.update({"Enabled": True, "PublishProgrammeMetadata": True, "Width": 640, "Height": 360,
                      "FramesPerSecond": 30, "HardwareAcceleration": "Software", "VideoBitrateKbps": 1200,
                      "SharedLibraryIds": list(dict.fromkeys([*broadcast["SharedLibraryIds"], *libraries.values()]))})
    api("PseudoTV/Configuration", "PUT", config)
    refresh_guide()

    def native_channels():
        rows = {int(channel["ChannelNumber"]): channel["Id"] for channel in api("LiveTv/Channels")["Items"]
                if str(channel.get("ChannelNumber", "")).isdigit()}
        return {number: rows[number] for number in CHANNELS} if all(number in rows for number in CHANNELS) else None

    native = wait("instrumented native channels", native_channels)
    out = {"channels": [{"number": number, "configured": str(UUID(int=number)), "native": native[number]}
                        for number in CHANNELS],
           "clips": {item["Id"]: clip for clip, item in items.items()}}
    (root / "accuracy-channels.json").write_text(json.dumps(out, indent=2) + "\n")
    print("PASS instrumented native channels 871–873 (movie, episode and post-roll filler)", flush=True)


if __name__ == "__main__":
    configure()

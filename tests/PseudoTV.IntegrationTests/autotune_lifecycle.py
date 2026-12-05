"""Exercise automatic growth after adding media to an isolated Jellyfin library."""

import os
import subprocess
import tempfile
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlencode
from uuid import UUID

from smoke import api, port, refresh_guide, root, wait


GENRE = "PseudoTV Lifecycle Genre"
MANUAL_ID = "870d9d0d-a8e6-41ab-8191-567f8d485c99"


def require_isolation():
    assert 10240 <= port <= 65535, "Require a dedicated test port"
    assert root.name == ".test-server" and root.resolve() == root, "Require a synthetic test root"
    pid = (root / "server.pid").read_text().strip()
    assert pid.isdecimal()
    command = (Path("/proc") / pid / "cmdline").read_bytes().split(b"\0")
    assert os.fsencode(f"--datadir={root / 'data'}") in command
    assert Path(api("System/Info")["ProgramDataPath"]).resolve() == root / "data"


def movie(directory, name, seconds=300):
    source = root / "media" / "PseudoTV Fixture A (2026).mkv"
    assert source.is_file() and source.resolve() == source
    destination = directory / f"{name} (2026).mkv"
    ffmpeg = os.environ.get("PSEUDOTV_FFMPEG", "/usr/lib/jellyfin-ffmpeg/ffmpeg")
    subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-n", "-stream_loop", "-1", "-i", str(source),
                    "-t", str(seconds), "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", str(destination)],
                   check=True, timeout=45)
    return destination


def jellyfin_movie(path, library):
    query = urlencode({"parentId": library, "recursive": "true", "fields": "Path,Genres", "includeItemTypes": "Movie"})
    for candidate in api("Items?" + query)["Items"]:
        if candidate.get("Path") == str(path) and candidate.get("RunTimeTicks", 0) >= 240 * 10**7:
            return candidate


def native_channels():
    return {int(channel["ChannelNumber"]): channel["Id"] for channel in api("LiveTv/Channels")["Items"]}


def programme_slots(channel, start):
    return api(f"PseudoTV/Preview/{channel}?" + urlencode({"start": start, "hours": 3}))


def enrich_new_movie(item):
    # Give the new item a category through Jellyfin's own metadata editor, which raises a second update event.
    edited = {**item, "Genres": [GENRE], "LockData": True}
    api("Items/" + item["Id"], "POST", edited, status=204)


def source_id(name):
    return next((folder["ItemId"] for folder in api("Library/VirtualFolders") if folder["Name"] == name), None)


def run_scheduled_refresh():
    def task():
        return next(entry for entry in api("ScheduledTasks") if entry["Key"] == "PseudoTV.RefreshLineup")

    def idle():
        entry = task()
        return entry if entry["State"] == "Idle" else None

    before = wait("an idle PseudoTV scheduled task", idle)
    prior = (before.get("LastExecutionResult") or {}).get("EndTimeUtc")
    api("ScheduledTasks/Running/" + before["Id"], "POST", status=204)

    def finished():
        result = (idle() or {}).get("LastExecutionResult") or {}
        return result if result.get("EndTimeUtc") and result["EndTimeUtc"] != prior else None

    assert wait("completion of the PseudoTV scheduled task", finished)["Status"] == "Completed"
    return api("PseudoTV/Configuration")


def run(directory, original):
    library_name = f"PseudoTV Lifecycle {directory.name.rsplit('-', 1)[-1]}"
    anchor = movie(directory, "PseudoTV Lifecycle Anchor")
    query = urlencode({"name": library_name, "collectionType": "movies", "paths": str(directory), "refreshLibrary": "true"})
    api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
        "EnableRealtimeMonitor": False,
        "EnableInternetProviders": False,
        "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
    }}, status=204)

    try:
        library = wait("the isolated lifecycle library", lambda: source_id(library_name))
        anchor_item = wait("Jellyfin to index the synthetic anchor movie", lambda: jellyfin_movie(anchor, library))
        anchor_id = UUID(anchor_item["Id"])

        def indexed_anchor():
            return any(UUID(item["Id"]) == anchor_id for item in api("PseudoTV/Items?" + urlencode({"libraryId": library}))["Items"])

        wait("PseudoTV to index the synthetic anchor movie", indexed_anchor)
        configured = {**original, "Channels": [{
            "Id": MANUAL_ID, "Name": "Preserve this manual station", "Number": 99, "Group": "Custom",
            "LogoItemId": str(anchor_id), "Sources": {"ItemIds": [str(anchor_id)]},
            "Rules": {"Order": "Sequential"},
        }], "Defaults": {}, "RefreshAutomaticChannels": True, "RefreshFutureProgrammingOnLibraryChange": True,
            "PublishGuideOnLineupRefresh": True, "AutomaticAdditionsPerRefresh": 1}
        configured["Schedule"] = {**original["Schedule"], "GuideDays": 1, "ProtectedMinutes": 2}
        configured["AutoTune"] = {**original["AutoTune"], "MinimumItems": 1, "MinimumMinutes": 0, "MaximumChannels": 25,
                                  "IncludedKinds": ["Movie"], "IncludedCategories": ["Overview", "Genres", "Directories"],
                                  "IncludedLibraries": [library], "ExcludedLibraries": [],
                                  "ExcludedGenres": [], "StartingNumber": 1}
        configured["Broadcast"] = {**original["Broadcast"], "Enabled": True, "SharedLibraryIds": [library],
                                   "PublishProgrammeMetadata": True}
        saved = api("PseudoTV/Configuration", "PUT", configured)
        decisions = api(f"PseudoTV/Autotune/Preview?revision={saved['Revision']}")["Decisions"]
        assert any(row["Name"] == "All Movies" and row["Disposition"] == "Create" for row in decisions), decisions
        assert api("PseudoTV/Configuration") == saved, "Autotune preview changed the live lineup"
        seeded = api(f"PseudoTV/Autotune?revision={saved['Revision']}", "POST")
        all_movies = next(channel for channel in seeded["Channels"] if channel.get("AutoKey") == "movie/all")
        all_movies.update({"Name": "Customized all movies", "Number": 41, "LogoItemId": str(anchor_id),
                           "Rules": {"Order": "Sequential"}})
        baseline = api("PseudoTV/Configuration", "PUT", seeded)

        refresh_guide()
        existing_native = native_channels()
        assert {41, 99} <= existing_native.keys()
        when = datetime.now(timezone.utc).isoformat()
        on_air = "LiveTv/Programs?" + urlencode({"channelIds": existing_native[41],
                                                "minEndDate": when, "maxStartDate": when, "limit": 1})
        original_guide_slot = api(on_air)["Items"][0]
        scheduled_before = programme_slots(all_movies["Id"], when)
        assert len(scheduled_before) >= 2
        assert UUID(scheduled_before[0]["MediaId"]) == anchor_id
        assert all(UUID(slot["MediaId"]) == anchor_id for slot in scheduled_before)
        diagnostics_before = api("PseudoTV/Diagnostics")

        arrival = movie(directory, "PseudoTV Lifecycle Arrival")
        api("Library/Refresh", "POST", status=204)
        incoming = wait("Jellyfin to index the new synthetic movie", lambda: jellyfin_movie(arrival, library))
        enrich_new_movie(incoming)
        new_id = UUID(incoming["Id"])

        # Do not read PseudoTV's media index before refreshing. The lab uses Jellyfin's item events.
        refreshed = run_scheduled_refresh()
        diagnostics_after = api("PseudoTV/Diagnostics")
        assert diagnostics_after["LibraryIndexRevision"] > diagnostics_before["LibraryIndexRevision"]
        assert not diagnostics_after["LibraryFullScan"], "The media addition rebuilt the whole library index"
        assert 0 < diagnostics_after["LibraryItemsInspected"] < diagnostics_after["LibraryItemCount"]
        old_channels = {channel["Id"]: channel for channel in baseline["Channels"]}
        actual = {channel["Id"]: channel for channel in refreshed["Channels"]}
        assert len(actual) == len(old_channels) + 1, "Scheduled growth did not honor its per-refresh limit"
        assert all(actual[identifier] == channel for identifier, channel in old_channels.items())
        addition = next(channel for identifier, channel in actual.items() if identifier not in old_channels)
        assert addition["Sources"]["IncludeGenres"] == [GENRE]
        assert len({channel["Number"] for channel in actual.values()}) == len(actual)

        scheduled_after = programme_slots(all_movies["Id"], when)
        assert scheduled_after[0] == scheduled_before[0], "The currently airing programme changed"
        assert any(UUID(slot["MediaId"]) == new_id for slot in scheduled_after[1:] if slot["MediaId"]), \
            "An existing channel did not schedule the new movie outside the protected window"

        def published():
            channels = native_channels()
            return channels if addition["Number"] in channels else None

        native = wait("automatic native guide publication", published, seconds=90)
        assert all(native.get(number) == identifier for number, identifier in existing_native.items())
        guide = "LiveTv/Programs?" + urlencode({"channelIds": native[addition["Number"]], "limit": 8})
        wait("new movie in the native guide", lambda: any(
            programme["Name"] == incoming["Name"] for programme in api(guide)["Items"]), seconds=60)
        current_guide_slot = api(on_air)["Items"][0]
        assert all(original_guide_slot[field] == current_guide_slot[field] for field in ("Id", "StartDate", "EndDate"))

        repeated = api("PseudoTV/Refresh", "POST")
        assert repeated["Channels"] == refreshed["Channels"], "Identical refresh duplicated or edited channels"
        assert repeated["Revision"] == refreshed["Revision"]

        folder = directory / "PseudoTV Lifecycle Subfolder"
        folder.mkdir()
        folder_movies = [movie(folder, "PseudoTV Folder First"), movie(folder, "PseudoTV Folder Second")]
        api("Library/Refresh", "POST", status=204)
        folder_ids = {UUID(wait("Jellyfin to index the directory movie",
                                lambda: jellyfin_movie(path, library))["Id"]) for path in folder_movies}
        preview = api(f"PseudoTV/Autotune/Preview?revision={repeated['Revision']}")
        directories = [row for row in preview["Decisions"] if row.get("Category") in ("Directories", 18)
                       and row["Disposition"] == "Create"]
        assert len(directories) == 1 and directories[0]["Name"] == folder.name, directories
        assert directories[0]["MediaCount"] == 2
        expanded = run_scheduled_refresh()
        directory_channel = next(channel for channel in expanded["Channels"] if channel["Group"] == "Directories")
        assert len(directory_channel["Sources"]["FolderIds"]) == 1 and directory_channel["Number"] == directories[0]["Number"]
        assert {UUID(slot["MediaId"]) for slot in programme_slots(directory_channel["Id"], datetime.now(timezone.utc).isoformat())
                if slot["MediaId"]} == folder_ids
        wait("directory channel in native Live TV", lambda: directory_channel["Number"] in native_channels(), seconds=90)
        assert api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0
        print("PASS Isolated automatic media discovery, bounded category growth, protected programmes, "
              "identity and logo preservation, native directory channels, guide publication and zero idle workers.")
    finally:
        original["Revision"] = api("PseudoTV/Configuration")["Revision"]
        api("PseudoTV/Configuration", "PUT", original)
        api("Library/VirtualFolders?" + urlencode({"name": library_name, "refreshLibrary": "false"}), "DELETE", status=204)
        refresh_guide()


if __name__ == "__main__":
    require_isolation()
    original = api("PseudoTV/Configuration")
    with tempfile.TemporaryDirectory(prefix="autotune-lifecycle-", dir=root) as path:
        run(Path(path), original)

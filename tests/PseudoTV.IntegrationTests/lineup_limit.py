"""Check that the saved automatic cap and native guide window reach Jellyfin's catalogue."""

import tempfile
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import urlencode
from uuid import UUID, uuid5
from xml.etree import ElementTree

from autotune_lifecycle import jellyfin_movie, movie, native_channels, require_isolation, source_id
from smoke import api, refresh_guide, root, wait


def idle_guide():
    task = next(task for task in api("ScheduledTasks") if task["Key"] == "RefreshGuide")
    return task if task["State"] == "Idle" else None


def guide_result():
    return (wait("an idle native guide", idle_guide, seconds=180).get("LastExecutionResult") or {})


def warm_refresh_seconds():
    refresh_guide()
    result = guide_result()
    return (datetime.fromisoformat(result["EndTimeUtc"]) - datetime.fromisoformat(result["StartTimeUtc"])).total_seconds()


def by_channel(channel, now, days):
    return "LiveTv/Programs?" + urlencode({
        "channelIds": channel, "minStartDate": (now + timedelta(days=days)).isoformat(),
        "limit": 1, "enableImages": "false",
    })


def run(directory, original):
    library_name = f"PseudoTV Guide {directory.name.rsplit('-', 1)[-1]}"
    anchor = movie(directory, "PseudoTV Guide Fixture", seconds=900)
    query = urlencode({"name": library_name, "collectionType": "movies", "paths": str(directory), "refreshLibrary": "true"})
    api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
        "EnableRealtimeMonitor": False,
        "EnableInternetProviders": False,
        "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
    }}, status=204)
    try:
        library = wait("the isolated guide library", lambda: source_id(library_name))
        item = wait("Jellyfin to index the guide fixture", lambda: jellyfin_movie(anchor, library))
        channels = [{
            "Id": str(uuid5(UUID(item["Id"]), f"station-{number}")), "Number": number, "Name": f"Fixture {number}",
            "AutoKey": f"test/{number}", "Sources": {"ItemIds": [item["Id"]]}, "LogoItemId": item["Id"],
        } for number in range(1, 13)]
        channels.append({
            "Id": str(uuid5(UUID(item["Id"]), "manual")), "Number": 99, "Name": "Manual station",
            "Sources": {"ItemIds": [item["Id"]]},
        })
        config = api("PseudoTV/Configuration")
        config.update({
            "Channels": channels[::-1], "RefreshAutomaticChannels": False, "PublishGuideOnLineupRefresh": False,
            "AutoTune": {**config["AutoTune"], "MaximumChannels": 12},
            "Schedule": {**config["Schedule"], "GuideDays": 14, "MaximumEntriesPerChannel": 5000},
            "Broadcast": {**config["Broadcast"], "SharedLibraryIds": [library], "Enabled": True,
                          "NativeGuideDays": 7, "EnableAuthenticatedExports": True},
        })
        config = api("PseudoTV/Configuration", "PUT", config)
        guide_result()
        long_seconds = warm_refresh_seconds()
        full = native_channels()
        assert set(full) == {*range(1, 13), 99}, full
        now = datetime.now(timezone.utc)
        assert api(by_channel(full[1], now, 5))["Items"], "Seven native days did not populate"
        config["Broadcast"]["NativeGuideDays"] = 0
        api("PseudoTV/Configuration", "PUT", config, status=400)
        del config["Broadcast"]["NativeGuideDays"]
        prior = guide_result().get("EndTimeUtc")
        config = api("PseudoTV/Configuration", "PUT", config)
        wait("automatic cleanup of the shorter guide", lambda: (task := idle_guide()) and
             (result := task.get("LastExecutionResult") or {}).get("Status") == "Completed" and
             result.get("EndTimeUtc") != prior, seconds=180)
        short_seconds = warm_refresh_seconds()
        assert not api(by_channel(full[1], now, 5))["Items"], "Native guide ignored the three-day default"
        assert api(by_channel(full[1], now, 2))["Items"], "The default window was truncated too early"

        on_air = "LiveTv/Programs?" + urlencode({
            "channelIds": full[1], "minEndDate": now.isoformat(), "maxStartDate": now.isoformat(), "limit": 1,
        })
        current = api(on_air)["Items"][0]
        saved_channels = config["Channels"]
        config["AutoTune"]["MaximumChannels"] = 8
        config = api("PseudoTV/Configuration", "PUT", config)
        assert config["Channels"] == saved_channels, "The cap changed saved channel definitions"
        assert api("PseudoTV/Diagnostics")["AutomaticChannelsPausedByLimit"] == 4
        playlist = api("PseudoTV/Export/M3u").decode()
        assert UUID(channels[8]["Id"]).hex not in playlist and UUID(channels[-1]["Id"]).hex in playlist
        api(f"PseudoTV/Export/Stream/{channels[8]['Id']}/stream.ts", status=404)
        expected = {number: native for number, native in full.items() if number <= 8 or number == 99}
        wait("native guide dropping paused channels", lambda: native_channels() == expected, seconds=180)
        assert api(on_air)["Items"][0]["Id"] == current["Id"], "Capping the lineup changed live programming"
        guide = ElementTree.fromstring(api("PseudoTV/Export/Xmltv"))
        assert len(guide.findall("channel")) == 9
        assert any(datetime.strptime(entry.attrib["start"], "%Y%m%d%H%M%S %z") > now + timedelta(days=12)
                   for entry in guide.iterfind("programme")), "Native setting truncated the XMLTV export"

        config["AutoTune"]["MaximumChannels"] = 12
        config = api("PseudoTV/Configuration", "PUT", config)
        assert config["Channels"] == saved_channels
        wait("original native channel identities restored", lambda: native_channels() == full, seconds=180)
        assert api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0
        print(f"PASS Native limit, manual channel, preserved identities, guide window and XMLTV horizon. "
              f"Warm Jellyfin refresh ({len(full)} stations): seven days {long_seconds:.2f}s, three days {short_seconds:.2f}s.")
    finally:
        guide_result()
        original["Revision"] = api("PseudoTV/Configuration")["Revision"]
        api("PseudoTV/Configuration", "PUT", original)
        api("Library/VirtualFolders?" + urlencode({"name": library_name, "refreshLibrary": "false"}), "DELETE", status=204)
        refresh_guide()


if __name__ == "__main__":
    require_isolation()
    original = api("PseudoTV/Configuration")
    with tempfile.TemporaryDirectory(prefix="lineup-limit-", dir=root) as path:
        run(Path(path), original)

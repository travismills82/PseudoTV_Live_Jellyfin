"""Drive stock Jellyfin APIs against the isolated synthetic-media instance."""

import json
import os
import sys
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import ProxyHandler, Request, build_opener
from uuid import UUID
from xml.etree import ElementTree

root, port = Path(sys.argv[1]), int(sys.argv[2])
base = f"http://127.0.0.1:{port}/"
opener = build_opener(ProxyHandler({}))
auth = 'MediaBrowser Client="PseudoTV smoke", Device="Local integration", DeviceId="pseudotv-smoke", Version="1.0.0"'
admin = (root / "admin.token").read_text().strip()


def request(path, method="GET", data=None, token=admin, headers=None):
    headers = {**(headers or {}), "Authorization": auth + (f', Token="{token}"' if token else "")}
    if data is not None:
        headers["Content-Type"] = "application/json"
    return opener.open(
        Request(base + path.lstrip("/"), headers=headers,
                data=None if data is None else json.dumps(data).encode(), method=method),
        timeout=45,
    )


def api(path, method="GET", data=None, token=admin, status=200):
    try:
        with request(path, method, data, token) as response:
            assert response.status == status, (path, response.status, status)
            payload = response.read()
            return json.loads(payload) if payload and "json" in response.headers.get("Content-Type", "") else payload
    except HTTPError as error:
        if error.code != status:
            raise RuntimeError(f"{method} {path.split('?')[0]}: expected {status}, got {error.code}") from None
        return None


def wait(description, check, seconds=90):
    until = time.monotonic() + seconds
    while time.monotonic() < until:
        if result := check():
            return result
        time.sleep(1)
    raise RuntimeError(f"Timed out waiting for {description}")


def refresh_guide():
    def task():
        return next(task for task in api("ScheduledTasks") if task["Key"] == "RefreshGuide")

    def idle():
        entry = task()
        return entry if entry["State"] == "Idle" else None

    previous = (wait("idle guide worker", idle).get("LastExecutionResult") or {}).get("EndTimeUtc")
    api("PseudoTV/RefreshGuide", "POST", status=202)

    def complete():
        result = (idle() or {}).get("LastExecutionResult") or {}
        return result.get("Status") == "Completed" and result.get("EndTimeUtc") != previous

    wait("completed native guide refresh", complete, seconds=180)


def verify_export_rules(channel_id):
    original = api("PseudoTV/Configuration")
    remaining = next(channel for channel in original["Channels"] if UUID(channel["Id"]) == UUID(channel_id))
    hidden = next(channel for channel in original["Channels"] if channel is not remaining)
    hidden_key, remaining_key = UUID(hidden["Id"]).hex, UUID(remaining["Id"]).hex
    original_stations = {str(item.get("ChannelNumber")): item["Id"] for item in api("LiveTv/Channels")["Items"]}
    label = 'Synthetic & "Alternate"'
    draft = {
        **original,
        "Channels": [
            {**remaining, "ExportRules": {
                "HiddenGroups": [" export test group "], "PlaylistStartNumber": 80, "Label": label,
            }},
            {**hidden, "Group": "Export Test Group"},
        ],
        "Broadcast": {**original["Broadcast"], "PublishProgrammeMetadata": True},
    }
    api("PseudoTV/Configuration", "PUT", draft)
    try:
        playlist = api("PseudoTV/Export/M3u").decode()
        assert f"""tvg-id="{remaining_key}" tvg-name="Synthetic & 'Alternate'" tvg-chno="80" """ in playlist
        assert hidden_key not in playlist
        guide = ElementTree.fromstring(api("PseudoTV/Export/Xmltv"))
        assert [(entry.get("id"), entry.findtext("display-name")) for entry in guide.findall("channel")] == [
            (remaining_key, label),
        ]
        assert {entry.get("channel") for entry in guide.findall("programme")} == {remaining_key}
        stations = {str(item.get("ChannelNumber")): item for item in api("LiveTv/Channels")["Items"]}
        for channel in (remaining, hidden):
            number = str(channel["Number"])
            assert stations[number]["Id"] == original_stations[number]
            assert stations[number]["Name"] == channel["Name"]
        api("PseudoTV/Export/M3u", token=None, status=401)
        api("PseudoTV/Export/Xmltv", token=None, status=401)

        current = api("PseudoTV/Configuration")
        current["Broadcast"]["PublishProgrammeMetadata"] = False
        api("PseudoTV/Configuration", "PUT", current)
        redacted = api("PseudoTV/Export/M3u").decode()
        neutral = f"PseudoTV {remaining['Number']}"
        assert f'tvg-id="{remaining_key}" tvg-name="{neutral}" tvg-chno="80"' in redacted
        assert hidden_key not in redacted and "group-title" not in redacted and "Alternate" not in redacted
        guide = ElementTree.fromstring(api("PseudoTV/Export/Xmltv"))
        assert [entry.findtext("display-name") for entry in guide.findall("channel")] == [neutral]
        assert {entry.findtext("title") for entry in guide.findall("programme")} == {"Scheduled programming"}
    finally:
        latest = api("PseudoTV/Configuration")
        original["Revision"] = latest["Revision"]
        api("PseudoTV/Configuration", "PUT", original)
    print("PASS Authenticated M3U and XMLTV export rules, native identity and metadata redaction.")


def configure():
    assert api("System/Info/Public", token=None)["Version"] == "12.4.0"
    assert any(UUID(p["Id"]) == UUID("d6e690ae-2c3b-44fb-b983-ef57483bfee0") for p in api("Plugins"))
    assert b"pseudoTvConfiguration" in api("web/ConfigurationPage?name=PseudoTV")
    controller = api("web/ConfigurationPage?name=PseudoTV.Lineup.js")
    assert b"export default" in controller
    assert api("web/ConfigurationPage?name=PseudoTV.js") == controller
    api("PseudoTV/Configuration", token=None, status=401)
    assert any(tuner["Id"] == "pseudotv-live" for tuner in api("LiveTv/TunerHosts/Types"))
    assert api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0
    if not api("PseudoTV/Configuration")["Broadcast"].get("EnableAuthenticatedExports"):
        api("PseudoTV/Export/M3u", status=404)

    fixture_name = "PseudoTV Synthetic Smoke"
    fixture_path = str(root / "media")
    folders = api("Library/VirtualFolders")
    existing = next((folder for folder in folders if folder["Name"] == fixture_name), None)
    if existing:
        assert existing["Locations"] == [fixture_path], "Existing fixture library path differs"
    else:
        query = urlencode({"name": fixture_name, "collectionType": "movies", "paths": fixture_path, "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {
            "LibraryOptions": {
                "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
                "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
            },
        }, status=204)

    def find_library():
        return next((source for source in api("PseudoTV/Sources")["Sources"] if source["Name"] == fixture_name), None)

    library = wait("the indexed fixture library", find_library)
    item_query = "PseudoTV/Items?" + urlencode({"libraryId": library["Id"]})
    items = wait("three duration-indexed fixture items",
                 lambda: (rows if len(rows := api(item_query)["Items"]) == 3 else None))
    config = api("PseudoTV/Configuration")
    if config["Revision"] == 0:
        assert config["RefreshAutomaticChannels"] is True
        assert config["AutoTune"]["StartingNumber"] == 1 and config["AutoTune"]["MaximumChannels"] == 250
    channel_id = "dce460b7-d5f0-49f3-bab3-ac2483aadb01"
    config["Channels"] = [{
        "Id": channel_id, "Name": "Synthetic Linear", "Number": 11, "Group": "Test",
        "Sources": {"LibraryIds": [library["Id"]]}, "Rules": {"Order": "Sequential"},
    }]
    config["Schedule"].update({"GuideDays": 1, "ProtectedMinutes": 0, "HistoryHours": 0})
    if "PSEUDOTV_FIXTURE_MAX_ENTRIES" in os.environ:
        config["Schedule"]["MaximumEntriesPerChannel"] = int(os.environ["PSEUDOTV_FIXTURE_MAX_ENTRIES"])
    config["AutoTune"].update({"MinimumItems": 2, "MinimumMinutes": 0, "MaximumChannels": 1, "SkipDuplicateLineups": False,
                               "IncludedLibraries": [library["Id"]]})
    config["Broadcast"].update({
        "Enabled": True, "SharedLibraryIds": [library["Id"]], "PublishProgrammeMetadata": False,
        "Width": 640, "Height": 360, "VideoBitrateKbps": 1200,
    })
    saved = api("PseudoTV/Configuration", "PUT", config)
    api("PseudoTV/Configuration", "PUT", config, status=409)
    generated = api(f"PseudoTV/Autotune?revision={saved['Revision']}", "POST")
    assert len(generated["Channels"]) == 2, generated["Channels"]
    assert any(UUID(c["Id"]) == UUID(channel_id) for c in generated["Channels"])
    existing = {c["Id"]: c for c in generated["Channels"]}
    generated["AutoTune"]["MaximumChannels"] = 3
    generated["RefreshAutomaticChannels"] = False
    disabled = api("PseudoTV/Configuration", "PUT", generated)
    assert api("PseudoTV/Refresh", "POST")["Channels"] == disabled["Channels"]
    disabled["RefreshAutomaticChannels"] = True
    api("PseudoTV/Configuration", "PUT", disabled)
    generated = api("PseudoTV/Refresh", "POST")
    assert 2 < len(generated["Channels"]) <= 4, generated["Channels"]
    assert all(c == existing[c["Id"]] for c in generated["Channels"] if c["Id"] in existing)
    slots = api("PseudoTV/Preview/" + channel_id + "?hours=1")
    assert len(slots) > 3 and all(a["End"] == b["Start"] for a, b in zip(slots, slots[1:]))
    assert {p["MediaId"] for p in slots} == {item["Id"] for item in items}
    proposal = api("PseudoTV/Migration/Preview", "POST", {"ChannelsJson": json.dumps({"channels": [{
        "name": "Kodi fixture", "number": 12, "path": [fixture_path],
        "rules": {"604": {"values": {"0": 1, "1": 30}}},
    }]}), "SettingsXml": '<settings><setting id="Max_Days">7</setting></settings>', "Dialect": "Auto"})
    assert proposal["Settings"]["GuideDays"] == 7 and not proposal["Issues"]
    assert proposal["Channels"][0]["Sources"]["LibraryIds"] == [library["Id"]]
    assert proposal["Channels"][0]["Rules"]["Filter"]["MinimumSeconds"] == 60
    assert api("PseudoTV/Configuration")["Revision"] == generated["Revision"]
    generated["Broadcast"]["EnableAuthenticatedExports"] = True
    api("PseudoTV/Configuration", "PUT", generated)
    playlist = api("PseudoTV/Export/M3u").decode()
    assert playlist.startswith("#EXTM3U ")
    assert f'tvg-id="{UUID(channel_id).hex}"' in playlist
    assert "api_key=" not in playlist and "/PseudoTV/Export/Stream/" in playlist
    xmltv = ElementTree.fromstring(api("PseudoTV/Export/Xmltv"))
    exported = {channel.attrib["id"] for channel in xmltv.findall("channel")}
    assert UUID(channel_id).hex in exported
    assert all(programme.get("channel") in exported for programme in xmltv.findall("programme"))
    api("PseudoTV/Export/M3u", token=None, status=401)
    refresh_guide()
    channels = wait("native tuner channel",
                    lambda: [item for item in api("LiveTv/Channels")["Items"] if item["Name"] == "PseudoTV 11"])
    native_id = channels[0]["Id"]
    guide = wait("native guide",
                 lambda: api("LiveTv/Programs?" + urlencode({"channelIds": native_id, "limit": 10}))["Items"])
    assert all(programme["Name"] == "Scheduled programming" for programme in guide)
    assert api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0
    verify_export_rules(channel_id)
    (root / "smoke-channel.json").write_text(json.dumps({"native": native_id, "configured": channel_id}))
    print(f"PASS localhost Jellyfin 12.4.0 plugin load, dashboard resources, configuration revision, "
          f"synthetic library, manual channel, Autotune, Kodi migration, authenticated exports, native tuner and "
          f"redacted guide ({len(guide)} rows), zero idle FFmpeg.")


if __name__ == "__main__":
    configure()

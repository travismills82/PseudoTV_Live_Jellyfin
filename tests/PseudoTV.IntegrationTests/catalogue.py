"""Install, upgrade and remove using Jellyfin's catalogue on the isolated server."""
import functools
import hashlib
import json
import os
import subprocess
import sys
import threading
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import quote, urlencode
from uuid import UUID

from smoke import api, root

project = Path(sys.argv[3]).resolve()
stable, upgrade = (Path(argument).resolve() for argument in sys.argv[4:6])
guid = UUID("d6e690ae-2c3b-44fb-b983-ef57483bfee0")
name = "PseudoTV Live for Jellyfin"
service = "PseudoTV localhost qualification"
package_port = int(sys.argv[6])
origin = f"http://127.0.0.1:{package_port}"
versioned = {}
for directory in (stable, upgrade):
    package = json.loads((directory / "manifest.candidate.json").read_text())[0]
    version = package["versions"][0]
    assert UUID(package["guid"]) == guid and version["targetAbi"] == "12.4.0.0"
    assert version["sourceUrl"].startswith(origin + "/")
    versioned[version["version"]] = (directory, version)

assert len(versioned) == 2
versions = sorted(versioned, key=lambda version: tuple(map(int, version.split("."))))
manifest = [{"guid": str(guid), "name": name, "overview": "Isolated catalogue test",
             "description": "Isolated catalogue test", "owner": "PseudoTV",
             "category": "Live TV", "versions": []}]
public = root / "catalogue-fixture"
public.mkdir(exist_ok=True)

for directory, version in versioned.values():
    asset_name = version["sourceUrl"].rsplit("/", 1)[1]
    destination = public / asset_name
    assert asset_name.startswith("PseudoTV.Live.Jellyfin-") and asset_name.endswith(".zip")
    package_bytes = (directory / asset_name).read_bytes()
    assert hashlib.md5(package_bytes, usedforsecurity=False).hexdigest() == version["checksum"]
    destination.write_bytes(package_bytes)

# Advance the isolated repository only when the test is ready to upgrade.
# Otherwise Jellyfin's automatic updater can supersede the initial install during startup.
for index, version in enumerate(versions):
    stage = {**manifest[0], "versions": [versioned[v][1] for v in reversed(versions[:index + 1])]}
    (public / f"manifest-{version}.json").write_text(json.dumps([stage]))


class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass


def restart():
    for script in ["stop-test-server.sh", "start-test-server.sh"]:
        subprocess.run([str(project / "scripts" / script)], check=True)


# Jellyfin loads the new watermark setting as disabled for pre-0.2.0.4
# channel records. The old server cannot represent that same default.
default_watermark = {"Enabled": False, "Position": "TopRight", "OpacityPercent": 70, "SizePercent": 10}
new_defaults = {
    "AutomaticAdditionsPerRefresh": 25,
    "RefreshFutureProgrammingOnLibraryChange": True,
    "PublishGuideOnLineupRefresh": True,
    "SkipDuplicateLineups": True,
    "AffiliationThresholds": [],
    "ExcludedAffiliations": [],
    "AffiliationAliases": [],
    "Affiliations": [],
    "AvailabilityCountryCode": "US",
    "HomeCountryCode": "US",
    "AvailabilityMaximumAgeDays": 30,
}
legacy_categories = ["Overview", "RecentlyAdded", "Genres", "Mixed", "Networks", "Studios",
                     "Seasonal", "Decades", "Series", "Collections", "Playlists"]
default_categories = legacy_categories + ["StreamingTelevision", "StreamingMovies", "MovieNetworks", "International"]


def normalized(value):
    if isinstance(value, dict):
        return {key: normalized(item) for key, item in value.items()
                if item is not None and (key != "Watermark" or item != default_watermark)
                and (key not in new_defaults or item != new_defaults[key])
                and (key != "IncludedCategories" or item not in (legacy_categories, default_categories))}
    if isinstance(value, list):
        return [normalized(item) for item in value]
    return value


def select_repository(version):
    url = origin + f"/manifest-{version}.json"
    api("Repositories", "POST", [{"Name": service, "Url": url, "Enabled": True}], status=204)
    assert any(UUID(p["guid"]) == guid for p in api("Packages"))
    return url


def install_version(version, url):
    query = urlencode({"assemblyGuid": str(guid), "version": version, "repositoryUrl": url})
    api("Packages/Installed/" + quote(name) + "?" + query, "POST", status=204)
    restart()
    assert any(p["Version"] == version and p["Status"] == "Active" for p in installed()), installed()


def seed_snapshot():
    assert state_root.resolve() == state_root and state_root.is_dir()
    return {p.name: p.read_bytes() for p in state_root.glob("lineup*.json")
            if p.name in {"lineup.json", "lineup.backup.json"} and not p.is_symlink()}


def restore_snapshot(saved):
    assert state_root.resolve() == state_root
    for name, content in saved.items():
        temporary = state_root / (name + ".catalogue-restore")
        with temporary.open("xb") as output:
            os.chmod(temporary, 0o600)
            output.write(content)
        os.replace(temporary, state_root / name)


def remove_plugin():
    api("Plugins/" + str(guid), "DELETE", status=204)
    restart()
    assert not installed()
    api("PseudoTV/Configuration", status=404)
    assert api("System/Info/Public", token=None)["StartupWizardCompleted"]
    assert (state_root / "lineup.json").is_file()


def installed():
    return [p for p in api("Plugins") if UUID(p["Id"]) == guid]


previous_repositories = api("Repositories")
state = api("PseudoTV/Configuration")
state_root = root / "data/data/pseudotv"
with ThreadingHTTPServer(("127.0.0.1", package_port), functools.partial(Handler, directory=public)) as server:
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        if installed():
            api("Plugins/" + str(guid), "DELETE", status=204)
            restart()
            assert not installed()

        for version in versions:
            install_version(version, select_repository(version))
            current = api("PseudoTV/Configuration")
            assert normalized(current) == normalized(state)
            if version == versions[0]:
                previous_files = seed_snapshot()
                assert set(previous_files) == {"lineup.json", "lineup.backup.json"}
            print(f"PASS Jellyfin catalogue installed and loaded version {version}, with channel state preserved.", flush=True)

        # Persist a candidate-only edit before restoring the earlier configuration.
        upgraded = api("PseudoTV/Configuration")
        upgraded["Channels"][0]["Name"] = "Rollback candidate marker"
        if "Watermark" in upgraded["Channels"][0]:
            upgraded["Channels"][0]["Watermark"]["Enabled"] = True
        if tuple(map(int, versions[-1].split("."))) >= (0, 2, 0, 5):
            upgraded["Channels"][0]["Subtitles"] = {
                "Mode": "Preferred", "Language": "en", "PreferHearingImpaired": False,
            }
            upgraded["Channels"][0]["GraphicWatermark"] = {
                "Enabled": True, "UseChannelArtwork": True, "Position": "TopRight",
                "OpacityPercent": 75, "SizePercent": 18, "HorizontalMarginPercent": 3,
                "VerticalMarginPercent": 3, "SuppressFillers": False,
            }
        saved = api("PseudoTV/Configuration", "PUT", upgraded)
        assert saved["Revision"] > state["Revision"]
        assert normalized(saved["Channels"][0]) == normalized(upgraded["Channels"][0])
        remove_plugin()
        print("PASS Isolated catalogue removal. Jellyfin started and retained plugin data.", flush=True)

        repository = select_repository(versions[0])
        subprocess.run([str(project / "scripts/stop-test-server.sh")], check=True)
        try:
            restore_snapshot(previous_files)
        finally:
            subprocess.run([str(project / "scripts/start-test-server.sh")], check=True)
        install_version(versions[0], repository)
        rolled_back = api("PseudoTV/Configuration")
        assert normalized(rolled_back) == normalized(state)
        print(f"PASS Catalogue rollback to {versions[0]} restored the backed-up lineup.", flush=True)
        remove_plugin()
    finally:
        api("Repositories", "POST", previous_repositories, status=204)
        server.shutdown()
        thread.join()

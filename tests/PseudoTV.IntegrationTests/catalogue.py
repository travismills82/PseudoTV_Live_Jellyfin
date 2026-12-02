"""Install, upgrade and remove using Jellyfin's catalogue on the isolated server."""
import functools
import json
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
    destination.write_bytes((directory / asset_name).read_bytes())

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


def installed():
    return [p for p in api("Plugins") if UUID(p["Id"]) == guid]


previous_repositories = api("Repositories")
state = api("PseudoTV/Configuration")
with ThreadingHTTPServer(("127.0.0.1", package_port), functools.partial(Handler, directory=public)) as server:
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        if installed():
            api("Plugins/" + str(guid), "DELETE", status=204)
            restart()
            assert not installed()

        for version in versions:
            repository = origin + f"/manifest-{version}.json"
            api("Repositories", "POST", [{"Name": service, "Url": repository, "Enabled": True}], status=204)
            assert any(UUID(p["guid"]) == guid for p in api("Packages"))
            query = urlencode({"assemblyGuid": str(guid), "version": version, "repositoryUrl": repository})
            api("Packages/Installed/" + quote(name) + "?" + query, "POST", status=204)
            restart()
            assert any(p["Version"] == version and p["Status"] == "Active" for p in installed()), installed()
            current = api("PseudoTV/Configuration")
            assert current["Revision"] == state["Revision"] and current["Channels"] == state["Channels"]
            print(f"PASS Jellyfin catalogue installed and loaded version {version}, with channel state preserved.", flush=True)

        api("Plugins/" + str(guid), "DELETE", status=204)
        restart()
        assert not installed()
        api("PseudoTV/Configuration", status=404)
        assert api("System/Info/Public", token=None)["StartupWizardCompleted"]
        assert (root / "data/data/pseudotv/lineup.json").is_file()
        print("PASS Isolated catalogue removal. Jellyfin started and retained plugin data.", flush=True)
    finally:
        api("Repositories", "POST", previous_repositories, status=204)
        server.shutdown()
        thread.join()

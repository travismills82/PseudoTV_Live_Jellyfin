"""Manage the temporary stock Android viewer on an isolated playout fixture."""

import argparse
import json
import os
import re
import secrets
import subprocess
from pathlib import Path
from urllib.parse import urlencode

from android_dvr_setup import require_isolation
from smoke import api, wait


def load_user(record):
    data = json.loads(record.read_text())
    path = f"Users/{data['id']}"
    user = api(path)
    if user["Name"] != data["name"] or not user["Name"].startswith("PseudoTV Android viewer "):
        raise ValueError("The specified account is outside the Android fixture")
    return path, user


def create(record):
    os.umask(0o077)
    name = "PseudoTV Android viewer " + secrets.token_hex(3)
    # Reserve the evidence path before creating a new temporary identity.
    with record.open("x") as output:
        user = api("Users/New", "POST", {"Name": name, "Password": secrets.token_urlsafe(24)})
        json.dump({"id": user["Id"], "name": name}, output)
    path = f"Users/{user['Id']}"
    policy = user["Policy"]
    policy.update(EnableAllFolders=False, EnableLiveTvAccess=True, EnableLiveTvManagement=False,
                  EnabledFolders=api("PseudoTV/Configuration")["Broadcast"]["SharedLibraryIds"])
    api(path + "/Policy", "POST", policy, status=204)
    print("Prepared a temporary viewer limited to the shared synthetic libraries.")


def authorize(record):
    code = subprocess.check_output(["adb", "-d", "exec-out", "uiautomator", "dump", "/dev/tty"], timeout=12)
    match = re.search(rb"Enter code ([0-9]{6}) to login", code)
    if not match:
        raise RuntimeError("Open stock Android Quick Connect for the isolated fixture")
    query = {"code": match[1].decode()}
    if record:
        _, user = load_user(record)
        query["userId"] = user["Id"]
    assert api("QuickConnect/Authorize?" + urlencode(query), "POST")
    print("Authorized Jellyfin Android Quick Connect in the isolated fixture.")


def revoke(record):
    path, user = load_user(record)
    user["Policy"]["EnableLiveTvAccess"] = False
    api(path + "/Policy", "POST", user["Policy"], status=204)

    def stopped():
        diag = api("PseudoTV/Diagnostics")
        streaming = diag["Streaming"]
        return streaming["FfmpegProcesses"] == streaming["ActiveReaders"] == diag["Hls"]["ActivePlaylists"] == 0

    wait("temporary viewer playback cleanup", stopped, seconds=12)
    print("Revoked the temporary account and verified zero fixture streaming workers.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root")
    parser.add_argument("port")
    parser.add_argument("action", choices=("create", "authorize", "revoke", "delete"))
    parser.add_argument("account", nargs="?", type=Path)
    args = parser.parse_args()
    require_isolation()
    if args.action != "authorize" and args.account is None:
        parser.error("This action requires an Android fixture account record")
    if args.action == "delete":
        path, _ = load_user(args.account)
        api(path, "DELETE", status=204)
        print("Removed the temporary Android viewer.")
    else:
        {"create": create, "authorize": authorize, "revoke": revoke}[args.action](args.account)

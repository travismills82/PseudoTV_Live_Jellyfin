"""Exercise indexed Kodi migration and guarded rollback on the synthetic Jellyfin instance."""

import json
import secrets
import subprocess
import sys
from urllib.parse import urlencode

from smoke import api, root, wait


preview_route = "PseudoTV/Migration/Preview"
apply_route = "PseudoTV/Migration/Apply"
rollback_route = "PseudoTV/Migration/Rollback"
sources = api("PseudoTV/Sources")["Sources"]
library = next(source for source in sources if source["Name"] == "PseudoTV Synthetic Smoke")
items = api("PseudoTV/Items?" + urlencode({"libraryId": library["Id"]}))["Items"]
first = next(item for item in items if item["Title"].endswith("Fixture A"))
name = "Kodi Migration Fixture " + secrets.token_hex(4)
original = api("PseudoTV/Configuration")
assert all(channel["Number"] != 764 for channel in original["Channels"])
assert not api(rollback_route)["Available"]


def preview(payload, **kwargs):
    return api(preview_route, "POST", payload, **kwargs)


def apply(plan, payload, *, updates=False, settings=False, **kwargs):
    return api(apply_route, "POST", {"Revision": plan["Revision"], "PlanId": plan["PlanId"],
               "AllowUpdates": updates, "ApplySettings": settings, "Input": payload}, **kwargs)


def role(**permission):
    password = secrets.token_hex(24)
    username = "PseudoTV migration " + secrets.token_hex(4)
    actor = api("Users/New", "POST", {"Name": username, "Password": password})
    actors.append(actor["Id"])
    policy = actor["Policy"] | permission
    api(f"Users/{actor['Id']}/Policy", "POST", policy, status=204)
    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
    return token


def definition(channel_id, channel_name, number, *paths, **fields):
    return {"id": channel_id, "name": channel_name, "number": number, "path": list(paths), **fields}


def migration(*channels):
    return {"ChannelsJson": json.dumps({"uuid": name, "channels": channels}), "Dialect": "Nightly",
            "SettingsXml": '<settings><setting id="Max_Days">2</setting></settings>',
            "PathMappings": [{"KodiRoot": r"D:\Movies", "JellyfinRoot": str(root / "media")},
                             {"KodiRoot": "smb://fixture/films", "JellyfinRoot": str(root / "media")}]}


actors = []
try:
    occupied = original["Channels"][0]["Number"]
    file_name, = [file.name for file in (root / "media").iterdir() if file.name.startswith(first["Title"] + " (")]
    item_alias = f"jellyfin:{first['Id']}"
    payload = migration(
        definition("imported", name, 764, r"d:\MOVIES", logo="smb://fixture/films/missing.png"),
        definition("occupied", "Occupied channel", occupied, "smb://fixture/films"),
        definition("broken", "Nonexistent source", 765, "smb://fixture/films/missing.mkv"),
    )
    api(preview_route, "POST", payload, token=None, status=401)
    standard = role(IsAdministrator=False)
    api(preview_route, "POST", payload, token=standard, status=403)
    restricted = role(IsAdministrator=True, EnableAllFolders=False, EnabledFolders=[])
    for reference in (r"D:\Movies", "smb://fixture/films/" + file_name.replace(" ", "%20"), item_alias):
        denied = preview(migration(definition("denied", "Denied", 766, reference)), token=restricted)
        assert denied["Channels"] == [] and any(issue["Code"] == "NoSources" for issue in denied["Issues"]), denied

    plan = preview(payload)
    assert plan["Revision"] == original["Revision"] and not plan["CanRollback"]
    assert [choice["Action"] for choice in plan["Decisions"]] == ["Add", "NumberConflict", "Invalid"], plan
    assert any(issue["Code"] == "Logo" for issue in plan["Issues"])
    assert plan["Channels"][0]["Sources"]["LibraryIds"] == [library["Id"]]
    item_plan = preview(migration(definition("item", "Mapped item", 768, "smb://fixture/films/" + file_name.replace(" ", "%20"))))
    assert item_plan["Channels"][0]["Sources"]["ItemIds"] == [first["Id"]]
    alias_payload = migration(definition("alias", "Aliased source", 769, "/kodi/documentaries.xsp"))
    alias_payload["PathMappings"].append({"KodiRoot": "/kodi/documentaries.xsp", "JellyfinRoot": item_alias})
    assert preview(alias_payload)["Channels"][0]["Sources"]["ItemIds"] == [first["Id"]]
    assert api("PseudoTV/Configuration") == original

    apply(plan | {"PlanId": "different"}, payload, status=409)
    apply(plan, payload, token=restricted, status=409)
    apply(plan, payload, token=standard, status=403)
    changed = apply(plan, payload, settings=True)
    alpha = next(channel for channel in changed["Channels"] if channel["Number"] == 764)
    assert alpha["Id"] == plan["Channels"][0]["Id"]
    assert changed["Schedule"]["GuideDays"] == 2
    assert len(changed["Channels"]) == len(original["Channels"]) + 1
    assert next(channel for channel in changed["Channels"] if channel["Number"] == occupied) in original["Channels"]
    assert api(rollback_route)["Available"] and not api(rollback_route, token=restricted)["Available"]
    api(rollback_route, "POST", {"Revision": changed["Revision"]}, token=restricted, status=409)
    apply(plan, payload, status=409)

    if len(sys.argv) > 3 and sys.argv[3] == "--restart":
        scripts = root.parent / "scripts"
        subprocess.run([str(scripts / "stop-test-server.sh")], check=True)
        subprocess.run([str(scripts / "start-test-server.sh")], check=True)
        assert wait("durable migration checkpoint", lambda: api(rollback_route)["Available"])

    rolled = api(rollback_route, "POST", {"Revision": changed["Revision"]})
    assert rolled == original | {"Revision": rolled["Revision"]}
    assert not api(rollback_route)["Available"]

    first_import = apply(preview(payload), payload)
    updated_payload = migration(definition("imported", "Updated Kodi fixture", 764, item_alias))
    updated_plan = preview(updated_payload)
    assert updated_plan["Decisions"][0]["Action"] == "Update"
    apply(updated_plan, updated_payload, status=400)
    updated = apply(updated_plan, updated_payload, updates=True)
    beta = next(channel for channel in updated["Channels"] if channel["Number"] == 764)
    assert beta["Id"] == alpha["Id"] and beta["Name"] == "Updated Kodi fixture"
    assert beta["Sources"]["ItemIds"] == [first["Id"]]
    rollback = api(rollback_route, "POST", {"Revision": updated["Revision"]})
    assert rollback == first_import | {"Revision": rollback["Revision"]}
    print("PASS indexed Kodi paths, source restrictions, conflicts, revision-bound apply, explicit update and rollback.")
finally:
    for actor in actors:
        api(f"Users/{actor}", "DELETE", status=204)
    latest = api("PseudoTV/Configuration")
    if latest != original | {"Revision": latest["Revision"]} or api(rollback_route)["Available"]:
        api("PseudoTV/Configuration", "PUT", original | {"Revision": latest["Revision"]})

"""Verify that native guide details are authorized when requested."""
import json
import secrets
from datetime import datetime, timezone
from urllib.parse import urlencode

from smoke import api, refresh_guide, root

native = json.loads((root / "smoke-channel.json").read_text())["native"]
config = api("PseudoTV/Configuration")
before = config["Broadcast"]["PublishProgrammeMetadata"]
config["Broadcast"]["PublishProgrammeMetadata"] = True
api("PseudoTV/Configuration", "PUT", config)
token_query = "LiveTv/Programs?" + urlencode({
    "channelIds": native, "limit": 8, "minEndDate": datetime.now(timezone.utc).isoformat(),
})
username = "PseudoTV metadata viewer " + secrets.token_hex(5)
password = secrets.token_urlsafe(24)
viewer = api("Users/New", "POST", {"Name": username, "Password": password})
user_id = viewer["Id"]
try:
    token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)["AccessToken"]
    names = [channel["Name"] for channel in api("LiveTv/Channels", token=token)["Items"]]
    assert "Synthetic Linear" in names, names
    good = api(token_query, token=token)["Items"]
    assert good and any("PseudoTV Fixture" in programme["Name"] for programme in good)
    known = good[0]["Id"]
    direct = api("LiveTv/Programs/" + known, token=token)
    assert direct["Name"] == good[0]["Name"]
    # Check revocation through the same guide ID, without triggering a guide refresh.
    policy = api("Users/" + user_id)["Policy"]
    policy["EnableAllFolders"] = False
    policy["EnabledFolders"] = []
    api("Users/" + user_id + "/Policy", "POST", policy, status=204)
    read = api("LiveTv/Programs/" + known, token=token)
    assert read["Name"] == "Scheduled programming" and not read.get("Overview")
    assert all(programme["Name"] == "Scheduled programming" for programme in api(token_query, token=token)["Items"])
    assert all(channel["Name"] != "Synthetic Linear" for channel in api("LiveTv/Channels", token=token)["Items"])
    print("PASS Authenticated native guide details followed source access and disappeared from cached programme IDs immediately after revocation.")
finally:
    api("Users/" + user_id, "DELETE", status=204)
    latest = api("PseudoTV/Configuration")
    latest["Broadcast"]["PublishProgrammeMetadata"] = before
    api("PseudoTV/Configuration", "PUT", latest)
    refresh_guide()

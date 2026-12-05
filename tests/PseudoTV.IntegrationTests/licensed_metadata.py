"""Verify opted-in IMDb credits through the isolated Jellyfin enrichment task."""

import json
from pathlib import Path
from urllib.parse import urlencode

from autotune_lifecycle import require_isolation
from smoke import api, root, wait


def task():
    return next(entry for entry in api("ScheduledTasks") if entry["Key"] == "PseudoTV.RefreshAffiliations")


def refresh():
    previous = (task().get("LastExecutionResult") or {}).get("EndTimeUtc")
    api("ScheduledTasks/Running/" + task()["Id"], "POST", status=204)

    def completed():
        job = task()
        result = job.get("LastExecutionResult") or {}
        return result if job["State"] == "Idle" and result.get("EndTimeUtc") != previous else None

    assert wait("IMDb enrichment task", completed)["Status"] == "Completed"


require_isolation()
settings_url = "PseudoTV/Networks/Settings"
original = api(settings_url)
assert all(not original[name] for name in ("EnableTvMaze", "EnableWikidata", "EnableTheTvdb", "EnableImdb"))
assert not original["ImdbConfigured"]

library = next(folder["ItemId"] for folder in api("Library/VirtualFolders") if folder["Name"] == "PseudoTV Synthetic Smoke")
fixture = next(item for item in api("PseudoTV/Items?" + urlencode({"libraryId": library}))["Items"]
               if item["Title"] == "PseudoTV Fixture A")
item_url = "Items/" + fixture["Id"]
metadata = api(item_url)
assert Path(metadata["Path"]).resolve().parent == root / "media"
record = {"titleId": "tt9000401", "companies": {
    "production": [{"company": {"id": "co9000401", "name": "Licensed Fixture Studio"}}],
    "distribution": [{"company": {"id": "co9000402", "name": "Licensed Fixture Distributor"}}],
}}
dataset = root / "data/data/pseudotv/imdb-title-companies.jsonl"
assert dataset.parent.resolve() == dataset.parent
with dataset.open("x") as file:
    file.write(json.dumps(record) + "\n")

try:
    api(item_url, "POST", {**metadata, "ProviderIds": {"Imdb": record["titleId"]}}, status=204)
    enabled = api(settings_url, "PUT", {**original, "EnableImdb": True})
    assert enabled["EnableImdb"] and enabled["ImdbConfigured"] and not enabled["EnableTheTvdb"]
    refresh()
    endpoint = "PseudoTV/Networks/Items/" + fixture["Id"]
    sources = [row["Evidence"] for row in api(endpoint)["Affiliations"] if row["Evidence"]["Service"] == "IMDb"]
    assert {(item["Kind"], item["Name"]) for item in sources} == {
        ("ProductionStudio", "Licensed Fixture Studio"), ("Distributor", "Licensed Fixture Distributor"),
    }
    assert all(item["Granularity"] == "Movie" and item["Confidence"] == "Verified" for item in sources)
    current = api(settings_url)
    api(settings_url, "PUT", {**current, "EnableImdb": False})
    assert all(row["Evidence"]["Service"] != "IMDb" for row in api(endpoint)["Affiliations"])
    print("PASS Local IMDb opt-in, scheduled enrichment, exact title credits and provider disablement.", flush=True)
finally:
    dataset.unlink()
    api(item_url, "POST", {**metadata, "ProviderIds": metadata.get("ProviderIds") or {}}, status=204)
    current = api(settings_url)
    api(settings_url, "PUT", {**original, "Revision": current["Revision"]})

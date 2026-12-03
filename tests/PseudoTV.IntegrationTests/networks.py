"""Exercise verified role selection in an isolated native Jellyfin instance."""

from secrets import token_hex, token_urlsafe
from urllib.parse import urlencode
from uuid import UUID

from autotune_lifecycle import require_isolation
from smoke import api, refresh_guide


def relationship(item, name, role, settings, action="Assign"):
    return api("PseudoTV/Networks/Override", "PUT", {
        "Revision": settings["Revision"],
        "ItemId": item,
        "Scope": "Item",
        "Kind": role,
        "Mode": action,
        "Name": name,
    })


def describe(item):
    return api("PseudoTV/Networks/Items/" + item)


def role_name(explanation, role, name):
    return any(row["Evidence"]["Kind"] == role and row["Evidence"]["Name"] == name
               for row in explanation["Affiliations"])


def configure(original, pool, categories):
    return api("PseudoTV/Configuration", "PUT", {
        **original,
        "RefreshAutomaticChannels": False,
        "Broadcast": {**original["Broadcast"], "PublishProgrammeMetadata": True},
        "AutoTune": {**original["AutoTune"], "MinimumItems": 1, "MinimumMinutes": 0, "MaximumChannels": 25,
                     "IncludedKinds": ["Movie", "Episode"], "IncludedLibraries": [pool],
                     "ExcludedLibraries": [], "ExcludedGenres": [],
                     "IncludedCategories": categories, "SkipDuplicateLineups": False},
    })


def preview(lineup):
    return api("PseudoTV/Networks/Preview?" + urlencode({"revision": lineup["Revision"]}))


def main():
    require_isolation()
    original = api("PseudoTV/Configuration")
    library = next(item["ItemId"] for item in api("Library/VirtualFolders")
                   if item["Name"] == "PseudoTV Synthetic Smoke")
    items = api("PseudoTV/Items?" + urlencode({"libraryId": library}))["Items"]
    item = next(row for row in items if row["Title"] == "PseudoTV Fixture A")
    other = next(row for row in items if row["Title"] == "PseudoTV Fixture B")
    settings = api("PseudoTV/Networks/Settings")
    assert not settings["EnableTvMaze"] and not settings["EnableWikidata"]
    channels = {UUID(channel["Id"]): channel["Number"] for channel in original["Channels"]}
    aliases = [{"Kind": "OriginalStreamingService", "Name": "Fixture Plus, Inc.", "CanonicalName": "Fixture Plus"}]
    api("PseudoTV/Networks/Settings", token=None, status=401)
    api("PseudoTV/Networks/Items/" + item["Id"], token=None, status=401)
    api("PseudoTV/Networks/Review", token=None, status=401)
    api("PseudoTV/Networks/Override", "PUT", {}, token=None, status=401)
    api("PseudoTV/Networks/Preview?revision=0", token=None, status=401)
    settings = api("PseudoTV/Networks/Settings", "PUT", {**settings, "Aliases": aliases})
    api("PseudoTV/Networks/Settings", "PUT", {**settings, "Revision": settings["Revision"] - 1}, status=409)
    try:
        settings = relationship(item["Id"], "Fixture Plus, Inc.", "OriginalStreamingService", settings)
        settings = relationship(other["Id"], "Fixture Broadcasting", "OriginalMovieNetwork", settings)
        settings = relationship(item["Id"], "Fixture Cinema Distribution", "Distributor", settings)
        assert role_name(describe(item["Id"]), "OriginalStreamingService", "Fixture Plus")
        assert role_name(describe(item["Id"]), "Distributor", "Fixture Cinema Distribution")
        assert role_name(describe(other["Id"]), "OriginalMovieNetwork", "Fixture Broadcasting")
        assert len(describe(item["Id"])["Overrides"]) == 1

        lineup = configure(original, library, ["Networks", "StreamingTelevision", "StreamingMovies", "MovieNetworks"])
        proposed = preview(lineup)
        assert api("PseudoTV/Configuration") == lineup, "The preview changed the live lineup"
        candidates = {channel["Name"]: channel for channel in proposed["Channels"]}
        assert set(candidates) == {"Fixture Plus Movies", "Fixture Broadcasting Movies"}, candidates
        assert all(channel["UniqueMovies"] == 1 and channel["Episodes"] == 0 for channel in candidates.values())
        assert any(item["Title"] in candidate["RepresentativeTitles"] for candidate in candidates.values())

        username, password = "PseudoTV network viewer " + token_hex(6), token_urlsafe(24)
        user = api("Users/New", "POST", {"Name": username, "Password": password})
        try:
            token = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password},
                        token=None)["AccessToken"]
            api("PseudoTV/Networks/Settings", token=token, status=403)
            api("PseudoTV/Networks/Items/" + item["Id"], token=token, status=403)
            policy = {**user["Policy"], "EnableAllFolders": False, "EnabledFolders": []}
            api("Users/" + user["Id"] + "/Policy", "POST", policy, status=204)
            assert not preview(lineup)["Channels"], "Restricted media reached a new shared channel preview"
        finally:
            api("Users/" + user["Id"], "DELETE", status=204)

        configured = api(f"PseudoTV/Autotune?revision={lineup['Revision']}", "POST")
        after = {UUID(channel["Id"]): channel["Number"] for channel in configured["Channels"]}
        assert all(after.get(identifier) == number for identifier, number in channels.items())
        preview_again = preview(configured)
        assert not preview_again["Channels"], preview_again
        network = next(channel for channel in configured["Channels"] if channel["Name"] == "Fixture Plus Movies")
        refresh_guide()
        native = api("LiveTv/Channels")["Items"]
        assert any(station["Name"] == network["Name"] for station in native)
        programmes = api("PseudoTV/Preview/" + network["Id"])
        assert programmes and all(UUID(entry["MediaId"]) == UUID(item["Id"]) for entry in programmes)

        settings = relationship(item["Id"], None, "OriginalStreamingService", settings, "Suppress")
        assert not any(row["Evidence"]["Kind"] == "OriginalStreamingService"
                       for row in describe(item["Id"])["Affiliations"])
        review = api("PseudoTV/Networks/Review")
        assert isinstance(review["Items"], list) and len(review["Items"]) <= 50
        print("PASS Native authorized network channels, separate movie and TV roles, canonical aliases, read-only preview, "
              "stable IDs and numbering, and administrator correction.", flush=True)
    finally:
        current = api("PseudoTV/Configuration")
        api("PseudoTV/Configuration", "PUT", {**original, "Revision": current["Revision"]})
        settings = api("PseudoTV/Networks/Settings")
        settings = relationship(item["Id"], None, "OriginalStreamingService", settings, "RemoveOverride")
        settings = relationship(item["Id"], None, "Distributor", settings, "RemoveOverride")
        settings = relationship(other["Id"], None, "OriginalMovieNetwork", settings, "RemoveOverride")
        api("PseudoTV/Networks/Settings", "PUT", {**settings, "Aliases": []})
        refresh_guide()


if __name__ == "__main__":
    main()

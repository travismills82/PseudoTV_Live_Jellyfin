"""Qualify artwork from real synthetic series, collection and playlist objects."""

import os
import subprocess
from urllib.parse import urlencode
from uuid import UUID

from artwork import FIXTURE, create_user, dimensions, get_image, native, route, upload
from smoke import api, refresh_guide, root, wait


SERIES = "PseudoTV Qualification Series"
TV_LIBRARY = "PseudoTV Synthetic Television"
COLLECTION = "PseudoTV Qualification Collection"
PLAYLIST = "PseudoTV Qualification Playlist"


def source(name):
    return next((entry for entry in api("PseudoTV/Sources")["Sources"] if entry["Name"] == name), None)


def fixtures():
    folders = {folder["Name"]: folder for folder in api("Library/VirtualFolders")}
    movie_path = root / "media"
    assert folders[FIXTURE]["Locations"] == [str(movie_path)], "Require the isolated synthetic movie library"
    sample = movie_path / "PseudoTV Fixture A (2026).mkv"
    assert sample.is_file() and not sample.is_symlink()
    television = root / "television"
    assert television.resolve() == television, "Refusing a redirected synthetic TV library"
    season = television / SERIES / "Season 01"
    assert season.resolve() == season, "Refusing a redirected synthetic season"
    season.mkdir(parents=True, exist_ok=True)
    ffmpeg = os.environ.get("PSEUDOTV_FFMPEG", "/usr/lib/jellyfin-ffmpeg/ffmpeg")
    for number in (1, 2):
        item = season / f"{SERIES} S01E{number:02}.mkv"
        if not item.exists():
            subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-n", "-stream_loop", "14", "-i", str(sample),
                            "-t", "300", "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", str(item)],
                           check=True, timeout=30)

    if TV_LIBRARY in folders:
        assert folders[TV_LIBRARY]["Locations"] == [str(television)]
    else:
        api("Library/VirtualFolders?" + urlencode({"name": TV_LIBRARY, "collectionType": "tvshows",
                                                   "paths": str(television), "refreshLibrary": "true"}), "POST", {
            "LibraryOptions": {"EnableRealtimeMonitor": False, "EnableInternetProviders": False,
                               "TypeOptions": [{"Type": kind, "MetadataFetchers": [], "ImageFetchers": []}
                                               for kind in ("Series", "Season", "Episode")]},
        }, status=204)

    tv = wait("indexed television library", lambda: source(TV_LIBRARY))
    episode_query = "PseudoTV/Items?" + urlencode({"libraryId": tv["Id"]})
    episodes = wait("two duration-indexed episodes",
                    lambda: items if len(items := api(episode_query)["Items"]) == 2 else None)
    movie = source(FIXTURE)
    movies = api("PseudoTV/Items?" + urlencode({"libraryId": movie["Id"]}))["Items"]
    assert len(movies) == 3
    assert all(item["Kind"] == "Episode" and item["SeriesTitle"] == SERIES for item in episodes)
    entries = sorted((api(f'Items/{item["Id"]}') for item in episodes), key=lambda entry: entry["IndexNumber"])
    assert [entry["IndexNumber"] for entry in entries] == [1, 2]
    return movie["Id"], movies, tv["Id"], entries


def groups(series, episodes):
    collection = source(COLLECTION)
    if collection is None:
        result = api("Collections?" + urlencode({"name": COLLECTION, "ids": series}), "POST")
        collection = {"Id": result["Id"]}

    playlist = source(PLAYLIST)
    if playlist is None:
        result = api("Playlists", "POST", {"Name": PLAYLIST, "Ids": episodes, "MediaType": "Video", "IsPublic": True})
        playlist = {"Id": result["Id"]}

    api("PseudoTV/Refresh?scanLibrary=true", "POST")
    registered = api("PseudoTV/Sources")["Sources"]
    collection_library = next(entry for entry in registered if entry["Kind"] == "Library" and entry["Name"] == "Collections")
    assert source(COLLECTION)["Id"] == collection["Id"] and source(PLAYLIST)["Id"] == playlist["Id"]
    return collection["Id"], playlist["Id"], collection_library["Id"]


def channel(number, name, field, value):
    return {"Id": str(UUID(int=number)), "Name": name, "Number": number, "Sources": {field: [value]},
            "Rules": {"Order": "EpisodeOrder"}}


def preview(identifier):
    return {UUID(slot["MediaId"]) for slot in api(f"PseudoTV/Preview/{identifier}?hours=1") if slot["MediaId"]}


movie_library, movies, tv_library, episodes = fixtures()
episode_ids = [entry["Id"] for entry in episodes]
series_id = episodes[0]["SeriesId"]
assert episodes[1]["SeriesId"] == series_id
collection_id, playlist_id, collection_library = groups(series_id, episode_ids)
upload(episode_ids[0], "Thumb", 53, 31, (60, 190, 190, 160))
upload(series_id, "Primary", 41, 63, (30, 170, 50, 155))
upload(series_id, "Backdrop", 67, 39, (200, 75, 80, 160))
upload(collection_id, "Primary", 43, 59, (140, 10, 150, 165))
upload(playlist_id, "Primary", 45, 57, (190, 120, 20, 165))

before = api("PseudoTV/Configuration")
config = api("PseudoTV/Configuration")
manual = [channel(851, "Synthetic Episode Channel", "SeriesIds", series_id),
          channel(852, "Synthetic Collection Channel", "CollectionIds", collection_id),
          channel(853, "Synthetic Playlist Channel", "PlaylistIds", playlist_id)]
config["Channels"] = manual
config["Schedule"].update({"GuideDays": 1, "ProtectedMinutes": 0, "HistoryHours": 0})
config["AutoTune"].update({"IncludedLibraries": [movie_library, tv_library], "MinimumItems": 2,
                           "MinimumMinutes": 0, "MaximumChannels": 30})
config["Broadcast"].update({"Enabled": True, "PublishProgrammeMetadata": True,
                            "SharedLibraryIds": [movie_library, tv_library, collection_library]})
users = []

try:
    saved = api("PseudoTV/Configuration", "PUT", config)
    for definition in manual:
        assert preview(definition["Id"]) == {UUID(item) for item in episode_ids}, definition["Name"]

    proposals = api(f'PseudoTV/Autotune/Preview?revision={saved["Revision"]}')["Decisions"]
    assert any(item["Name"] == "Movies and Television" and item["Disposition"] == "Create" for item in proposals)
    automatic = api(f'PseudoTV/Autotune?revision={saved["Revision"]}', "POST")
    mixed = next(entry for entry in automatic["Channels"] if entry["AutoKey"] == "mixed/all")
    assert set(mixed["Sources"]["Kinds"]) == {"Movie", "Episode"}
    assert not mixed.get("LogoItemId"), "A mixed lineup must not adopt an arbitrary programme logo"
    dedicated = next(entry for entry in automatic["Channels"] if entry["Sources"].get("SeriesIds") and entry.get("AutoKey"))
    assert UUID(dedicated["LogoItemId"]) == UUID(series_id)
    assert preview(mixed["Id"]) == {UUID(item["Id"]) for item in movies + episodes}
    automatic["Channels"] = manual
    api("PseudoTV/Configuration", "PUT", automatic)
    print("PASS combined movie/TV Autotune preview, saved channel and programme selection", flush=True)

    refresh_guide()
    viewer_id, viewer = create_user("sources", users)
    result, cookie = native("LiveTv/Channels", viewer)
    channels = {entry["Name"]: entry for entry in result["Items"]}
    for definition, size in zip(manual[:2], ((41, 63), (43, 59)), strict=True):
        item = channels[definition["Name"]]
        assert dimensions(get_image(route(item), cookie=cookie)) == size, definition["Name"]

    episode_channel = channels[manual[0]["Name"]]
    programs, cookie = native("LiveTv/Programs?" + urlencode({"channelIds": episode_channel["Id"], "limit": 6}), viewer)
    per_episode = {program["IndexNumber"]: program for program in programs["Items"]}
    assert per_episode[1]["Name"] == SERIES and per_episode[2]["Name"] == SERIES
    assert dimensions(get_image(route(per_episode[1]), cookie=cookie)) == (53, 31)
    assert dimensions(get_image(route(per_episode[1], "Thumb"), cookie=cookie)) == (53, 31)
    assert dimensions(get_image(route(per_episode[2]), cookie=cookie)) == (41, 63)
    assert dimensions(get_image(route(per_episode[2], "Backdrop"), cookie=cookie)) == (67, 39)
    print("PASS native episode thumbnail, series fallback and backdrop, collection cover and exact group members", flush=True)

    playlist_channel = channels[manual[2]["Name"]]
    playlist_image = route(playlist_channel)
    assert dimensions(get_image(playlist_image, cookie=cookie)) == (45, 57)
    assert dimensions(get_image(playlist_image, token=viewer)) == (45, 57)
    path = "Playlists/" + playlist_id
    try:
        api(path, "POST", {"IsPublic": False}, status=204)
        get_image(playlist_image, cookie=cookie, expected=404)
        assert dimensions(get_image(playlist_image, token=viewer)) == (128, 80)
        api(path, "POST", {"IsPublic": True}, status=204)
        assert dimensions(get_image(playlist_image, cookie=cookie)) == (45, 57)

        current = api("PseudoTV/Configuration")
        current["Broadcast"]["SharedLibraryIds"] = [tv_library, collection_library]
        api("PseudoTV/Configuration", "PUT", current)
        api(path, "POST", {"Ids": [*episode_ids, movies[0]["Id"]]}, status=204)
        get_image(playlist_image, cookie=cookie, expected=404)
        assert dimensions(get_image(playlist_image, token=viewer)) == (128, 80)
        api(path, "POST", {"Ids": episode_ids}, status=204)
        refreshed, cookie = native("LiveTv/Channels", viewer)
        playlist_image = route(next(entry for entry in refreshed["Items"] if entry["Id"] == playlist_channel["Id"]))
        assert dimensions(get_image(playlist_image, cookie=cookie)) == (45, 57)

        policy_path = "Users/" + viewer_id + "/Policy"
        policy = api("Users/" + viewer_id)["Policy"]
        policy["EnableAllFolders"] = False
        policy["EnabledFolders"] = [movie_library]
        api(policy_path, "POST", policy, status=204)
        get_image(playlist_image, cookie=cookie, expected=404)
        get_image(playlist_image, token=viewer, expected=404)
        policy["EnableAllFolders"] = True
        api(policy_path, "POST", policy, status=204)
        assert dimensions(get_image(playlist_image, cookie=cookie)) == (45, 57)
        policy["IsDisabled"] = True
        api(policy_path, "POST", policy, status=204)
        get_image(playlist_image, cookie=cookie, expected=404)
        get_image(playlist_image, token=viewer, expected=404)
    finally:
        api(path, "POST", {"IsPublic": True, "Ids": episode_ids}, status=204)
    print("PASS native public playlist artwork, private and nonshared members, policy changes and disabled viewers", flush=True)
finally:
    for viewer in users:
        api("Users/" + viewer, "DELETE", status=204)
    before["Revision"] = api("PseudoTV/Configuration")["Revision"]
    api("PseudoTV/Configuration", "PUT", before)

"""Verify bounded station graphic uploads, decoded overlay pixels, and artwork permissions."""

import json
import shutil
import subprocess
import sys
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode, urljoin, urlsplit
from urllib.request import Request
from uuid import UUID

from artwork import CHANNEL, create_user, dimensions, png, upload_image
from smoke import admin, api, auth, base, opener, port, request, root, wait

route = "PseudoTV/Watermarks"
ffmpeg = sys.argv[3]
assert 10240 <= port <= 65535 and (root / "smoke-channel.json").is_file()
pid = (root / "server.pid").read_text().strip()
cmdline = Path(f"/proc/{pid}/cmdline").read_bytes().split(b"\0")
assert f"--datadir={root / 'data'}".encode() in cmdline

original = api("PseudoTV/Configuration")
station_key = UUID(CHANNEL["configured"])
native = CHANNEL["native"]
users = []
uploads = []
default_path = None


def fixture_ffmpeg(args, data):
    process = subprocess.run([ffmpeg, "-nostdin", "-v", "error", *args], input=data, capture_output=True, timeout=30)
    assert process.returncode == 0, process.stderr.decode(errors="replace")
    return process.stdout


def upload(data, token=admin, expected=201):
    headers = {"Authorization": auth + (f', Token="{token}"' if token else ""),
               "Content-Type": "application/octet-stream"}
    try:
        with opener.open(Request(base + route, data=data, headers=headers, method="POST"), timeout=30) as reply:
            assert reply.status == expected == 201
            asset = json.load(reply)
            uploads.append(asset["Id"])
            assert UUID(reply.headers["Location"].rsplit("/", 1)[-1]) == UUID(asset["Id"])
            return asset["Id"]
    except HTTPError as error:
        assert error.code == expected, (error.code, expected)


def open_live(token=admin):
    info = api(f"Items/{native}/PlaybackInfo", token=token)
    offer = next(source for source in info["MediaSources"] if source.get("OpenToken"))
    return api("LiveStreams/Open", "POST", {"OpenToken": offer["OpenToken"], "ItemId": native},
               token=token)["MediaSource"]["LiveStreamId"]


def close_live(live, token=admin):
    query = urlencode({"liveStreamId": live})
    api(f"LiveStreams/Close?{query}", "POST", token=token, status=204)


def configure(graphic, default=None):
    configuration = api("PseudoTV/Configuration")
    configuration["Broadcast"].update({"Width": 640, "Height": 360, "DefaultGraphicWatermarkId": default})
    channel = next(item for item in configuration["Channels"] if UUID(item["Id"]) == station_key)
    channel["GraphicWatermark"] = graphic
    api("PseudoTV/Configuration", "PUT", configuration)
    return channel


def sample_output():
    live = open_live()
    try:
        path = f"Videos/{native}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live})
        with request(path) as response:
            until = time.monotonic() + 2.0
            data = bytearray()
            while time.monotonic() < until:
                payload = response.read(188 * 112)
                if not payload:
                    break
                data.extend(payload)
        assert len(data) > 188 * 100
        return fixture_ffmpeg(["-f", "mpegts", "-i", "pipe:0", "-ss", "0.1", "-vf", "crop=4:4:36:316,format=gray",
                               "-an", "-frames:v", "1", "-c:v", "rawvideo", "-threads:v", "1",
                               "-f", "rawvideo", "pipe:1"], data)
    finally:
        close_live(live)


def register_artwork_library(graphic):
    title = "PseudoTV Graphic Reference"
    source = root / "media/PseudoTV Fixture A (2026).mkv"
    directory = root / "watermark-artwork-fixture"
    assert source.is_file() and source.resolve() == source and directory.resolve() == directory
    directory.mkdir(exist_ok=True)
    sample = directory / "PseudoTV Graphic Reference (2026).mkv"
    if not sample.exists():
        shutil.copyfile(source, sample)
    library = next((item for item in api("Library/VirtualFolders") if item["Name"] == title), None)
    if library is None:
        query = urlencode({"name": title, "collectionType": "movies", "paths": directory, "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
            "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
            "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
        }}, status=204)
    else:
        assert library["Locations"] == [str(directory)]

    def find_indexed():
        source = next((item for item in api("PseudoTV/Sources")["Sources"] if item["Name"] == title), None)
        if source:
            movies = api("PseudoTV/Items?" + urlencode({"libraryId": source["Id"]}))["Items"]
            if movies:
                return source["Id"], movies[0]["Id"]
        return None

    library, item = wait("indexed station graphic library", find_indexed)
    upload_image(item, "Logo", graphic)
    return library, item


def artwork_revocation(settings, graphic, viewer, token, station):
    library, artwork_id = register_artwork_library(graphic)
    configuration = api("PseudoTV/Configuration")
    shared = configuration["Broadcast"]["SharedLibraryIds"][:]
    configuration["Broadcast"]["SharedLibraryIds"].append(library)
    configuration["Broadcast"]["Hls"]["Enabled"] = True
    channel = next(item for item in configuration["Channels"] if UUID(item["Id"]) == station_key)
    channel["LogoItemId"] = artwork_id
    channel["GraphicWatermark"] = {**settings, "UseChannelArtwork": True}
    api("PseudoTV/Configuration", "PUT", configuration)

    preview = route + "/ChannelArtwork?" + urlencode({"itemId": artwork_id, "number": station["Number"]})
    assert dimensions(api(preview)) == (40, 30)
    api(preview, token=token, status=403)
    live = open_live()
    try:
        master = f"Videos/{native}/master.m3u8?" + urlencode({"liveStreamId": live})
        media = next(line for line in api(master).decode().splitlines() if line and not line.startswith("#"))
        playlist = api(media, token=None).decode()
        relative = next(line for line in playlist.splitlines() if line and not line.startswith("#"))
        fragment = urlsplit(urljoin(media, relative)).path
        assert api(fragment)[4:8] == b"moof"
        api(fragment, token=token, status=404)

        policy = api("Users/" + viewer)["Policy"]
        policy.update(EnableAllFolders=False, EnabledFolders=shared)
        api("Users/" + viewer + "/Policy", "POST", policy, status=204)
        api(preview, status=404)
        api(fragment, status=404)
        assert any(channel["Id"] == native for channel in api("LiveTv/Channels", token=token)["Items"])
    finally:
        close_live(live)
    print("PASS Library logo restriction revoked preview and an already generated HLS segment while the programme remained shared.", flush=True)


def verify_no_roster(token):
    api(route, token=token, status=401 if token is None else 403)


try:
    viewer, token = create_user("graphic viewer", users)
    verify_no_roster(None)
    verify_no_roster(token)
    graphic = png(40, 30, (255, 255, 255, 255))
    upload(graphic, token=None, expected=401)
    upload(graphic, token=token, expected=403)
    upload(b"<?xml version='1.0'?><svg/>", expected=400)
    upload(b"\x89PNG\r\n\x1a\n" + bytes(32), expected=400)
    upload(png(2048, 2049, (200, 200, 200, 255)), expected=400)
    upload(bytes(2 * 1024 * 1024 + 1), expected=413)

    default = upload(graphic)
    default_path = f"{route}/{default}"
    for codec in ("mjpeg", "libwebp"):
        data = fixture_ffmpeg(["-f", "png_pipe", "-i", "pipe:0", "-frames:v", "1", "-c:v", codec,
                               "-threads:v", "1", "-f", "image2pipe", "pipe:1"], graphic)
        image_id = upload(data)
        assert dimensions(api(f"{route}/{image_id}")) == (40, 30)

    assert {item["Id"] for item in api(route)} >= set(uploads)
    with request(default_path) as result:
        assert "no-store" in result.headers["Cache-Control"]
        assert dimensions(result.read()) == (40, 30)
    api(default_path, token=token, status=403)
    api(default_path, "DELETE", token=token, status=403)
    api(f"{route}/unregistered-file.png", status=404)

    settings = {"Enabled": True, "Position": "BottomLeft", "OpacityPercent": 100, "SizePercent": 10,
                "HorizontalMarginPercent": 5, "VerticalMarginPercent": 3, "SuppressFillers": True}
    station = configure(settings, default)
    assert api("PseudoTV/Configuration")["Broadcast"]["DefaultGraphicWatermarkId"] == default
    marked = sample_output()
    assert len(marked) == 16 and min(marked) > 235, list(marked)
    print(f"PASS Administrator-only canonical PNG, JPEG and WebP uploads, size limits and native MPEG-TS graphic ({min(marked)} luma).",
          flush=True)

    artwork_revocation(settings, graphic, viewer, token, station)
finally:
    previous = api("PseudoTV/Configuration")
    original["Revision"] = previous["Revision"]
    api("PseudoTV/Configuration", "PUT", original)
    for upload_id in uploads:
        api(f"{route}/{upload_id}", "DELETE", status=204)
    if default_path:
        api(default_path, status=404)
    for viewer in users:
        api("Users/" + viewer, "DELETE", status=204)

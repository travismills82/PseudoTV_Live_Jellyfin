"""Decode separate language selections through concurrent native MPEG-TS and HLS sessions."""

from array import array
from concurrent.futures import ThreadPoolExecutor
import re
import secrets
import subprocess
import sys
from urllib.parse import urlencode, urljoin, urlsplit
from uuid import UUID

from smoke import api, refresh_guide, request, root, wait

FFMPEG = sys.argv[3]
LIBRARY = "PseudoTV Live Multilingual Audio"
NUMBER = 876


def fixture():
    folder = root / "live-audio-media"
    folder.mkdir(exist_ok=True)
    assert folder.resolve() == folder
    video = folder / "Multilingual Audio Fixture.mkv"
    if not video.is_file():
        subtitle = root / "multilingual-audio-fixture.srt"
        subtitle.write_text("1\n00:00:01,000 --> 00:00:03,000\nAudio fixture\n")
        subprocess.run(
            [FFMPEG, "-v", "error", "-nostdin", "-y",
             "-f", "lavfi", "-i", "color=c=blue:s=320x180:r=25:d=40",
             "-f", "lavfi", "-i", "sine=f=440:r=48000:d=40",
             "-f", "lavfi", "-i", "sine=f=880:r=48000:d=40",
             "-i", str(subtitle), "-map", "0:v", "-map", "1:a", "-map", "3:s", "-map", "2:a",
             "-c:v", "libx264", "-preset", "ultrafast", "-threads:v", "2", "-c:a", "aac", "-c:s", "srt",
             "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=spa",
             "-disposition:a:0", "default", "-disposition:a:1", "0", str(video)],
            check=True, timeout=60,
        )
    if not any(entry["Name"] == LIBRARY for entry in api("Library/VirtualFolders")):
        query = urlencode({"name": LIBRARY, "collectionType": "movies", "paths": folder,
                           "refreshLibrary": "true"})
        api("Library/VirtualFolders?" + query, "POST", {"LibraryOptions": {
            "EnableRealtimeMonitor": False, "EnableInternetProviders": False,
            "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}],
        }}, status=204)

    def indexed():
        for source in api("PseudoTV/Sources")["Sources"]:
            if source["Name"] == LIBRARY:
                items = api("PseudoTV/Items?" + urlencode({"libraryId": source["Id"]}))["Items"]
                if items:
                    return source["Id"], items[0]["Id"]
        return None

    return wait("indexed multilingual audio fixture", indexed)


def configure_viewer(user_id, language, use_default=False):
    settings = api("Users/" + user_id)["Configuration"]
    settings.update(AudioLanguagePreference=language, PlayDefaultAudioTrack=use_default,
                    RememberAudioSelections=False, SubtitleMode="None")
    api("Users/Configuration?" + urlencode({"userId": user_id}), "POST", settings, status=204)


def create_viewer(users, language):
    username = "Audio qualification " + secrets.token_hex(4)
    password = secrets.token_urlsafe(24)
    user_id = api("Users/New", "POST", {"Name": username, "Password": password})["Id"]
    users.append(user_id)
    configure_viewer(user_id, language)
    response = api("Users/AuthenticateByName", "POST", {"Username": username, "Pw": password}, token=None)
    return user_id, response["AccessToken"]


def open_stream(channel, viewer):
    source = next(row for row in api(f"Items/{channel}/PlaybackInfo", token=viewer)["MediaSources"]
                  if row.get("OpenToken"))
    response = api("LiveStreams/Open", "POST", {"ItemId": channel, "OpenToken": source["OpenToken"]}, token=viewer)
    return response["MediaSource"]["LiveStreamId"]


def close_stream(live_id, viewer):
    api("LiveStreams/Close?" + urlencode({"liveStreamId": live_id}), "POST", token=viewer, status=204)


def transport_url(channel, live_id):
    return f"Videos/{channel}/stream.ts?" + urlencode({"static": "true", "liveStreamId": live_id})


def capture_transport(channel, live_id, viewer):
    with request(transport_url(channel, live_id), token=viewer) as response:
        payload = response.read(188 * 350)
    assert payload and payload[::188] == b"G" * (len(payload) // 188)
    return payload


def capture_hls(channel, live_id, viewer, other_viewer):
    master = f"Videos/{channel}/master.m3u8?" + urlencode({"liveStreamId": live_id})
    variant = next(line for line in api(master, token=viewer).decode().splitlines()
                   if line and not line.startswith("#"))
    media = urlsplit(variant).path
    playlist = api(media, token=viewer).decode()
    init = urlsplit(urljoin(media, re.search(r'#EXT-X-MAP:URI="([^"]+)', playlist)[1])).path
    segment = next(line for line in playlist.splitlines() if line and not line.startswith("#"))
    fragment = urlsplit(urljoin(media, segment)).path
    for path in (media, init, fragment):
        api(path, token=other_viewer, status=404)
    return api(init, token=viewer) + api(fragment, token=viewer)


def assert_frequency(payload, container, expected):
    audio = subprocess.check_output(
        [FFMPEG, "-v", "error", "-f", container, "-i", "pipe:0", "-map", "0:a:0",
         "-t", "1", "-ac", "1", "-ar", "48000", "-f", "s16le", "pipe:1"],
        input=payload, timeout=20,
    )
    samples = array("h", audio)
    if sys.byteorder != "little":
        samples.byteswap()
    section = samples[4800:24000]
    assert len(section) == 19200
    crossings = sum(previous <= 0 < current for previous, current in zip(section, section[1:]))
    measured = crossings * 48000 / len(section)
    assert abs(measured - expected) < 20, (container, measured, expected)
    return measured


def run():
    library, item = fixture()
    original = api("PseudoTV/Configuration")
    assert all(channel["Number"] != NUMBER for channel in original["Channels"])
    draft = {
        **original, "Channels": [{"Id": str(UUID(int=NUMBER)), "Number": NUMBER,
                                  "Name": "Multilingual Audio", "Sources": {"ItemIds": [item]}}],
        "Schedule": {**original["Schedule"], "GuideDays": 1, "ProtectedMinutes": 0,
                     "HistoryHours": 0, "MaximumEntriesPerChannel": 600},
        "Broadcast": {**original["Broadcast"], "Enabled": True, "Width": 640, "Height": 360,
                      "SharedLibraryIds": [library], "HardwareAcceleration": "Software",
                      "MaximumStreams": 4},
    }
    users, live = [], []
    try:
        api("PseudoTV/Configuration", "PUT", draft)
        refresh_guide()
        channel = wait("native multilingual station", lambda: next(
            (row["Id"] for row in api("LiveTv/Channels")["Items"] if row["ChannelNumber"] == str(NUMBER)), None))
        spanish_user, spanish = create_viewer(users, "spa")
        _, english = create_viewer(users, "eng")
        spanish_id = open_stream(channel, spanish)
        live.append((spanish_id, spanish))
        english_id = open_stream(channel, english)
        live.append((english_id, english))
        assert spanish_id != english_id
        api(transport_url(channel, spanish_id), token=english, status=404)
        with ThreadPoolExecutor(max_workers=2) as workers:
            ts = workers.submit(capture_transport, channel, spanish_id, spanish)
            hls = workers.submit(capture_hls, channel, english_id, english, spanish)
            spanish_hz = assert_frequency(ts.result(), "mpegts", 880)
            english_hz = assert_frequency(hls.result(), "mov", 440)
        while live:
            close_stream(*live.pop())

        configure_viewer(spanish_user, "spa", use_default=True)
        fallback_id = open_stream(channel, spanish)
        live.append((fallback_id, spanish))
        default_hz = assert_frequency(capture_transport(channel, fallback_id, spanish), "mpegts", 440)
        close_stream(*live.pop())

        wait("multilingual stream cleanup",
             lambda: api("PseudoTV/Diagnostics")["Streaming"]["FfmpegProcesses"] == 0, 15)
        print(f"PASS Native Live TV independent language selection (Spanish MPEG-TS {spanish_hz:g} Hz, "
              f"English HLS {english_hz:g} Hz), file default ({default_hz:g} Hz), authorization and cleanup.")
    finally:
        for session in live:
            close_stream(*session)
        for user_id in users:
            api("Users/" + user_id, "DELETE", status=204)
        original["Revision"] = api("PseudoTV/Configuration")["Revision"]
        api("PseudoTV/Configuration", "PUT", original)


if __name__ == "__main__":
    run()

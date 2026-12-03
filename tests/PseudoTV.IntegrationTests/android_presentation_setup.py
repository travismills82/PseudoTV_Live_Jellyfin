"""Enable caption and graphic test patterns on an isolated Android fixture."""

import argparse
import io
import json
import sys
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import Request
from uuid import UUID

from PIL import Image, ImageDraw

from android_dvr_setup import require_isolation
from artwork import upload_image
from smoke import admin, api, auth, base, opener, refresh_guide, root, wait


def restore(backup, incoming, sidecar):
    saved = json.loads(backup.read_text())
    current = api("PseudoTV/Configuration")
    current["Channels"] = saved["channels"]
    api("PseudoTV/Configuration", "PUT", current)
    if incoming.is_file():
        graphic = UUID(incoming.read_text().strip())
        api(f"PseudoTV/Watermarks/{graphic}", "DELETE", status=204)
    if sidecar.is_file() and sidecar.read_text() == CAPTION:
        sidecar.unlink()
    print("Restored the isolated channels and removed the test watermark and subtitle sidecar.")


CAPTION = """1
00:00:00,100 --> 00:00:18,000
PSEUDOTV ANDROID CAPTION

2
00:00:18,500 --> 00:00:21,500
NEXT PROGRAMME SOON
"""


def prepare(backup, incoming, sidecar):
    fixture = json.loads((root / "accuracy-channels.json").read_text())
    source = next(item for item, clip in fixture["clips"].items() if clip == 1)
    config = api("PseudoTV/Configuration")
    assert len(fixture["channels"]) == 3
    item = api(f"Items/{source}?{urlencode({'fields':'Path'})}")
    assert Path(item["Path"]) == sidecar.with_suffix("").with_suffix(".mkv")
    with backup.open("x") as saved:
        json.dump({"channels": config["Channels"]}, saved)
    with sidecar.open("x") as caption:
        caption.write(CAPTION)

    try:
        # Refresh only synthetic Jellyfin metadata and wait for Jellyfin to index its sidecar.
        api("Library/Refresh", "POST", status=204)

        def indexed():
            info = api(f"Items/{source}/PlaybackInfo")
            return any(track.get("IsExternal") and track.get("Type") == "Subtitle"
                       for media in info.get("MediaSources", []) for track in media.get("MediaStreams", []))

        wait("indexed external Android caption", indexed, seconds=75)
        pic = Image.new("RGBA", (120, 64), (0, 0, 0, 0))
        draw = ImageDraw.Draw(pic)
        draw.rounded_rectangle((0, 0, 119, 63), 12, fill=(95, 26, 202, 255))
        draw.rectangle((12, 12, 33, 50), fill=(247, 64, 157, 255))
        draw.text((42, 26), "PTV TEST", fill=(255, 255, 255, 255))
        out = io.BytesIO()
        pic.save(out, format="PNG")
        headers = {"Authorization": f'{auth}, Token="{admin}"', "Content-Type": "image/png"}
        with opener.open(Request(base + "PseudoTV/Watermarks", data=out.getvalue(),
                                 headers=headers, method="POST"), timeout=15) as response:
            assert response.status == 201
            graphic = UUID(json.load(response)["Id"])
        incoming.write_text(str(graphic) + "\n")

        poster = Image.new("RGBA", (120, 180), (7, 177, 138, 255))
        poster_draw = ImageDraw.Draw(poster)
        poster_draw.rectangle((18, 18, 101, 153), outline=(251, 246, 95, 255), width=5)
        poster_draw.text((27, 73), "ACCURACY", fill=(255, 255, 255, 255))
        payload = io.BytesIO()
        poster.save(payload, format="PNG")
        upload_image(source, "Primary", payload.getvalue())

        config = api("PseudoTV/Configuration")
        active = {UUID(item["configured"]) for item in fixture["channels"]}
        for channel in config["Channels"]:
            if UUID(channel["Id"]) not in active:
                channel["Enabled"] = False
                continue
            channel["Subtitles"] = {"Mode": "Preferred", "Language": "en"}
            channel["GraphicWatermark"] = {
                "Enabled": True, "UploadId": str(graphic), "Position": "TopRight", "OpacityPercent": 100,
                "SizePercent": 20, "HorizontalMarginPercent": 3, "VerticalMarginPercent": 3,
                "SuppressFillers": True,
            }
        api("PseudoTV/Configuration", "PUT", config)
        refresh_guide()
    except Exception:
        restore(backup, incoming, sidecar)
        raise
    print("Android fixture configured with a visible caption, transparent station logo and original poster.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root")
    parser.add_argument("port")
    parser.add_argument("backup", type=Path)
    parser.add_argument("--restore", action="store_true")
    args = parser.parse_args()
    require_isolation()
    sidecar = root / "accuracy-media/movies/Accuracy A Movie (2026).en.srt"
    assert sidecar.resolve() == sidecar
    incoming = args.backup.with_suffix(".upload")
    if args.restore:
        restore(args.backup, incoming, sidecar)
    else:
        prepare(args.backup, incoming, sidecar)

"""Validate native PseudoTV images on the standalone synthetic-medialibrary fixture."""
import base64
import json
import os
import secrets
import struct
import zlib
from datetime import datetime, timezone
from http.cookies import SimpleCookie
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit
from urllib.request import Request
from uuid import UUID, uuid4

from smoke import admin, api, auth, base, opener, request, root

CHANNEL = json.loads((root / "smoke-channel.json").read_text())
FIXTURE = "PseudoTV Synthetic Smoke"
COOKIE = "PseudoTVArtwork"


def png(width, height, color):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress((b"\x00" + bytes(color) * width) * height))
            + chunk(b"IEND", b""))


def upload_image(identifier, kind, image):
    data = base64.b64encode(image)
    flags = {"Authorization": f'{auth}, Token="{admin}"', "Content-Type": "image/png"}
    with opener.open(Request(f"{base}Items/{identifier}/Images/{kind}", data=data, headers=flags, method="POST"), timeout=30) as response:
        assert response.status == 204


def upload(identifier, kind, width, height, color):
    upload_image(identifier, kind, png(width, height, color))


def native(path, token):
    with request(path, token=token) as response:
        cookies = SimpleCookie(response.headers["Set-Cookie"] or "")
        assert COOKIE in cookies, f"{path} did not issue an artwork-only session"
        lease = cookies[COOKIE]
        assert lease["httponly"] and lease["samesite"].lower() == "strict" and lease["path"] == "/Items"
        assert response.headers["Cache-Control"] == "private, no-store"
        return json.load(response), f"{COOKIE}={lease.value}"


def get_image(path, cookie=None, token=None, expected=200):
    headers = {"If-None-Match": '"stale-guide-tag"'}
    if cookie:
        headers["Cookie"] = cookie
    if token:
        headers["Authorization"] = f'{auth}, Token="{token}"'
    try:
        with opener.open(Request(base + path, headers=headers), timeout=30) as response:
            assert response.status == expected, (response.status, expected)
            assert response.headers.get("Cache-Control") == "private, no-store"
            assert response.headers["Content-Type"].startswith("image/")
            return response.read()
    except HTTPError as error:
        if error.code != expected:
            raise AssertionError(f"image request expected {expected}, got {error.code}") from None


def create_user(label, users):
    name = f"PseudoTV artwork {label} {secrets.token_hex(5)}"
    password = secrets.token_urlsafe(24)
    user = api("Users/New", "POST", {"Name": name, "Password": password})
    users.append(user["Id"])
    token = api("Users/AuthenticateByName", "POST", {"Username": name, "Pw": password}, token=None)["AccessToken"]
    return user["Id"], token


def configure(logo, publish):
    config = api("PseudoTV/Configuration")
    config["Broadcast"]["PublishProgrammeMetadata"] = publish
    station = next(c for c in config["Channels"] if UUID(c["Id"]) == UUID(CHANNEL["configured"]))
    station["LogoItemId"] = logo
    api("PseudoTV/Configuration", "PUT", config)


def route(item, kind="Primary"):
    tag = item["BackdropImageTags"][0] if kind == "Backdrop" else item["ImageTags"][kind]
    address = f'Items/{item["Id"]}/Images/{kind}'
    if kind == "Backdrop":
        address += "/0"
    return f"{address}?" + urlencode({"tag": tag, "maxWidth": 440})


def dimensions(image):
    if image.startswith(b"\x89PNG\r\n\x1a\n"):
        return struct.unpack(">II", image[16:24])
    if image[0:4] == b"RIFF" and image[8:12] == b"WEBP":
        if image[12:16] == b"VP8X":
            return (1 + int.from_bytes(image[24:27], "little"), 1 + int.from_bytes(image[27:30], "little"))
        if image[12:16] == b"VP8 " and image[23:26] == b"\x9d\x01\x2a":
            return tuple(value & 0x3fff for value in struct.unpack("<HH", image[26:30]))
        if image[12:16] == b"VP8L" and image[20] == 0x2f:
            packed = int.from_bytes(image[21:25], "little")
            return (1 + (packed & 0x3fff), 1 + ((packed >> 14) & 0x3fff))
    raise AssertionError("Expected image with PNG or WebP geometry")


def channel(token):
    result, cookie = native("LiveTv/Channels", token)
    return next(c for c in result["Items"] if c["Id"] == CHANNEL["native"]), cookie


def web_artwork(programme):
    from playwright.sync_api import expect, sync_playwright

    site = base + "web/index.html"
    screenshots = root.parent / ".artifacts" / "screenshots"
    screenshots.mkdir(parents=True, exist_ok=True)

    def primary(response, identifier):
        return urlsplit(response.url).path.casefold() == f"/Items/{identifier}/Images/Primary".casefold()

    with sync_playwright() as playwright:
        chrome = os.environ.get("PSEUDOTV_CHROME")
        browser = playwright.chromium.launch(executable_path=chrome, channel=None if chrome else "chrome", headless=True)
        page = browser.new_page(viewport={"width": 1440, "height": 900})
        responses = []

        def track(response):
            path = urlsplit(response.url).path
            if path.lower().startswith(("/livetv/", "/items/")):
                responses.append(f"{response.status} {path}")

        page.on("response", track)
        page.goto(site)
        page.locator("#txtManualName").fill("PseudoTV Test Admin")
        page.locator("#txtManualPassword").fill((root / "admin.password").read_text().strip())
        page.get_by_role("button", name="Sign In", exact=True).click()
        page.wait_for_url("**/home*", timeout=15_000)
        with page.expect_response(lambda response: primary(response, CHANNEL["native"]), timeout=20_000) as pending:
            page.goto(site + "#/livetv?tab=2")
        listing = pending.value
        assert listing.status == 200 and dimensions(listing.body()) == (47, 31)
        try:
            with page.expect_response(lambda response: primary(response, CHANNEL["native"]), timeout=20_000) as pending:
                page.goto(site + "#/livetv?tab=1")
                expect(page.locator(".guideChannelImage").first).to_be_visible(timeout=20_000)
        except Exception as error:
            error.add_note("Guide responses: " + ", ".join(responses[-18:]))
            raise
        logo = pending.value
        assert logo.status == 200 and logo.headers.get("cache-control") == "private, no-store"
        assert dimensions(logo.body()) == (47, 31)
        assert "authorization" not in logo.request.all_headers()
        page.screenshot(path=screenshots / "native-artwork-guide.png")
        responses.clear()
        try:
            with page.expect_response(lambda response: primary(response, programme), timeout=10_000) as pending:
                page.goto(site + f"#/details?id={programme}")
        except Exception as error:
            error.add_note("Programme responses: " + ", ".join(responses[-18:]))
            raise
        picture = pending.value
        assert picture.status == 200 and picture.headers.get("cache-control") == "private, no-store"
        assert dimensions(picture.body()) == (47, 31)
        page.screenshot(path=screenshots / "native-artwork-programme.png")
        browser.close()
    print("PASS stock Jellyfin Web loaded native channel and programme artwork", flush=True)


def main():
    fixture = next(f for f in api("Library/VirtualFolders") if f["Name"] == FIXTURE)
    assert fixture["Locations"] == [str(root / "media")], "Require the isolated synthetic library"
    fixture_ids = [entry["Id"] for entry in api("PseudoTV/Items")["Items"] if entry["Title"].startswith("PseudoTV Fixture")]
    assert len(fixture_ids) == 3
    original = api("PseudoTV/Configuration")
    original_station = next(c for c in original["Channels"] if UUID(c["Id"]) == UUID(CHANNEL["configured"]))
    users = []
    try:
        viewer_id, viewer = create_user("A", users)
        _, other = create_user("B", users)
        for identifier in fixture_ids:
            upload(identifier, "Primary", 47, 31, (20, 80, 180, 128))
            upload(identifier, "Backdrop", 59, 33, (90, 35, 145, 255))
        configure(fixture_ids[0], True)
        station, grant = channel(viewer)
        image_path = route(station)
        protected = get_image(image_path, cookie=grant)
        assert dimensions(protected) == (47, 31)
        assert get_image(image_path, token=viewer) == protected
        indexed_logo = image_path.replace("/Primary?", "/Primary/1?")
        get_image(indexed_logo, cookie=grant, expected=404)
        get_image(image_path, expected=404)
        _, unrelated_cookie = channel(other)
        get_image(image_path, cookie=unrelated_cookie, expected=404)
        get_image(image_path, cookie=grant, token="invalid-credential", expected=404)

        query = "LiveTv/Programs?" + urlencode({
            "channelIds": CHANNEL["native"], "limit": 12, "sortBy": "StartDate",
            "minEndDate": datetime.now(timezone.utc).isoformat(),
        })
        guide, guide_cookie = native(query, viewer)
        assert guide_cookie == grant, "Parallel guide requests must retain their artwork scope"
        for programme in (guide["Items"][0], guide["Items"][-1]):
            detail, detail_cookie = native("LiveTv/Programs/" + programme["Id"], viewer)
            assert dimensions(get_image(route(detail), cookie=detail_cookie)) == (47, 31)
            assert dimensions(get_image(route(detail, "Backdrop"), cookie=detail_cookie)) == (59, 33)
        for detail_path in (f'Items/{programme["Id"]}', f'Users/{viewer_id}/Items/{programme["Id"]}'):
            detail, detail_cookie = native(detail_path, viewer)
            assert dimensions(get_image(route(detail), cookie=detail_cookie)) == (47, 31)

        if os.environ.get("PSEUDOTV_TEST_ARTWORK_WEB") == "1":
            web_artwork(guide["Items"][-1]["Id"])

        upload(fixture_ids[0], "Primary", 49, 35, (180, 80, 20, 255))
        updated, grant = channel(viewer)
        assert route(updated) != image_path
        assert dimensions(get_image(route(updated), cookie=grant)) == (49, 35)
        get_image(image_path, cookie=grant, expected=404)

        configure(str(uuid4()), True)
        fallback, grant = channel(viewer)
        assert dimensions(get_image(route(fallback), cookie=grant)) == (128, 80)

        try:
            upload_image(fixture_ids[0], "Primary", b"\x89PNG\r\n\x1a\ninvalid fixture")
        except HTTPError as error:
            assert error.code in (400, 415, 422), error.code
        else:
            configure(fixture_ids[0], True)
            invalid, grant = channel(viewer)
            assert dimensions(get_image(route(invalid), cookie=grant)) == (128, 80)
            upload(fixture_ids[0], "Primary", 49, 35, (180, 80, 20, 255))

        configure(fixture_ids[0], True)
        station, grant = channel(viewer)
        saved_image = route(station)
        policy = api("Users/" + viewer_id)["Policy"]
        policy["EnableAllFolders"] = False
        policy["EnabledFolders"] = [fixture["ItemId"]]
        api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
        limited_station, limited_grant = channel(viewer)
        assert limited_station["Name"] == station["Name"], "A viewer with the shared source on their allowlist should see the station name"
        assert dimensions(get_image(route(limited_station), cookie=limited_grant)) == (49, 35)
        programmes, _ = native(query, viewer)
        known_titles = {row["Id"]: row["Name"] for row in guide["Items"] if row["Name"].startswith("PseudoTV Fixture")}
        assert any(known_titles.get(row["Id"]) == row["Name"] for row in programmes["Items"])

        policy["BlockedTags"] = ["Qualification restricted"]
        api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
        get_image(saved_image, cookie=limited_grant, expected=404)
        assert next(c for c in api("LiveTv/Channels", token=viewer)["Items"] if c["Id"] == CHANNEL["native"])["Name"] == "PseudoTV 11"
        policy["BlockedTags"] = []

        policy["EnabledFolders"] = []
        api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
        get_image(saved_image, cookie=grant, expected=404)
        get_image(saved_image, token=viewer, expected=404)
        get_image(route(guide["Items"][0], "Backdrop"), cookie=grant, expected=404)
        policy["EnableAllFolders"] = True
        api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
        assert dimensions(get_image(saved_image, cookie=grant)) == (49, 35)
        for permission in ("EnableLiveTvAccess", "EnableMediaPlayback", "IsDisabled"):
            previous = policy[permission]
            policy[permission] = not previous
            api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
            get_image(saved_image, cookie=grant, expected=404)
            get_image(saved_image, token=viewer, expected=404)
            policy[permission] = previous
            api("Users/" + viewer_id + "/Policy", "POST", policy, status=204)
        remaining_viewer, remaining_grant = channel(other)
        remaining_image = route(remaining_viewer)
        assert dimensions(get_image(remaining_image, cookie=remaining_grant)) == (49, 35)
        api("Sessions/Logout", "POST", token=other, status=204)
        get_image(remaining_image, cookie=remaining_grant, expected=404)
        print("PASS native channel logos, programme posters and backdrops, generated PNG, scoped browser images, artwork updates, and immediate access revocation")
    finally:
        for viewer in users:
            api("Users/" + viewer, "DELETE", status=204)
        configure(original_station.get("LogoItemId"), original["Broadcast"]["PublishProgrammeMetadata"])


if __name__ == "__main__":
    main()

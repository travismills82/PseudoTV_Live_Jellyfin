"""Exercise stock Jellyfin Web with an isolated browser profile."""
import json
import os
import re
import sys
import time
from pathlib import Path

from playwright.sync_api import expect, sync_playwright

from artwork import png

root = Path(sys.argv[1])
site = f"http://127.0.0.1:{int(sys.argv[2])}/web/index.html"
screenshots = Path(sys.argv[3])
screenshots.mkdir(parents=True, exist_ok=True)
channel = json.loads((root / "smoke-channel.json").read_text())["native"]

with sync_playwright() as playwright:
    browser = playwright.chromium.launch(
        executable_path=os.environ.get("PSEUDOTV_CHROME"),
        channel=None if os.environ.get("PSEUDOTV_CHROME") else "chrome",
        headless=True,
        args=["--autoplay-policy=no-user-gesture-required"],
    )
    page = browser.new_page(viewport={"width": 1360, "height": 960})
    page.goto(site)
    page.locator("#txtManualName").fill("PseudoTV Test Admin")
    page.locator("#txtManualPassword").fill((root / "admin.password").read_text().strip())
    page.get_by_role("button", name="Sign In", exact=True).click()
    page.wait_for_url("**/home*", timeout=15_000)

    source_requests = []
    page.on("request", lambda request: source_requests.append(request.url)
            if "/PseudoTV/Sources" in request.url else None)
    page.goto(site + "#/configurationpage?name=PseudoTV")
    dashboard = page.locator("#pseudoTvConfiguration")
    expect(dashboard.locator("[data-workspace]")).to_be_visible(timeout=15_000)
    expect(dashboard.get_by_text("11 · Synthetic Linear", exact=True)).to_be_visible()
    assert not source_requests, "Opening the channel list should not fetch or scan media sources"
    dashboard.locator("[data-channel-origin]").select_option("manual")
    expect(dashboard.locator("[data-channels] .pseudotv-channel")).to_have_count(1)
    dashboard.locator("[data-channel-origin]").select_option("all")
    first_row = dashboard.locator("[data-channels] .pseudotv-channel").first
    expect(first_row.locator(".pseudotv-actions").get_by_role("button", name="Edit")).to_be_visible()
    neutral_buttons = dashboard.locator("nav button, [data-channels] .pseudotv-actions button")
    assert neutral_buttons.evaluate_all("""buttons => {
        const canvas = new OffscreenCanvas(1, 1).getContext('2d');
        return buttons.length > 4 && buttons.every(button => {
            const background = getComputedStyle(button).backgroundColor;
            canvas.clearRect(0, 0, 1, 1);
            canvas.fillStyle = background;
            canvas.fillRect(0, 0, 1, 1);
            return canvas.getImageData(0, 0, 1, 1).data[3] < 100 &&
                getComputedStyle(button).color === getComputedStyle(button.parentElement).color;
        });
    }"""), "Neutral buttons should use a translucent background and inherit the theme's readable ink."
    dashboard.locator("nav").screenshot(path=screenshots / "dashboard-navigation.png")
    dashboard.get_by_role("button", name="Settings", exact=True).click()
    settings_panel = dashboard.locator("[data-settings-panel]")
    expect(settings_panel.locator("fieldset").first).to_be_visible()
    assert source_requests, "Opening settings should load source selectors on demand"
    expect(settings_panel.locator('[name="AutomaticAdditionsPerRefresh"]')).to_have_value("25")
    expect(settings_panel.locator('[name="RefreshFutureProgrammingOnLibraryChange"]')).to_be_checked()
    expect(settings_panel.locator('[name="PublishGuideOnLineupRefresh"]')).to_be_checked()
    expect(settings_panel.get_by_label("Native guide days (Jellyfin)")).to_have_value("3")
    expect(settings_panel.get_by_label("Follow Jellyfin viewer subtitle preferences by default")).not_to_be_checked()
    assert {"Genres", "Directories"} <= set(settings_panel.locator('[name="IncludedCategories"]').evaluate(
        "field => [...field.selectedOptions].map(option => option.value)"
    ))
    desktop = settings_panel.locator(".pseudotv-fields").first.evaluate(
        "row => Array.from(row.querySelectorAll('input'), input => input.getBoundingClientRect().x)"
    )
    assert len(set(desktop)) == 3, desktop
    settings_panel.screenshot(path=screenshots / "dashboard-settings-desktop.png")
    page.set_viewport_size({"width": 390, "height": 844})
    expect(settings_panel.get_by_label("Starting number")).to_be_visible()
    narrow = settings_panel.locator(".pseudotv-fields").first.evaluate(
        "row => Array.from(row.querySelectorAll('input'), input => input.getBoundingClientRect().y)"
    )
    assert len(set(narrow)) == 3, narrow
    assert settings_panel.evaluate("panel => panel.scrollWidth <= panel.clientWidth + 1")
    settings_panel.screenshot(path=screenshots / "dashboard-settings-mobile.png")
    page.set_viewport_size({"width": 1360, "height": 960})
    automatic_limit = settings_panel.get_by_label("Maximum automatic channels")
    previous_limit = automatic_limit.input_value()
    save_settings = settings_panel.get_by_role("button", name="Save settings", exact=True)
    automatic_limit.fill("1")
    save_settings.click()
    expect(dashboard.locator("[data-overview]")).to_contain_text("paused by limit", timeout=15_000)
    channel_state = dashboard.locator("[data-channel-state]")
    channel_state.select_option("paused")
    paused = dashboard.locator("[data-channels] .pseudotv-channel").first
    expect(paused).to_contain_text("(paused by limit)")
    expect(paused.get_by_role("button", name="Preview", exact=True)).to_be_disabled()
    automatic_limit.fill(previous_limit)
    save_settings.click()
    expect(dashboard.locator("[data-overview]")).not_to_contain_text("paused by limit", timeout=15_000)
    channel_state.select_option("all")
    settings_panel.locator("summary").first.click()
    print("PASS Jellyfin Web settings navigation, layout and automatic limit pause and restore.", flush=True)
    dashboard.get_by_role("button", name="Networks & streaming", exact=True).click()
    network_panel = dashboard.locator("[data-network-panel]")
    expect(network_panel.get_by_label("TVmaze for original TV networks and streaming outlets by season")).not_to_be_checked()
    tvdb = network_panel.get_by_label("TheTVDB for original TV networks and movie company credits")
    imdb = network_panel.get_by_label("IMDb for production and distributor credits from a licensed local export")
    expect(tvdb).not_to_be_checked()
    expect(imdb).not_to_be_checked()
    expect(network_panel.get_by_role("link", name="TheTVDB setup")).to_be_visible()
    expect(network_panel.get_by_role("link", name="IMDb setup")).to_be_visible()
    for provider in (tvdb, imdb):
        provider.check()
    network_panel.get_by_role("button", name="Save metadata settings").click()
    expect(dashboard.locator("[data-status]")).to_contain_text("Metadata settings saved")
    page.reload()
    dashboard.get_by_role("button", name="Networks & streaming", exact=True).click()
    for provider in (tvdb, imdb):
        expect(provider).to_be_checked()
        provider.uncheck()
    network_panel.get_by_role("button", name="Save metadata settings").click()
    expect(dashboard.locator("[data-status]")).to_contain_text("Metadata settings saved")
    expect(network_panel.get_by_label("Streaming-service TV", exact=True)).to_be_checked()
    expect(network_panel.get_by_label("Current streaming availability", exact=True)).not_to_be_checked()
    network_panel.get_by_role("button", name="Preview network channels").click()
    expect(network_panel.locator("[data-network-preview-status]")).to_contain_text("existing channels keep their IDs")
    network_panel.locator("[data-network-search]").fill("PseudoTV Fixture A")
    network_panel.get_by_role("button", name="Search library").click()
    network_panel.locator("[data-network-results]").get_by_role("button", name="PseudoTV Fixture A", exact=False).click()
    expect(network_panel.locator("[data-network-item-title]")).to_contain_text("PseudoTV Fixture A")
    expect(network_panel.get_by_role("button", name="Save correction")).to_be_visible()
    network_panel.screenshot(path=screenshots / "dashboard-network-classification.png")
    network_panel.locator("summary").first.click()
    print("PASS Jellyfin Web network settings, preview and item classification.", flush=True)
    dashboard.get_by_role("button", name="Preview Autotune", exact=True).click()
    expect(dashboard.locator("[data-autotune-summary]")).to_contain_text("preserved")
    dashboard.get_by_role("button", name="Create channel", exact=True).click()
    editor = dashboard.locator("[data-channel-form]")
    editor.get_by_label("Name", exact=True).fill("Browser fixture channel")
    editor.get_by_label("Number", exact=True).fill("877")
    expect(editor.get_by_label("Live subtitle mode", exact=True)).to_have_value("")
    editor.get_by_label("Live subtitle mode", exact=True).select_option("Preferred")
    editor.get_by_label("Subtitle language", exact=True).fill("en")
    editor.get_by_label("Prefer hearing-impaired captions").check()
    editor.locator('select[name="Sources"]').select_option(label="PseudoTV Synthetic Smoke (Library)")
    expect(editor.get_by_label("Show channel number on video")).not_to_be_checked()
    editor.get_by_label("Show channel number on video").check()
    editor.get_by_label("Watermark position").select_option("BottomLeft")
    editor.get_by_label("Watermark opacity (%)").fill("85")
    editor.get_by_label("Watermark size (% of frame height)").fill("14")
    editor.get_by_text("Graphic watermark", exact=True).click()
    editor.get_by_label("Overlay a station graphic").check()
    editor.locator('[data-graphic-file]').set_input_files({
        "name": "station-fixture.png", "mimeType": "image/png", "buffer": png(32, 24, (255, 255, 255, 255)),
    })
    editor.get_by_role("button", name="Upload graphic", exact=True).click()
    expect(dashboard.locator("[data-status]")).to_contain_text("Graphic uploaded")
    graphic_id = editor.locator('[name="GraphicChoice"]').input_value()
    assert len(graphic_id) in (32, 36)
    editor.locator('[name="GraphicPosition"]').select_option("Center")
    editor.get_by_role("button", name="Preview graphic placement", exact=True).click()
    canvas = editor.locator("[data-graphic-preview]")
    expect(canvas).to_be_visible()
    color = canvas.evaluate("(canvas) => Array.from(canvas.getContext('2d').getImageData(canvas.width / 2, canvas.height / 2, 1, 1).data)")
    assert min(color[:3]) > 180 and color[3] == 255
    canvas.screenshot(path=screenshots / "graphic-watermark-preview.png")
    editor.get_by_text("Playlist and XMLTV exports", exact=True).click()
    editor.get_by_label("Export channel name", exact=True).fill("Browser export name")
    editor.locator('textarea[name="HiddenExportGroups"]').fill("Fixture group A\nFixture group B")
    editor.get_by_label("Playlist starting number", exact=True).fill("800")
    row = dashboard.locator(".listItem").filter(has_text="877 · Browser fixture channel")
    editor.get_by_role("button", name="Preview unsaved schedule", exact=True).click()
    expect(dashboard.locator("[data-programmes] li").first).to_contain_text("Fixture", timeout=15_000)
    expect(row).to_have_count(0)
    editor.get_by_role("button", name="Save channel", exact=True).click()
    expect(row).to_be_visible(timeout=15_000)
    row.get_by_role("button", name="Edit", exact=True).click()
    expect(editor.get_by_label("Show channel number on video")).to_be_checked()
    expect(editor.get_by_label("Watermark position")).to_have_value("BottomLeft")
    expect(editor.get_by_label("Watermark opacity (%)")).to_have_value("85")
    expect(editor.get_by_label("Watermark size (% of frame height)")).to_have_value("14")
    expect(editor.locator('[name="GraphicEnabled"]')).to_be_checked()
    expect(editor.locator('[name="GraphicChoice"]')).to_have_value(graphic_id)
    expect(editor.locator('[name="GraphicPosition"]')).to_have_value("Center")
    page.once("dialog", lambda dialog: dialog.accept())
    editor.get_by_role("button", name="Delete selected upload", exact=True).click()
    expect(editor.locator('[name="GraphicChoice"]')).to_have_value("")
    expect(editor.locator('input[name="ExportLabel"]')).to_have_value("Browser export name")
    expect(editor.locator('textarea[name="HiddenExportGroups"]')).to_have_value("Fixture group A\nFixture group B")
    expect(editor.locator('input[name="PlaylistStartNumber"]')).to_have_value("800")
    expect(editor.get_by_label("Live subtitle mode", exact=True)).to_have_value("Preferred")
    expect(editor.get_by_label("Subtitle language", exact=True)).to_have_value("en")
    expect(editor.get_by_label("Prefer hearing-impaired captions")).to_be_checked()
    editor.get_by_role("button", name="Cancel", exact=True).click()
    row.get_by_role("button", name="Preview", exact=True).click()
    expect(dashboard.locator("[data-programmes] li").first).to_be_visible(timeout=15_000)
    dashboard.locator("[data-workspace] > section").first.screenshot(path=screenshots / "dashboard.png")
    expect(dashboard).not_to_have_attribute("aria-busy", "true", timeout=15_000)
    page.once("dialog", lambda dialog: dialog.accept())
    row.get_by_role("button", name="Delete", exact=True).click()
    expect(row).to_have_count(0, timeout=15_000)
    print("PASS Jellyfin Web dashboard, Autotune and unsaved previews, graphic preview, watermark, subtitle and export settings round-trip, "
          "guide preview and deletion.", flush=True)

    dashboard.get_by_text("Import and export", exact=True).click()
    document = {"channels": [{"id": "browser-migration", "name": "Browser Kodi fixture",
                             "number": 878, "path": r"D:\Movies"}]}
    dashboard.locator("[data-kodi-channels]").set_input_files({"name": "channels.json", "mimeType": "application/json",
                                                           "buffer": json.dumps(document).encode()})
    dashboard.get_by_label("Kodi path mappings").fill(r"D:\Movies" + " => " + str(root / "media"))
    dashboard.get_by_role("button", name="Preview Kodi migration", exact=True).click()
    expect(dashboard.locator("[data-kodi-decisions] li")).to_contain_text("Add · Browser Kodi fixture · 878", timeout=15_000)
    apply_migration = dashboard.get_by_role("button", name="Apply reviewed migration", exact=True)
    expect(apply_migration).to_be_enabled()
    page.once("dialog", lambda dialog: dialog.accept())
    apply_migration.click()
    imported = dashboard.get_by_text("878 · Browser Kodi fixture", exact=True)
    expect(imported).to_be_visible(timeout=15_000)
    page.once("dialog", lambda dialog: dialog.accept())
    dashboard.get_by_role("button", name="Roll back last Kodi migration", exact=True).click()
    expect(imported).to_have_count(0, timeout=15_000)
    print("PASS Jellyfin Web Kodi mapping, dry run, confirmation, and rollback.", flush=True)

    page.goto(site + f"#/details?id={channel}")
    expect(page.get_by_text(re.compile(r"^(Scheduled programming|PseudoTV Fixture [ABC])$")).first).to_be_visible(timeout=15_000)
    started = time.monotonic()
    page.locator('button[title="Play"]:visible').first.click(timeout=15_000)
    page.wait_for_function(
        'Array.from(document.querySelectorAll("video")).some(v => v.currentTime > 2 && !v.paused && v.videoWidth > 0)',
        timeout=35_000,
    )
    tune = time.monotonic() - started
    page.wait_for_function(
        'Array.from(document.querySelectorAll("video")).some(v => v.currentTime > 25 && !v.paused && v.videoWidth > 0)',
        timeout=35_000,
    )
    page.screenshot(path=screenshots / "web-playback.png")
    print(f"PASS Stock Jellyfin Web guide and HLS playback. Started and reached 2 s in {tune:.2f} s, "
          "then played past 25 s across at least one scheduled boundary.", flush=True)
    browser.close()

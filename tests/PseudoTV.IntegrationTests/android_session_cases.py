"""Exercise stock Android session continuity on the isolated USB fixture."""

import argparse
import json
import re
import time
from pathlib import Path

from accuracy_markers import HEIGHT, WIDTH, decode
from android_accuracy import adb, identify, take_screen, verify_device_fixture


def current():
    screen, at, _ = take_screen()
    if screen.width > screen.height:
        # Android can retain landscape playback after restoring auto-rotation.
        # The marked fixture fits a centered 16:9 viewport in either orientation.
        width = min(screen.width, round(screen.height * 16 / 9))
        height = min(screen.height, round(screen.width * 9 / 16))
        left, top = (screen.width - width) // 2, (screen.height - height) // 2
        video = screen.crop((left, top, left + width, top + height))
        marker = decode(video.convert("L").resize((WIDTH, HEIGHT)).tobytes())
    else:
        match = identify(screen)
        marker = match[0] if match else None
    return (marker, at, screen) if marker is not None else None


def await_playback(seconds=20, changed=None):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        observed = current()
        if observed and observed[0] != changed:
            return observed
        time.sleep(.2)
    return None


def run(options):
    version, plugin = verify_device_fixture(options.package)
    output = options.output
    output.mkdir(parents=True)
    report = {"android_app": version, "plugin": plugin}
    play = options.play.split(",")
    port = f"tcp:{options.port}"
    try:
        adb("shell", "input", "tap", *play)
        shown = await_playback()
        assert shown, "The marked programme never started"
        report["initial_playback"] = "PASS"

        # Use the app as a passive viewer and measure multiple source clocks
        # without creating additional playback sessions or running a long soak.
        samples = []
        began = time.monotonic()
        last = shown[0]
        while time.monotonic() - began < options.continuous_seconds:
            shown = await_playback(12, changed=last)
            assert shown, "No new playhead marker appeared within 12 seconds"
            samples.append({"elapsed_seconds": round(time.monotonic() - began, 2),
                            "clip": shown[0][0], "position_seconds": shown[0][1]})
            last = shown[0]
            time.sleep(4)
        report["continuous"] = {"seconds": round(time.monotonic() - began, 2),
                                "samples": len(samples), "clip_ids": sorted({row["clip"] for row in samples})}
        (output / "playhead.json").write_text(json.dumps(samples, indent=2) + "\n")

        original = adb("shell", "cmd", "window", "user-rotation").decode().strip()
        restore_lock = re.fullmatch(r"lock(?:ed)?\s+(\d)", original)
        if original == "free" or restore_lock:
            try:
                adb("shell", "cmd", "window", "user-rotation", "lock", "1")
                time.sleep(3)
                screen, _, _ = take_screen()
                report["landscape"] = "PASS" if screen.width > screen.height else "FAIL"
                if report["landscape"] == "PASS":
                    screen.save(output / "landscape.png")
            finally:
                if original == "free":
                    adb("shell", "cmd", "window", "user-rotation", "free")
                else:
                    adb("shell", "cmd", "window", "user-rotation", "lock", restore_lock[1])
        else:
            report["landscape"] = "NOT TESTED"
        time.sleep(3)

        before_background = (await_playback(10) or (None,))[0]
        adb("shell", "input", "keyevent", "3")
        time.sleep(3)
        start = time.monotonic()
        adb("shell", "am", "start", "-n", "org.jellyfin.mobile/.MainActivity")
        resumed = await_playback(12, changed=before_background)
        report["background_resume"] = {"status": "PASS" if resumed else "FAIL",
                                       "recovery_seconds": round(time.monotonic() - start, 2)}

        if resumed is None:
            adb("shell", "input", "keyevent", "4")
            time.sleep(2)
            adb("shell", "input", "tap", *play)
            resumed = await_playback()
        if resumed:
            before_loss = resumed[0]
            try:
                adb("reverse", "--remove", port)
                time.sleep(18)
                during_loss = current()
                report["network_loss"] = {"transport_disconnected": True,
                                          "marker_without_bridge": list(during_loss[0]) if during_loss else None}
            finally:
                adb("reverse", port, port)
            recovered_at = time.monotonic()
            observed = await_playback(20, changed=before_loss)
            if observed is not None:
                time.sleep(5)
                observed = await_playback(8, changed=observed[0])
            automatic = observed is not None
            if observed is None:
                adb("shell", "input", "keyevent", "4")
                time.sleep(2)
                adb("shell", "input", "tap", *play)
                observed = await_playback(20)
            report["network_reconnection"] = {"status": "PASS" if observed else "FAIL",
                                               "automatic": automatic,
                                               "recovery_seconds": round(time.monotonic() - recovered_at, 2)}
    except (AssertionError, OSError, ValueError) as error:
        report["error"] = str(error)
        raise
    finally:
        (output / "results.json").write_text(json.dumps(report, indent=2) + "\n")
        adb("shell", "input", "keyevent", "4")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root")
    parser.add_argument("port")
    parser.add_argument("output", type=Path)
    parser.add_argument("play", help="Android test channel's Play button center as x,y")
    parser.add_argument("--continuous-seconds", type=int, default=120, choices=range(45, 601))
    parser.add_argument("--package", type=Path, required=True)
    run(parser.parse_args())

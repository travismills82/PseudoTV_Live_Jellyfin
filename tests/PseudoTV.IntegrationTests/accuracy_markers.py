"""Generate and read visible source clocks with synchronized audio markers."""

import argparse
import subprocess
from pathlib import Path


WIDTH, HEIGHT, CLOCK_HZ = 320, 180, 30
FRAME_SIZE = WIDTH * HEIGHT
PREFIX, SUFFIX = (1, 0, 1, 1), (0, 1)
TICK_BITS, ID_BITS = 12, 2
CELLS = len(PREFIX) + TICK_BITS + ID_BITS + len(SUFFIX)
# Every generated fixture has the same full-screen aspect ratio.
START_X, CELL_WIDTH, CENTER_Y = 0.10, 0.04, 0.46
CLIPS = {
    1: ("movies/Accuracy A Movie (2026).mkv", "Accuracy A Movie", "352x198", 25, "libx264", "aac", 22),
    2: ("television/Accuracy Series/Season 01/Accuracy Series - S01E01.mkv", "Accuracy Episode",
        "640x360", 30, "libx265", "ac3", 22),
    3: ("fillers/Accuracy Bumper (2026).mkv", "Accuracy Bumper", "480x270", 24, "libx264", "libmp3lame", 8),
}


def filters(clip_id, title):
    # Bit cells are uniform luminance. A fixed prefix and suffix reject slates,
    # overlays and screenshots with the wrong crop.
    marker = ["drawbox=x=iw*0.09:y=ih*0.395:w=iw*0.82:h=ih*0.13:color=black:t=fill"]
    cells = [
        *PREFIX,
        *(f"gte(mod(floor(t*{CLOCK_HZ}+0.01),{2 << bit}),{1 << bit})" for bit in range(TICK_BITS)),
        *((clip_id >> bit) & 1 for bit in range(ID_BITS)),
        *SUFFIX,
    ]
    for index, bit in enumerate(cells):
        if bit == 0:
            continue
        condition = "" if bit == 1 else f":enable='{bit}'"
        x = START_X + CELL_WIDTH * index
        marker.append(
            f"drawbox=x=iw*{x:.4f}:y=ih*0.40:w=iw*{CELL_WIDTH}:h=ih*0.12:color=white:t=fill{condition}"
        )
    marker.extend([
        "drawbox=x=iw*0.47:y=ih*0.56:w=iw*0.06:h=ih*0.10:color=black:t=fill",
        "drawbox=x=iw*0.47:y=ih*0.56:w=iw*0.06:h=ih*0.10:color=white:t=fill:enable='lt(mod(t+0.0001,1),0.1)'",
        f"drawtext=text='{title} %{{pts\\:hms}}':fontcolor=white:fontsize=h*0.07:"
        "box=1:boxcolor=black:x=(w-tw)/2:y=h*0.73",
    ])
    return ",".join(marker)


def generate(directory, ffmpeg, clips=CLIPS):
    directory = directory.absolute()
    if directory.resolve() != directory:
        raise ValueError("Refusing a redirected fixture directory")
    for clip_id, (relative, title, size, fps, encoder, audio_encoder, duration) in clips.items():
        output = directory / relative
        pending = output.with_suffix(".pending")
        if output.resolve() != output or pending.resolve() != pending:
            raise ValueError("Refusing redirected fixture media")
        output.parent.mkdir(parents=True, exist_ok=True)
        if output.is_file():
            continue
        # 100 ms per source second. Successive seconds cycle 800–1400 Hz.
        audio = r"aevalsrc=if(lt(mod(n\,48000)\,4800)\,0.75*sin(2*PI*(800+200*mod(floor(n/48000)\,4))*t)\,0):s=48000"
        codec = ["-preset", "ultrafast", "-threads", "2", "-g", str(fps)]
        if encoder == "libx265":
            codec.extend(["-x265-params", "pools=2:frame-threads=2:log-level=error"])
        args = [
            ffmpeg, "-nostdin", "-hide_banner", "-v", "error", "-y",
            "-f", "lavfi", "-i", f"testsrc2=size={size}:rate={fps}",
            "-f", "lavfi", "-i", audio, "-vf", filters(clip_id, title), "-t", str(duration),
            "-c:v", encoder, *codec, "-pix_fmt", "yuv420p",
            "-c:a", audio_encoder, "-ar", "48000", "-ac", "2", "-f", "matroska", str(pending),
        ]
        try:
            subprocess.run(args, check=True, timeout=90)
            pending.replace(output)
        finally:
            pending.unlink(missing_ok=True)


def decode(frame):
    """Return (clip ID, source position seconds), or None when the marker is missing."""
    if len(frame) != FRAME_SIZE:
        return None
    bits = []
    for index in range(CELLS):
        x = round(WIDTH * (START_X + CELL_WIDTH * (index + 0.5)))
        y = round(HEIGHT * CENTER_Y)
        mean = sum(frame[WIDTH * (y + dy) + x + dx] for dy in range(-2, 3) for dx in range(-2, 3)) / 25
        if 70 < mean < 185:
            return None
        bits.append(int(mean >= 185))
    if tuple(bits[:len(PREFIX)]) != PREFIX or tuple(bits[-len(SUFFIX):]) != SUFFIX:
        return None

    def value(first, length):
        return sum(bit << index for index, bit in enumerate(bits[first:first + length]))

    clip_id = value(len(PREFIX) + TICK_BITS, ID_BITS)
    position = value(len(PREFIX), TICK_BITS) / CLOCK_HZ
    return (clip_id, position) if clip_id in CLIPS and position < CLIPS[clip_id][-1] else None


def read_image(path, ffmpeg, crop=None):
    video_filter = f"scale={WIDTH}:{HEIGHT}"
    if crop:
        video_filter = f"crop={crop[0]}:{crop[1]}:{crop[2]}:{crop[3]},{video_filter}"
    data = subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-i", str(path), "-vf", video_filter,
                           "-frames:v", "1", "-pix_fmt", "gray", "-threads:v", "1", "-f", "rawvideo", "pipe:1"],
                          capture_output=True, timeout=20, check=True).stdout
    return decode(data)


if __name__ == "__main__":
    import json
    import re

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["generate", "screenshot"])
    parser.add_argument("path", type=Path)
    parser.add_argument("ffmpeg")
    parser.add_argument("--crop", help="Video content bounds WIDTHxHEIGHT+X+Y, excluding letterbox bars")
    args = parser.parse_args()
    if args.mode == "generate":
        generate(args.path, args.ffmpeg)
    else:
        crop = None
        if args.crop:
            match = re.fullmatch(r"([1-9]\d*)x([1-9]\d*)\+(\d+)\+(\d+)", args.crop)
            if match is None:
                parser.error("Crop must use WIDTHxHEIGHT+X+Y")
            crop = tuple(map(int, match.groups()))
        marker = read_image(args.path, args.ffmpeg, crop)
        if marker is None:
            raise SystemExit("No valid playback marker found")
        print(json.dumps({"clip": marker[0], "position_seconds": marker[1]}))

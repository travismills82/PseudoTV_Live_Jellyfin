#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
[[ -x "$ffmpeg_bin" ]] || fail 'Jellyfin FFmpeg is required.'
ffprobe_bin="${PSEUDOTV_FFPROBE:-${ffmpeg_bin%/*}/ffprobe}"
[[ -x "$ffprobe_bin" ]] || fail 'Jellyfin FFprobe is required.'
umask 077
mkdir -p "$test_root/media"
make_clip() {
    local name="$1" duration="$2" video="$3" audio="$4" layout="$5" size="$6" fps="$7" frequency="$8"
    shift 8
    local file="$test_root/media/$name.mkv"
    if [[ -f "$file" ]]; then
        "$ffprobe_bin" -v error -show_entries stream=codec_name -of csv=p=0 "$file"
        return
    fi
    "$ffmpeg_bin" -nostdin -hide_banner -loglevel error -y \
        -f lavfi -i "testsrc2=size=$size:rate=$fps" \
        -f lavfi -i "sine=frequency=$frequency:sample_rate=48000" \
        -vf "drawtext=text='%{pts\\:hms}':fontcolor=white:fontsize=24:box=1:boxcolor=black:x=12:y=12" \
        -map 0:v:0 -map 1:a:0 -t "$duration" -threads 2 -c:v "$video" -pix_fmt yuv420p \
        -c:a "$audio" -ac "$layout" "$@" "$file.pending.mkv"
    mv -- "$file.pending.mkv" "$file"
    "$ffprobe_bin" -v error -show_entries stream=codec_name -of csv=p=0 "$file"
}
make_clip 'PseudoTV Fixture A (2026)' 20 libx264 aac 2 352x198 25 440 -preset ultrafast
make_clip 'PseudoTV Fixture B (2026)' 20 libx265 ac3 6 640x360 30 660 -preset ultrafast -x265-params pools=2:frame-threads=2:log-level=error
make_clip 'PseudoTV Fixture C (2026)' 20 libx264 mp3 2 480x270 24 880 -preset ultrafast

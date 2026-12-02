#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
need_sdk
cd "$project_root"
ffprobe_bin="${PSEUDOTV_FFPROBE:-${ffmpeg_bin%/*}/ffprobe}"
[[ -x "$ffmpeg_bin" && -x "$ffprobe_bin" ]] || fail 'Jellyfin FFmpeg and FFprobe are required.'
if [[ ${1:-} == --native ]]; then
    validate_test_root
    require python3
    test_pid >/dev/null || fail 'Start the isolated Jellyfin instance and run the integration smoke test first.'
    python3 "$project_root/tests/PseudoTV.IntegrationTests/playback.py" "$test_root" "$test_port" "$ffprobe_bin"
else
    PSEUDOTV_FFMPEG="$ffmpeg_bin" PSEUDOTV_FFPROBE="$ffprobe_bin" \
        "$dotnet_bin" run --project tests/PseudoTV.StreamingTests -c Release --no-build
fi

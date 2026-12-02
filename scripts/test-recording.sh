#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated server and configure a fixture station first.'
require python3
ffprobe_bin="${PSEUDOTV_FFPROBE:-${ffmpeg_bin%/*}/ffprobe}"
[[ -x "$ffprobe_bin" ]] || fail 'Jellyfin FFprobe is required.'
python3 "$project_root/tests/PseudoTV.IntegrationTests/recording.py" "$test_root" "$test_port" "$ffprobe_bin"

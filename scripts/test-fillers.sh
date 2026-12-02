#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated server and run the integration smoke test first.'
require python3
[[ -x "$ffmpeg_bin" ]] || fail 'Jellyfin FFmpeg is required.'
python3 "$project_root/tests/PseudoTV.IntegrationTests/fillers.py" "$test_root" "$test_port" "$ffmpeg_bin"

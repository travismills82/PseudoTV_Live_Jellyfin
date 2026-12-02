#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
pid="$(test_pid)" || fail 'Start the isolated server and run the integration smoke test.'
[[ -x "$ffmpeg_bin" ]] || fail 'Jellyfin FFmpeg is required.'
python3 "$project_root/tests/PseudoTV.IntegrationTests/recovery.py" "$test_root" "$test_port" "$ffmpeg_bin" "$pid"

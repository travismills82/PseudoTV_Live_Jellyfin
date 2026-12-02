#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated Jellyfin instance and install the plugin first.'
require python3
"$project_root/scripts/bootstrap-test-server.sh"
python3 "$project_root/tests/PseudoTV.IntegrationTests/live_subtitles.py" "$test_root" "$test_port" "$ffmpeg_bin"

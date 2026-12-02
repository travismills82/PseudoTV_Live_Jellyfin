#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start and seed an independent isolated Jellyfin fixture.'
require python3
python3 "$project_root/tests/PseudoTV.IntegrationTests/graphics.py" "$test_root" "$test_port" "$ffmpeg_bin"

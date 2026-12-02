#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
[[ -n ${PSEUDOTV_TEST_PORT:-} ]] || fail 'Set PSEUDOTV_TEST_PORT to the isolated fixture port.'
validate_test_root
require python3
test_pid >/dev/null || fail 'Start the isolated Jellyfin instance first.'
[[ -x "$ffmpeg_bin" ]] || fail 'Jellyfin FFmpeg is required.'
if [[ ${1:-} == --setup ]]; then
    "$project_root/scripts/bootstrap-test-server.sh"
    python3 "$project_root/tests/PseudoTV.IntegrationTests/accuracy_setup.py" "$test_root" "$test_port" "$ffmpeg_bin"
else
    python3 "$project_root/tests/PseudoTV.IntegrationTests/accuracy_probe.py" "$test_root" "$test_port" "$ffmpeg_bin" "${1:-30}" "${2:-}"
fi

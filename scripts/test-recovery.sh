#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
pid="$(test_pid)" || fail 'Start the isolated server and run the integration smoke test.'
[[ -x "$ffmpeg_bin" ]] || fail 'Jellyfin FFmpeg is required.'
case "${1:-}" in
    '') fixture='recovery.py' ;;
    --hls) fixture='hls_stall.py' ;;
    *) fail 'Use --hls to check HLS encoder stalls, or run with no arguments for MPEG-TS.' ;;
esac
python3 "$project_root/tests/PseudoTV.IntegrationTests/$fixture" "$test_root" "$test_port" "$ffmpeg_bin" "$pid"

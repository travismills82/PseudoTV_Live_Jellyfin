#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
require flock
test_pid >/dev/null || fail 'Start the isolated server with one configured fixture station.'
duration="${1:-86400}"
[[ "$duration" =~ ^[1-9][0-9]{0,4}$ && "$duration" -le 86400 ]] || fail 'Duration must be from 1 to 86400 seconds.'
output="${PSEUDOTV_ENDURANCE_OUTPUT:-$artifacts_dir/endurance-$(date -u +%Y%m%dT%H%M%SZ)}"
umask 077
exec 9>"$test_root/endurance.lock"
flock -n 9 || fail 'An isolated endurance test is already running.'
exec python3 "$project_root/tests/PseudoTV.IntegrationTests/endurance.py" "$test_root" "$test_port" "$duration" "$output"

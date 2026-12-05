#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
test_pid >/dev/null || fail 'Start the isolated Jellyfin instance first.'
"$project_root/scripts/generate-test-media.sh"
"$project_root/scripts/bootstrap-test-server.sh"
python3 "$project_root/tests/PseudoTV.IntegrationTests/smoke.py" "$test_root" "$test_port"
python3 "$project_root/tests/PseudoTV.IntegrationTests/migration.py" "$test_root" "$test_port"
python3 "$project_root/tests/PseudoTV.IntegrationTests/metadata.py" "$test_root" "$test_port"
python3 "$project_root/tests/PseudoTV.IntegrationTests/networks.py" "$test_root" "$test_port"
python3 "$project_root/tests/PseudoTV.IntegrationTests/licensed_metadata.py" "$test_root" "$test_port"
if [[ "${PSEUDOTV_TEST_AUTOTUNE_LIFECYCLE:-0}" == 1 ]]; then
    python3 "$project_root/tests/PseudoTV.IntegrationTests/autotune_lifecycle.py" "$test_root" "$test_port"
    python3 "$project_root/tests/PseudoTV.IntegrationTests/lineup_limit.py" "$test_root" "$test_port"
fi

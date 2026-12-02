#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
test_pid >/dev/null || fail 'Start the isolated Jellyfin instance and configure its synthetic lineup.'
python="${PSEUDOTV_BROWSER_PYTHON:-python3}"
require "$python"
if [[ "${PSEUDOTV_TEST_ARTWORK_SOURCES:-0}" == 1 ]]; then
    "$python" "$project_root/tests/PseudoTV.IntegrationTests/artwork_sources.py" "$test_root" "$test_port"
    exit
fi
"$python" "$project_root/tests/PseudoTV.IntegrationTests/artwork.py" "$test_root" "$test_port"

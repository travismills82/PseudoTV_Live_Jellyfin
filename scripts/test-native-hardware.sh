#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated server and configure a fixture station first.'
require python3
python3 "$project_root/tests/PseudoTV.IntegrationTests/hardware.py" "$test_root" "$test_port"

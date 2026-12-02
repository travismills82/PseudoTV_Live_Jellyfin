#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated server and configure the synthetic station.'
require python3
python3 "$project_root/tests/PseudoTV.IntegrationTests/authorization.py" "$test_root" "$test_port"

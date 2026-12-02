#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
test_pid >/dev/null || fail 'Start the isolated server with a saved fixture lineup.'
[[ $# == 2 ]] || fail 'Provide the directories with two verified ZIPs and local candidate manifests.'
package_port="${PSEUDOTV_TEST_CATALOGUE_PORT:-18097}"
[[ "$package_port" =~ ^[1-9][0-9]{4}$ && "$package_port" -ge 10240 && "$package_port" -le 65535 && "$package_port" != "$test_port" ]] || fail 'Invalid catalogue port.'
python3 "$project_root/tests/PseudoTV.IntegrationTests/catalogue.py" "$test_root" "$test_port" "$project_root" "$1" "$2" "$package_port"

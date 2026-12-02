#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated Jellyfin instance and run the integration smoke test first.'
browser_python="${PSEUDOTV_BROWSER_PYTHON:-python3}"
require "$browser_python"
"$browser_python" -c 'import playwright' || fail 'Install Playwright in a development virtual environment and select its Python with PSEUDOTV_BROWSER_PYTHON.'
"$browser_python" "$project_root/tests/PseudoTV.IntegrationTests/browser.py" "$test_root" "$test_port" "$artifacts_dir/screenshots"

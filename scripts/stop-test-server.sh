#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
[[ -d "$test_root" ]] || exit 0
require flock
exec 9>"$test_root/server.lock"
flock -n 9 || fail 'Another instance operation is running.'
if pid="$(test_pid)"; then
    kill "$pid"
    # Jellyfin may finish database and library tasks before shutting down.
    for ((i=0;i<240;i++)); do
        if ! test_pid >/dev/null; then break; fi
        sleep 0.25
    done
    if test_pid >/dev/null; then fail 'Isolated server has not stopped.'; fi
fi
rm -f -- "$test_root/server.pid"

#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require python3
require jq
test_pid >/dev/null || fail 'Start the isolated instance with a saved fixture lineup.'
root="$test_root/data/data/pseudotv"
[[ "$(realpath -m -- "$root")" == "$root" ]] || fail 'Refusing redirected plugin state.'
primary="$root/lineup.json"
backup="$root/lineup.backup.json"
for file in "$primary" "$backup"; do
    [[ ! -L "$file" && -f "$file" ]] || fail 'Expected regular plugin-owned state files.'
done
fixture="$project_root/tests/PseudoTV.IntegrationTests/configuration.py"
python3 "$fixture" "$test_root" "$test_port"

umask 077
mkdir -p -- "$artifacts_dir"
evidence="$(mktemp -d -- "$artifacts_dir/storage.XXXXXX")"
scripts="$project_root/scripts"
"$scripts/stop-test-server.sh"
cp -- "$primary" "$evidence/primary.json"
cp -- "$backup" "$evidence/backup.json"

restore() {
    if test_pid >/dev/null; then "$scripts/stop-test-server.sh"; fi
    install -m 0600 -- "$evidence/primary.json" "$primary"
    install -m 0600 -- "$evidence/backup.json" "$backup"
    "$scripts/start-test-server.sh"
}
trap restore EXIT
expected="$(jq -er '.Configuration.Revision' "$evidence/backup.json")"
printf '%s\n' '{"SchemaVersion":1,"Configuration":' > "$primary"
"$scripts/start-test-server.sh"
python3 "$fixture" "$test_root" "$test_port" "$expected"

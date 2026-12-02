#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
test_pid >/dev/null || fail 'Start the isolated server first.'
require curl
require jq
require openssl
umask 077
api() { curl --noproxy '*' -fsS --max-time 30 -H 'Content-Type: application/json' "$@"; }
client='MediaBrowser Client="PseudoTV integration", Device="Local integration", DeviceId="pseudotv-test", Version="1.0.0"'
if [[ "$(api "$test_url/System/Info/Public" | jq -er .StartupWizardCompleted)" != true ]]; then
    [[ -f "$test_root/admin.password" ]] || openssl rand -hex 24 > "$test_root/admin.password"
    password="$(cat "$test_root/admin.password")"
    api "$test_url/Startup/FirstUser" >/dev/null
    jq -nc --arg p "$password" '{Name:"PseudoTV Test Admin",Password:$p}' |
        api -X POST --data-binary @- "$test_url/Startup/User"
    api -X POST "$test_url/Startup/Complete"
fi
[[ -f "$test_root/admin.password" ]] || fail 'No temporary administrator password for this instance.'
password="$(cat "$test_root/admin.password")"
jq -nc --arg p "$password" '{Username:"PseudoTV Test Admin",Pw:$p}' |
    api -H "Authorization: $client" -X POST --data-binary @- "$test_url/Users/AuthenticateByName" |
    jq -er .AccessToken > "$test_root/admin.token"
printf 'Temporary administrator is authenticated.\n'

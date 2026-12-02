#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
require curl
require ss
require jq
require flock
require setsid
[[ -x "$jellyfin_bin" && -d "$jellyfin_web" && -x "$ffmpeg_bin" ]] || fail 'Jellyfin executable, web directory and FFmpeg are required.'
umask 077
mkdir -p "$test_root"/{data,config,cache,log,home,media}
exec 9>"$test_root/server.lock"
flock -n 9 || fail 'Another instance operation is running.'
if test_pid >/dev/null; then fail 'The isolated Jellyfin server is already running.'; fi
[[ -z "$(ss -H -ltn "sport = :$test_port")" ]] || fail "Test port $test_port is in use."
cat > "$test_root/config/network.xml" <<XML
<?xml version="1.0" encoding="utf-8"?>
<NetworkConfiguration>
  <InternalHttpPort>$test_port</InternalHttpPort>
  <PublicHttpPort>$test_port</PublicHttpPort>
  <LocalNetworkAddresses><string>127.0.0.1</string></LocalNetworkAddresses>
  <AutoDiscovery>false</AutoDiscovery>
  <EnableIPv4>true</EnableIPv4>
  <EnableIPv6>false</EnableIPv6>
  <EnableRemoteAccess>false</EnableRemoteAccess>
</NetworkConfiguration>
XML
setsid env -i HOME="$test_root/home" PATH="$PATH" LANG=C.UTF-8 \
    "$jellyfin_bin" --datadir="$test_root/data" --configdir="$test_root/config" \
    --cachedir="$test_root/cache" --logdir="$test_root/log" --webdir="$jellyfin_web" \
    --ffmpeg="$ffmpeg_bin" --nonetchange </dev/null 9>&- >"$test_root/log/console.log" 2>&1 &
pid=$!
echo "$pid" > "$test_root/server.pid"
ready=false
for ((i=0;i<160;i++)); do
    kill -0 "$pid" 2>/dev/null || break
    if curl --noproxy '*' -fsS --max-time 1 "$test_url/System/Info/Public" 2>/dev/null | jq -e '.Version and has("StartupWizardCompleted")' >/dev/null; then
        ready=true
        break
    fi
    sleep 0.25
done
if [[ "$ready" != true ]] || [[ "$(ss -H -ltn "sport = :$test_port" | awk '{print $4}')" != "127.0.0.1:$test_port" ]]; then
    if test_pid >/dev/null; then kill "$pid"; fi
    tail -n 35 "$test_root/log/console.log" >&2
    fail 'The isolated server did not start with the required localhost binding.'
fi
printf 'Isolated Jellyfin ready at %s\n' "$test_url"

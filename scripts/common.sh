#!/usr/bin/env bash
set -Eeuo pipefail
project_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
artifacts_dir="${PSEUDOTV_ARTIFACTS_DIR:-$project_root/.artifacts}"
pseudotv_sdk="$project_root/../.pseudotv-tools/dotnet/dotnet"
dotnet_bin="${PSEUDOTV_DOTNET:-$(command -v dotnet || true)}"
if [[ -z "$dotnet_bin" && -x "$pseudotv_sdk" ]]; then dotnet_bin="$pseudotv_sdk"; fi
if [[ -z "$dotnet_bin" && -x "$project_root/.sdk/dotnet" ]]; then dotnet_bin="$project_root/.sdk/dotnet"; fi
ffmpeg_bin="${PSEUDOTV_FFMPEG:-/usr/lib/jellyfin-ffmpeg/ffmpeg}"
jellyfin_bin="${PSEUDOTV_JELLYFIN:-/usr/bin/jellyfin}"
jellyfin_web="${PSEUDOTV_JELLYFIN_WEB:-/usr/share/jellyfin/web}"
test_root="$project_root/.test-server"
test_port="${PSEUDOTV_TEST_PORT:-18096}"
test_url="http://127.0.0.1:$test_port"
default_plugin_version="$(sed -n 's/^[[:space:]]*<Version>\([0-9.]*\)<\/Version>[[:space:]]*$/\1/p' \
    "$project_root/src/Jellyfin.Plugin.PseudoTV/Jellyfin.Plugin.PseudoTV.csproj")"
plugin_version="${PSEUDOTV_PACKAGE_VERSION:-$default_plugin_version}"
plugin_dir="$test_root/data/plugins/PseudoTV Live for Jellyfin_$plugin_version"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
fail() { printf '%s\n' "$*" >&2; exit 1; }
require() { command -v "$1" >/dev/null || fail "Required executable: $1"; }
need_sdk() { [[ -n "$dotnet_bin" && -x "$dotnet_bin" ]] || fail 'Run scripts/setup-dev.sh or set PSEUDOTV_DOTNET.'; }
validate_test_root() {
    [[ "$plugin_version" =~ ^[0-9]+(\.[0-9]+){3}$ ]] || fail 'Test plugin version must have four numeric components.'
    [[ "$test_port" =~ ^[1-9][0-9]{4}$ && "$test_port" -ge 10240 && "$test_port" -le 65535 ]] || fail 'Test port must be between 10240 and 65535.'
    [[ "$(realpath -m -- "$test_root")" == "$test_root" ]] || fail 'Refusing redirected test root.'
    local child
    for child in data config cache log home media data/plugins "$plugin_dir"; do
        local path="$test_root/$child"
        if [[ "$child" = "$plugin_dir" ]]; then path="$plugin_dir"; fi
        [[ "$(realpath -m -- "$path")" == "$path" ]] || fail 'Refusing redirected test directory.'
    done
}
test_pid() {
    [[ -f "$test_root/server.pid" ]] || return 1
    local pid
    read -r pid < "$test_root/server.pid"
    [[ "$pid" =~ ^[0-9]+$ && -r "/proc/$pid/cmdline" ]] || return 1
    tr '\0' '\n' 2>/dev/null < "/proc/$pid/cmdline" | grep -Fxq -- "--datadir=$test_root/data" || return 1
    printf '%s\n' "$pid"
}

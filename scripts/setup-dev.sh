#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
cd "$project_root"
require curl
require jq
sdk_version="$(jq -er .sdk.version global.json)"
if [[ -n "$dotnet_bin" ]] && [[ "$("$dotnet_bin" --version 2>/dev/null)" == "$sdk_version" ]]; then
    printf '.NET SDK %s is available.\n' "$sdk_version"
    exit 0
fi
install_dir="$project_root/.sdk"
[[ "$(realpath -m -- "$install_dir")" == "$install_dir" ]] || fail 'Refusing redirected SDK directory.'
[[ "$(df -Pk "$project_root" | awk 'NR == 2 {print $4}')" -gt 1048576 ]] || fail 'Install needs at least 1 GiB free.'
mkdir -p "$install_dir"
curl -fLsS https://dot.net/v1/dotnet-install.sh -o "$install_dir/dotnet-install.sh"
bash "$install_dir/dotnet-install.sh" --version "$sdk_version" --install-dir "$install_dir"
printf 'Set PSEUDOTV_DOTNET=%s/dotnet for other development commands.\n' "$install_dir"

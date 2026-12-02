#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
need_sdk
cd "$project_root"
"$dotnet_bin" restore --locked-mode
build_properties=()
if [[ -n "${PSEUDOTV_PACKAGE_VERSION:-}" ]]; then
    [[ "$PSEUDOTV_PACKAGE_VERSION" =~ ^(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){3}$ ]] || fail 'Use a four-part package version.'
    IFS=. read -r -a parts <<< "$PSEUDOTV_PACKAGE_VERSION"
    for part in "${parts[@]}"; do (( part <= 65534 )) || fail 'Invalid assembly version component.'; done
    build_properties+=("-p:Version=$PSEUDOTV_PACKAGE_VERSION")
fi
"$dotnet_bin" build -c Release --no-restore "${build_properties[@]}"

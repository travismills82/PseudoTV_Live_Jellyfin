#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
need_sdk
cd "$project_root"
"$dotnet_bin" test -c Release --no-build "$@"

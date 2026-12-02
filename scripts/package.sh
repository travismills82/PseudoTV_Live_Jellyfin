#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
require python3
need_sdk
python3 "$project_root/scripts/package.py" "$project_root" "$artifacts_dir" "$dotnet_bin" "$@"

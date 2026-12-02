#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
require python3
python3 "$project_root/scripts/package.py" "$project_root" "$artifacts_dir" "$@"

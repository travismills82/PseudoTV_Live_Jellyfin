#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
need_sdk
cd "$project_root"
nice -n 8 "$dotnet_bin" run --project tests/PseudoTV.PerformanceTests -c Release --no-build -- "$@"

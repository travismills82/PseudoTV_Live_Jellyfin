#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
"$project_root/scripts/build.sh"
"$project_root/scripts/test.sh"
"$project_root/scripts/package.sh" "$@"
"$project_root/scripts/package.sh" --verify "$@"
printf '%s\n' 'Build, unit tests, package contents and checksums passed. Runtime and release gates are tracked in docs/progress.md.'

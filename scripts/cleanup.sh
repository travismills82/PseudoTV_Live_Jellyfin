#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
[[ -d "$test_root" ]] || exit 0
if test_pid >/dev/null; then fail 'Stop the isolated Jellyfin server before cleaning temporary files.'; fi
for path in "$test_root/media" "$test_root/cache/pseudotv" "$test_root/data/data/pseudotv"; do
    if [[ -d "$path" && "$(realpath -e -- "$path")" == "$path" ]]; then
        find "$path" -maxdepth 1 -type f \( -name '*.pending' -o -name '*.pending.backup' -o -name '*.pending.mkv' \) -print -delete
    fi
done

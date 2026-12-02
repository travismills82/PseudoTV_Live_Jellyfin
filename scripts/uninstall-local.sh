#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
if test_pid >/dev/null; then fail 'Stop the isolated server before removing the plugin.'; fi
if [[ -d "$plugin_dir" ]]; then
    rm -f -- "$plugin_dir/Jellyfin.Plugin.PseudoTV.dll" "$plugin_dir/PseudoTV.Core.dll" "$plugin_dir/meta.json"
    rmdir -- "$plugin_dir"
fi

#!/usr/bin/env bash
source "$(dirname -- "$0")/common.sh"
validate_test_root
if test_pid >/dev/null; then fail 'Stop the isolated server before replacing its plugin.'; fi
output="$project_root/src/Jellyfin.Plugin.PseudoTV/bin/Release/net10.0"
[[ -f "$output/Jellyfin.Plugin.PseudoTV.dll" ]] || fail 'Build the plugin first.'
mkdir -p "$plugin_dir"
install -m 0644 -- "$output/Jellyfin.Plugin.PseudoTV.dll" "$plugin_dir/"
if [[ -f "$output/PseudoTV.Core.dll" ]]; then install -m 0644 -- "$output/PseudoTV.Core.dll" "$plugin_dir/"; fi
printf 'Installed build into %s\n' "$plugin_dir"

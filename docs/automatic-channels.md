# Automatic channels

Set minimum item count, minimum available minutes, maximum automatic channel
count, starting channel number and number step. Use the advanced settings
to select included and excluded library IDs, media kinds, excluded genres,
naming prefix and suffix, and automatic artwork selection.

New configurations start at channel 1 and allow up to 250 automatic channels by
default. Saved limits and existing channel numbers remain in place when upgrading.
Scheduled refreshes normally add up to 25 eligible channels at a time. Adjust
**Maximum additions per refresh**, or disable **Add new automatic channels
during refresh** to hold the lineup size. Manual channels count separately.

From 0.2.0.19, lowering **Maximum automatic channels** keeps the lowest-numbered
enabled automatic channels active. The rest appear under **Paused by limit**
in the Channel Manager. They keep their IDs, channel numbers and settings.
Raise the limit to bring those channels back. If native Live TV is enabled,
saving a new limit queues the Jellyfin guide refresh to update the native
lineup. If the limit was already saved before upgrading, the next native
guide refresh applies it. Manual channels remain outside this limit, so an
automatic limit of 300 with three enabled manual channels can show 303 channels.

Choose which channel categories, media types and libraries can contribute to
Autotune. Include and exclude lists refine the eligible libraries. When native
broadcast is enabled, Autotune selects new channels only from the configured
shared libraries. Clearing all channel categories stops new recommendations.
**Skip equivalent automatic lineups** compares common automatic categories
with existing stations that have the same eligible media and playback order.
Recent, seasonal and dedicated source channels keep their own programming
rules even when their current media pools overlap.

Autotune groups actual library metadata into available movie, television,
music and collection categories, plus mixed movie and television stations
when both types are available. Mixed genre stations require a matching genre
in each type. With the corresponding categories selected, it assigns new
numbers to original TV networks first, followed by streaming TV and historical
TV networks when enabled, then genres, playlists, directories and the remaining
categories. Original TV networks include verified international networks when
selected. See [network classification](network-classification.md) for the
evidence used to identify a broadcaster.

Enable **Directories** under **Channel categories** to generate stations from
physical subfolders Jellyfin has already indexed in the selected libraries.
Library roots and virtual groups are excluded. A directory channel follows the
folder's Jellyfin item ID, and its eligible descendants feed future programming.
The minimum item count and runtime apply to each directory.

Autotune skips sources below the thresholds. Repeated Autotune preserves saved
definitions, including their IDs, numbers, names and enabled state. The optional
scheduled refresh adds newly qualifying channels in the same priority order.

## Library changes and future programming

After Jellyfin indexes new or updated items, PseudoTV tracks the affected
media, groups and folders. A normal lineup refresh processes those changes.
Initial startup, library topology changes and unusually large event batches
can require a complete index. The diagnostic panel shows which mode ran and
how many items or groups it inspected.

With **Update future programming when library content changes** enabled,
affected stations can use new content after the protected window. PseudoTV
preserves the current programme and linked clips in its programming run.
Other stations extend their existing schedules. Turn that option off to keep
published future programming and apply library changes through ordinary
schedule extension.

The Jellyfin scheduled task **Update PseudoTV lineup** runs every two hours by
default. Use Jellyfin's scheduled-task controls to change its cadence or run it
on demand. **Refresh the Jellyfin guide when the lineup updates** queues the
stock native guide refresh after a successful schedule write. Streams still
start on demand.

Use Preview Autotune to review proposed stations, preserved stations and
skipped categories with their reasons before using Apply. The revision check
asks you to reload if the lineup changes after preview.

See [feature parity](feature-parity.md) for categories and eligibility
differences from Kodi.

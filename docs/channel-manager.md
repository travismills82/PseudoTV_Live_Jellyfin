# Channel manager

Open PseudoTV Live for Jellyfin under Dashboard and Plugins. Use Create
channel to assign a number, name, optional group, sources and ordering.
Search by channel number, name or group. Use the enabled-state filter and
sort control to refine the results. The list shows up to 25 rows per page.
Choose libraries, collections or playlists from the source selector, or use
Search playable items to add individual media. Logo item ID references a
Jellyfin artwork item. Use the artwork section to choose a permitted item
or leave it unset for a generated station logo. The native guide applies its
sharing policy.

To show a channel-number badge during playback, enable **Show channel number
on video** in Channel artwork. Choose one of four corners, an opacity from
10% to 100%, and an approximate badge height from 5% to 20% of the frame.
The option is off by default. When enabled, it defaults to the top right
at 70% opacity and 10% size. New programme or filler segments use the
saved settings. To see the change immediately, reconnect to the channel.
Use the Graphic watermark controls in Channel artwork to upload or select a
station graphic and preview its placement. Select a default upload in
Streaming and hardware acceleration to reuse it across channels.
See [streaming](streaming.md#station-watermark) for the output behaviour.

Each row has Edit, Duplicate, Preview and Delete actions. The channel number
sets display order. Use the channel search and row checkboxes to enable or
disable the selected channels. Save uses a revision check so a second
administrator's edits can be reloaded before retrying.

Before saving, use Preview unsaved schedule to see upcoming entries for the
draft. The preview uses the current revision and preserves published entries
guarded by the scheduling window.

Open Advanced sources and rules for typed JSON source filters, channel
rules, filler pools and calendar blocks. See [channel rules](channel-rules.md).

Open **Playlist and XMLTV exports** to give the station an export-specific
name or enter group exclusions, one per line. A group exclusion omits every
matching channel from both exports, including its XMLTV programmes. Matches
ignore case and surrounding whitespace. The highest-numbered eligible
channel with a positive playlist starting number sets consecutive M3U
numbers for the filtered lineup. A blank or zero value adds no numbering rule.
The override name follows the programme metadata setting and authorization
policy. This section controls the authenticated exports and leaves the native
channel numbers and names in the Live TV guide intact.

[Channel manager with an isolated synthetic lineup](screenshots/jellyfin-channel-manager.png)

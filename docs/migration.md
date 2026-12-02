# Migration from Kodi

Select the channel JSON and optional Kodi settings XML under Import and
export. Choose Detect, Nightly or Legacy for the rule numbering. Detect
reports rule 505 as ambiguous when neighboring IDs fail to establish a
numbering scheme.

## Source paths and artwork

Enter an optional mapping per line in the Kodi path mappings field.
Use the Kodi path on the left and the absolute path already indexed by
this Jellyfin server on the right.

```text
D:\Videos => /media/videos
\\nas\TV => /media/television
smb://nas/My%20Films => /media/films
/home/kodi/playlists/documentaries.xsp => jellyfin:2173f14d-7f89-4f1a-aac1-be3ae034fa7b
```

The longest explicit root match wins. Drive and share prefixes ignore
case. The resulting path follows the Jellyfin server's native path
comparison, including case on Linux. An explicit Jellyfin ID is also
accepted as a source. For a Kodi smart playlist, create the equivalent
Jellyfin playlist or collection first, then map the exact exported
`.xsp` path to that Jellyfin item ID. The importer does not translate or
execute Kodi playlist XML, Kodi add-ons, network requests, or commands.
An SMB source is matched as text through an explicit mapping. Jellyfin's
own media index must already have the matching file or folder.

Channel logos and the nightly logo override can use the item ID or the
path of artwork already associated with an indexed Jellyfin item. The
importer finds the first eligible Logo, Primary or Thumb attachment in
that order. Associate standalone graphics with an authorized Jellyfin item before
retrying the migration. Unmatched and ambiguous paths
are reported by ordinal. The preview contains only references the active
administrator is authorized to see.

## Review, apply and undo

1. Select **Preview Kodi migration** and review the proposed channels,
   supported rules and issues. The preview classifies additions, updates
   with the same stable Kodi ID, number conflicts and invalid sources.
2. Select **Update existing channels with matching Kodi IDs** only if the
   update should replace that channel's settings. Select **Apply supported
   settings** to apply the proposed global defaults. Number conflicts with
   other channels are skipped. Channels with unresolved rules or sources are
   proposed as disabled for review when a playable source is known.
3. Select **Apply reviewed migration** and confirm. The server recalculates
   the proposal against the current authorized index and revision before
   writing it. An outdated preview requires another dry run.
4. **Roll back last Kodi migration** restores the previous lineup and settings
   for the administrator who applied the import. The rollback persists across
   Jellyfin restarts. Another lineup edit or migration supersedes that rollback
   point. Schedules are recalculated from the current Jellyfin index using
   the normal protected guide window.

The converter recognizes channel identity, number, name, primary group,
source selection, local artwork, guide visibility, export rules, supported
sort options, ordered episodes, genre exclusions, duration, dayparts,
local filler pools and selected defaults like guide days and Autotune.
Local pre-roll and post-roll use the native bounded single-clip pools.
Kodi probability, multiple ads, add-on fillers, unsupported sorting,
seasonal lookups, unsupported setting values and other options are marked
for review. Global filler disable maps to default pools. Explicit
per-channel Jellyfin filler settings continue to override defaults.

Kodi database IDs only identify records on the original installation.
Use explicit Jellyfin item IDs or local path mappings. Unsupported Kodi
node queries and providers need equivalent Jellyfin sources or manual
rules. Native plugin configuration import remains a separate workflow.
See [upstream audit](upstream-audit.md#rule-dispatch-and-migration-hazards)
and [feature parity](feature-parity.md#rule-mapping).

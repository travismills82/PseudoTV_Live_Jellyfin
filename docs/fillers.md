# Fillers

Reference clips in administrator-selected Jellyfin libraries, folders,
collections, playlists or individual items. Configure filler pools in the
channel rules or global defaults. Each pool has a position, its own source
filter, optional programme genres, frequency, maximum duration and repeat
interval.

Use PreRoll, PostRoll, MidRoll or Padding. A mid-roll requires an explicit
`MidRollAfterMinutes` and a matching pool. The scheduler records the first
programme segment, filler and resumed segment with its media offset. A
calendar block marked `CommercialBlock` schedules the selected clips into
a fixed slot. Filler clips consume time in the programme timeline.

Use synthetic, original or licensed clips. The scheduler excludes reserved
filler media from the ordinary programme pool for that scope. The named
filler roles and full upstream selection parity are tracked in
[feature parity](feature-parity.md).

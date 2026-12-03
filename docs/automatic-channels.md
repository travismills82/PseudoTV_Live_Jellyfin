# Automatic channels

Set minimum item count, minimum available minutes, maximum automatic channel
count, starting channel number and number step. Use the advanced settings
to select included and excluded library IDs, media kinds, excluded genres,
naming prefix and suffix, and automatic artwork selection.

New configurations start at channel 1 and allow up to 150 automatic channels by default.
Scheduled refreshes also add eligible automatic channels by default. Disable
**Add new automatic channels during refresh** to keep the current lineup size.

Autotune groups actual library metadata into available movie, television,
music and collection categories, plus mixed movie and television stations
when both types are available. Mixed genre stations require a matching genre
in each type. It skips groups under the configured thresholds. A stable key derives the channel ID, and new stations skip
occupied numbers. Repeated Autotune preserves already-created definitions,
including their numbers, names and enabled state. The optional scheduled
refresh adds newly qualifying categories to the existing lineup.

Use Preview Autotune to review proposed stations, preserved stations and
skipped categories with their reasons before using Apply. The revision check
asks you to reload if the lineup changes after preview.

See [feature parity](feature-parity.md) for categories and eligibility
differences from Kodi.

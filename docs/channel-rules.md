# Channel rules

A schedule block inherits unset fields from the channel, and a channel
inherits unset fields from the global defaults. A defined filter replaces
the inherited filter for that level, then applies after the selected source
filter. Each channel builds its own order and repeat state.

The player order options include sequential title order, deterministic
shuffle, deterministic random, chronological episodes, interleaved series,
premiere date and recently added. A minimum repeat interval can introduce
station slate time until content becomes eligible again. The repeat switch
controls reuse of the selection. Padding aligns programme runs to an
interval and can use filler and slate.

Calendar blocks define local start and end times, weekdays, date bounds,
month, day or a supported holiday, with priority for overlaps. A block that
ends at or before its start crosses midnight. Fixed boundaries can end a
programme at the next block. During a skipped clock hour, a boundary advances
to the next valid minute. During a repeated hour, opening uses the earlier
offset occurrence and closing the later one.

Use the [upstream rule map](feature-parity.md#rule-mapping) for migration
semantics and known differences.

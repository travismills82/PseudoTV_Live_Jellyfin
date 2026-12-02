# Migration from Kodi

Select the upstream channel JSON and optional settings XML under Import and
export. Choose Detect, Nightly or Legacy rule numbering and run Preview Kodi
migration. Auto detection treats rule 505 as ambiguous when surrounding IDs
fail to establish a dialect.

The preview matches paths against indexed Jellyfin items and library roots.
It reports unknown paths, unsupported Kodi schemes, settings and rule
options. Supported proposals include channel identity, number, name, primary
group, resolved sources, duration filtering, selected scheduling rules,
guide visibility, guide days and Autotune. Review disabled proposals and
resolve conflicts before adding the channels. Native configuration import
uses the current revision and turns off broadcasting until reviewed.

See [the upstream audit](upstream-audit.md#rule-dispatch-and-migration-hazards)
for the source format and [feature parity](feature-parity.md#rule-mapping)
for rule details.

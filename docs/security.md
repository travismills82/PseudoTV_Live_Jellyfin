# Security

Administrative APIs require Jellyfin's elevation policy. Native streaming
checks the authenticated user's Live TV and media playback permissions.
The tuner has a shared audience because Jellyfin's tuner API does not pass
a viewer ID. Library resolution verifies that every enabled account can see
the item and that it belongs to a configured shared library. A session's
HTTP playback keeps the identity of the viewer who opened it.

The internal encoder transport accepts a single reader, uses a separate
ephemeral loopback URL, and rejects nonloopback and forwarded requests. A
Jellyfin response filter removes the internal URL from client media-source
responses. Jellyfin can record the loopback URI in internal FFmpeg
diagnostics. Treat logs from the isolated instance as private and redact
them before exporting.

The library index and migration operate on Jellyfin item IDs and known
sources. The plugin launches FFmpeg with structured arguments, an input
format allowlist and restricted file protocols. Migration disables DTD
processing and reports unresolved sources. Export links exclude credentials.

## Open release gates

Jellyfin 12.4 stores neutral guide records. Opt-in programme titles and
descriptions are projected into Live TV responses only after current
audience and source checks. The isolated test verified visibility loss
through the same programme ID immediately after library access revocation.
Native artwork and cache behavior, HLS session and segment authorization,
policy changes during active streams and recorded-media access remain open.
Native recordings are disabled by default.

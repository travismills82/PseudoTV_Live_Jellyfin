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

Jellyfin 12.4 caches materialized native guide records. Rich metadata is
opt-in and needs verification for existing programme, image and recording
IDs after an account loses library or rating access. The current approved
test scope uses redacted native guides. Validate the HLS session and segment
authorization path, policy changes during broadcast, DVR lifetime and
user restrictions before qualifying a release.

# Streaming

A tune attaches to the scheduled programme for the current UTC time and
seeks to its elapsed offset. Each served stream has a bounded pipe and a
session reservation. FFmpeg normalizes mismatched inputs to H.264, AAC
stereo and MPEG-TS. Where the playback profile permits it, Jellyfin remuxes
the normalized output for HLS. Original source stream copy is still open. Jellyfin 12.4 retains
its native event-playlist segments until it closes the HLS session. A rolling
retention plan and extended Web playback qualification remain open. The
pinned server creates an event playlist with an unlimited segment list in
DynamicHlsController.cs. A bounded plugin-owned HLS output is a candidate
for avoiding that dependency. See [Jellyfin source revision](upstream-versions.md).

At a programme boundary a new FFmpeg segment starts with a fixed output
profile and an updated transport offset. The plugin normalizes MPEG-TS
continuity counters. Missing or prematurely ending inputs can yield a
generated slate for the rest of their schedule interval. Deinterlacing
is enabled by default. Subtitles and HDR profile behavior need qualification.

The default profile is 1280 × 720 at 30 frames per second, with a 2400 kbps
video target, 128 kbps AAC and up to two stream reservations. Adjust the
profile to fit the host. Each active viewer presently receives an independent
pipeline. Unopened reservations expire, and disconnect closes the active
worker. See [progress](progress.md) for native and fixture timing evidence.

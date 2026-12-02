# Streaming

A tune attaches to the scheduled programme for the current UTC time and
seeks to its elapsed offset. Each served stream has a bounded pipe and a
session reservation. FFmpeg normalizes mismatched inputs to H.264, AAC
stereo and MPEG-TS. Native HLS uses the plugin's viewer-bound fMP4
muxer and rolling cache. The muxer copies the normalized tracks.
Source stream copy and additional transport formats remain open.
See [bounded HLS](hls-cache.md) for settings, cache limits and diagnostics.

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

## Station watermark

Enable the optional badge per channel in the [channel manager](channel-manager.md).
FFmpeg draws the configured channel number with the same seven-segment
glyphs as the generated guide logo. White digits use the selected opacity
and the dark background uses 60% of that opacity. Size snaps to whole
glyph pixels and shrinks to fit a narrow output. The renderer accepts
typed position, opacity and size settings and needs no input image or
font files.

The badge is drawn after resolution and frame rate normalization and before
hardware upload. It is part of the video in MPEG-TS and the fMP4 HLS remux,
including fillers and generated slates. Recordings made with the setting
enabled capture it in the video. The option controls a fixed channel number
badge. Logo images, arbitrary text and client-side overlay controls are
outside this option.

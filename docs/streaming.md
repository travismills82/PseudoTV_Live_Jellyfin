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
continuity counters. From 0.2.0.21, a new HLS encoder has ten seconds to
emit its first packet. After output starts, the four-second stall
watchdog resumes. Missing or prematurely ending inputs can yield a
generated slate for the rest of their schedule interval. Deinterlacing
is enabled by default. Channels can opt into [live text subtitle rendering](live-subtitles.md).
HDR profile behavior needs qualification.

The default profile is 1280 × 720 at 30 frames per second, with a 2400 kbps
video target, 128 kbps AAC and up to two stream reservations. Adjust the
profile to fit the host. Each active viewer presently receives an independent
pipeline. Unopened reservations expire, and disconnect closes the active
worker. See [progress](progress.md) for native and fixture timing evidence.

## Live audio language

Starting with 0.2.0.16, PseudoTV uses your Jellyfin profile's **Preferred
audio language** when you tune into a channel. Open the Jellyfin Web user
menu, select **Playback**, and choose a language. Clear **Play default audio
track regardless of language** if the language should take precedence over
the source's default. Save, stop the live stream and reopen the channel.

Each programme is resolved against those preferences. Programmes without
a matching track use Jellyfin's normal fallback audio selection. Native
recordings retain the station's first audio track. The live MPEG-TS and
HLS transports each provide one audio track, so there is no in-player
language switch. Versions 0.2.0.14 and 0.2.0.15 use the first source track
regardless of the viewer's profile.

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

### Graphic watermark

A channel can also composite a transparent PNG, JPEG or WebP station graphic.
In Channel artwork, enable the graphic overlay and select an upload, the
global default graphic, or the channel's artwork. Channel artwork uses the
configured logo item, or the generated station logo when no item is selected.
Preview graphic placement draws the same opacity, frame height, corner and
margins on a sample frame. The center option ignores margins. Channels can
suppress the graphic on scheduled fillers while keeping their number badge.

Uploads are limited to 2 MiB per request, four million input pixels, 64
stored graphics and 32 MiB total. Jellyfin FFmpeg decodes the selected raster
codec with bounded process and I/O limits, then stores one sanitized PNG
frame no larger than 512×512 in the plugin's data directory. JPEG remains
opaque. Use a transparent PNG or WebP to preserve an alpha channel. Animated
graphics are outside the supported format. The authorization checks use
Jellyfin's administrator policy for upload and preview. Library artwork
is resolved by item ID, requires shared audience access, and participates
in the same active and buffered stream authorization checks as programme
media. Settings take effect when the next programme is encoded. A missing
or deleted graphic leaves an unbranded programme. Back up the
`pseudotv-watermarks-v1` data folder together with the lineup if a
server move must preserve uploaded graphics.

The overlay composites on the CPU after software normalization and before
the existing hardware upload. Intel VA-API continues to encode the output
without transferring an already-uploaded frame back to system memory.
The composite is part of H.264 picture data, so it survives the HLS remux
and is included in native MPEG-TS recordings. Each recording keeps the
graphics that were on air when it was captured. Graphics are disabled by
default, and blank settings preserve the existing pipeline.

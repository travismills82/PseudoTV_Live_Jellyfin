# Live subtitles

PseudoTV can render text captions into the live video. Selectable subtitles in
the player are unavailable on a PseudoTV channel.

To enable your Jellyfin subtitle preferences across the lineup, open the PseudoTV
**Settings** panel. Under **Streaming and hardware acceleration**, enable
**Follow Jellyfin viewer subtitle preferences by default** and save. This setting
is off by default. In your Jellyfin profile's **Subtitles** settings, select your
preferred language and **Always play subtitles**, then reopen the channel. You
can choose a different mode there if you want only forced captions or automatic
selection. The lineup default applies only to scheduled video for an authenticated
viewer. A channel's explicit subtitle setting takes precedence. New recordings
use the channel's own subtitle mode.

On versions 0.2.0.14 and 0.2.0.15, go to **Channels → Edit → Live subtitles** on
each channel you want to change. Set **Follow Jellyfin viewer preferences**, or
choose **Preferred track** and a subtitle language for everyone watching that
channel. Save the channel and reopen its stream.

## Channel settings

| Mode | Selection |
|---|---|
| Use Live TV default | Follow the broadcast option above. |
| Off for this channel | Disable captions for all viewers and new recordings on the channel. |
| Default or forced track | Choose a forced track before a default track. |
| Forced tracks only | Choose a track marked forced. |
| Preferred track | Choose an eligible text track even without a default flag. |
| Follow Jellyfin viewer preferences | Use the current viewer's preferred subtitle language and subtitle mode. Smart mode chooses forced captions only when the selected audio track matches the preferred subtitle language. The background recorder uses the channel language and the default-or-forced rule in this mode. |

Set a language such as `en`, `fra` or `pt-BR` to match eligible tracks in that
language. Leave it empty to let any language qualify. Language aliases and
regional variants match through their primary language code. For eligible tracks,
the hearing-impaired preference ranks matching SDH tracks first. The scheduled
source track carries its own language, default, forced and SDH metadata.

The plugin burns one selected text track into the normalized video. The same
caption pixels reach MPEG-TS, fragmented MP4 over HLS and new recordings. A
recording retains the captions when it is paused or seeked. Viewers cannot change
the rendered track within a running session. Reopen playback after changing a
viewer preference. Existing recordings keep the image they recorded.

## Format and transport coverage

| Source or transport | Behavior |
|---|---|
| Embedded SubRip, ASS, SSA, WebVTT and MP4 timed text | The selected track is converted to plain SubRip by the installed Jellyfin FFmpeg. |
| External SRT, ASS, SSA and WebVTT | The plugin accepts indexed text sidecars beside the movie, named for that movie. Filenames can include language and disposition suffixes. |
| Embedded graphics, DVB, PGS and VobSub | Unsupported in this path. These codecs carry images, and FFmpeg's text renderer cannot turn them into text subtitles. |
| Native MPEG-TS and fMP4 HLS | The current native tuner advertises H.264 and AAC for a schedule that may combine programmes, commercials and station slates. The HLS muxer exposes one audio/video variant. Both transports retain burned-in captions. |

In Jellyfin 12.4, native Live TV stream reservations describe the virtual channel.
Jellyfin's normal subtitle API addresses a particular item, media source and
subtitle track. A selectable Live TV track would require an authorized scheduled
rendition that follows source changes, plus verified client support. HLS can carry
a WebVTT rendition with timestamps mapped to the media clock, which is separate
from the two-track fMP4 output provided here. [Jellyfin subtitle API](https://github.com/jellyfin/jellyfin/blob/v12.4/Jellyfin.Api/Controllers/SubtitleController.cs) · [HLS timestamp mapping](https://www.rfc-editor.org/rfc/rfc8216.html#section-3.5)

The renderer preserves dialogue and line breaks. It normalizes styling and
omits ASS positioning, drawing commands and embedded fonts. Overlay rendering
runs on the normalized CPU frames before upload to the hardware encoder.
The configured hardware encoder still encodes the resulting video.

## Timing and authorization

The plugin resolves subtitles from the authorized local Jellyfin media source and
rechecks access throughout the same playback session. No new subtitle endpoint or
separate credential is issued. External file inputs must be a regular indexed
caption in the movie's folder and symlink sidecars are skipped. Remote subtitle
fetching is unsupported. Source files remain read-only.

Only the selected text track is extracted. In-container extraction scans the
file to find that track's cues. Extraction has a two-second budget and a 4 MiB
output cap, so long videos or slow storage can play without captions when
those limits are reached. The active reader keeps one parsed track in memory.
Pre-extracting captions and reusing them across viewers remains open.
A temporary permission-restricted render file is generated for each scheduled
video segment and removed on completion. The private cache admits up to 32
active or leftover files of at most 4 MiB each. Reaching the limit skips
captions while existing renders continue. An exclusive cache owner removes
recognized stale files on startup. Caption content, paths and timings are
excluded from application messages and the public stream description.

Each render file clips the cues at the scheduled source start and end and
converts elapsed source time to elapsed video time. A cue already active at
tune-in appears in the first video frames. A commercial, filler or slate gets a
separate renderer and starts with no programme captions. If a hardware encoder
must resume a partial segment in software, the render window is calculated
again from the resumed media position.

With the plugin installed in an isolated test server, run
`scripts/test-live-subtitles.sh` to decode a live mid-programme tune, the next
commercial and the following HEVC source with a different selected caption.
The fixture also checks invalid configuration, native reservation ownership,
symlink sidecar exclusion, the viewer subtitle default, per-channel Off,
stale HLS authorization after permission revocation, and FFmpeg and caption-file
cleanup. Physical Android playback of the exact release package is a separate
qualification gate.

# Production performance

Jellyfin 12.4.0 on Ubuntu 26.04.1 LTS with an Intel N100, four CPU cores,
30 GiB RAM and an Intel UHD render device. Jellyfin uses its packaged
FFmpeg 8.1.3. These observations come from the real production library.
The previous isolated synthetic 100,000-item, 500-channel result remains
346.3 ms to generate and 85.5 ms to extend by two hours.
[Isolated benchmarks](performance-report.md)

| Production 0.2.0.6 measurement | Result |
|---|---|
| Plugin library index | 38,455 indexed items in 17.81 s on the first measured request |
| Autotune candidate generation | 120 internal candidates in 4.42 s |
| 26-channel schedule write | 1.04 s |
| 26-channel native 14-day guide refresh | 20.71 s observed, 10,230 guide entries |
| 30-channel native 14-day guide refresh | 24.77 s observed, 30,853 guide entries |
| MPEG-TS local tuning | Three tunes. First video 1.47 to 4.65 s and first audio 1.46 to 4.65 s, including local decode startup. Payload rate 2.79 to 2.87 Mb/s. |
| HLS local tuning and decode | 100-second sample. First video 6.98 s, first audio 7.02 s, 106 fragments and a 3.98 s maximum fragment-arrival gap. |
| HLS streaming cache | 33 fragments and 10,646,077 bytes peak across the samples. Returned to zero bytes after closing the test reader. |
| HLS worker count and service memory | Two FFmpeg workers with one HLS viewer. Zero PseudoTV workers after cleanup. Peak service cgroup memory 1,168,097,280 bytes, including workers and cgroup cache. |

The MPEG-TS and HLS probes record decode milestones and transport timing.
They do not establish content-position error or audible A/V skew on
unmarked production media. The controlled timestamp and cue test remains
in the isolated qualification. [0.2.0.6 qualification](qualification-0.2.0.6.md)

## 0.2.0.10 production follow-up

The exact upgraded binary decoded 51 HLS fragments in a 45-second probe.
Video decoded at 7.25 s and audio at 7.28 s. FFmpeg used `h264_vaapi`
to encode and software decoding on the observed source. Two workers
ran during the probe, one normalizing the stream and one repackaging
HLS. Cache peaked at 32 segments and 10,109,199 bytes. Both the cache
and the worker count returned to zero.

The service cgroup peaked at 880,582,656 bytes, including page cache.
The production probe verified the encoder path. GPU utilization
and hardware decoding were NOT TESTED. Four real music channels
previously decoded a non-silent audio signal. Paired viewing worked on
one channel and on two channels. The longest first-frame time in those
paired samples was 12.22 s.

| Staged lineup | Autotune | Native guide | Service cgroup after refresh |
|---|---|---|---|
| 50 channels | 0.51 s | 114.85 s | 635 MiB |
| 100 channels | 1.19 s | 145.68 s | 859 MiB |
| 153 channels | 1.21 s | 173.97 s | 1,213 MiB |

At the end of the 153-channel refresh there were zero PseudoTV FFmpeg
workers. The 0.2.0.12 logo update retained all 153 schedules. The final
plugin state after the branding update occupied 182,345,151 bytes.

On 0.2.0.12, local MPEG-TS decoded first video in 3.64 seconds
on All Television and 1.58 seconds on Music Mix. Both samples
decoded audio and cleaned up their workers after disconnect.

## Network candidate 0.2.0.14 on the production server

| Measurement | Observed |
| --- | --- |
| Channels at the measured idle checkpoint | 228 |
| Whole Jellyfin service CPU, 10-second idle sample | 0.08% of one CPU core |
| Whole Jellyfin service memory at the end of that sample | 1,205.5 MiB |
| PseudoTV idle streaming workers, HLS playlists and readers | 0 |
| Native guide refresh during the expanded rollout | 3 min 11 s, 4 min 26 s, and 6 min 37 s at 253 channels |
| Time to first Android playback report, three production tunes | 2.20 s for TBS, 1.14 s for Netflix Movies and 2.17 s for Netflix TV |
| Media position reported by Android | Advanced by 4.0 s in all three observations |
| Observed FFmpeg hardware encoder | Intel VA-API H.264 on all three channels |
| PseudoTV state at the 178-channel checkpoint | 142,779 programme slots, 106,814,237 bytes, no gaps, overlaps or nonpositive durations |

A sampled Netflix TV tune started 183.926 seconds into its scheduled
episode. The production FFmpeg worker opened the input at 183.761 seconds,
a 0.165-second difference before Android buffering. The final 253-channel
idle sample measured 0.06% of one CPU core over ten seconds and 1,484.7 MiB
of whole-service memory, with zero FFmpeg workers, HLS playlists,
reservations or readers.

Android timing is measured from the on-device tap to a matching server-side
playback report. This measurement does not identify the actual instant of
the first decoded display frame or first audio sample. Jellyfin's native
guide update writes its own data after plugin schedule publication. Guide
write time dominates the duration of this staged production rollout.

# Performance report

## Native guide refresh window (0.2.0.19)

On an isolated Jellyfin 12.4.0 instance, 13 synthetic channels shared a
five-minute fixture and a 14-day PseudoTV schedule. Jellyfin's scheduled-task
timestamps measured 41.53 seconds for a repeat refresh with seven native days
and 12.03 seconds with three native days. The first shortened refresh took
about 67 seconds while Jellyfin removed entries outside the new window.
The repeat on the packaged candidate used the same channel count and
15-minute programmes. Warm refreshes took 11.34 seconds and 5.68 seconds,
respectively. XMLTV still contained programming beyond day 12. Timing depends
on the number of guide entries, server load and other native guide providers.
Production timings for this candidate have not been measured.

## Core schedule and guide

One Release run on the Intel N100 host generated the four synthetic media
libraries and all 20 requested sizes on 2026-12-02. The 14-day guide uses
ten source libraries, 25 to 109 minute programmes and deterministic shuffle
per channel. The extension moves the clock forward by two hours. XMLTV was
serialized to a byte-counting stream. Retained managed memory includes both
schedule snapshots after collection. It excludes Jellyfin's process and the
fixture media-index baseline. Browser and media-server activity overlapped
this run, so the timings describe the observed live-host conditions.

| Items | Channels | Autotune ms | Autotune channels | Initial ms | Extend ms | XMLTV ms | XMLTV MiB | Retained MiB |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1000 | 10 | 138.0 | 10 | 248.6 | 170.7 | 179.1 | 0.64 | 0.81 |
| 1000 | 50 | 19.3 | 50 | 879.0 | 237.2 | 1257.2 | 3.20 | 3.93 |
| 1000 | 100 | 514.6 | 62 | 1068.6 | 445.7 | 2153.3 | 6.40 | 7.85 |
| 1000 | 250 | 32.4 | 62 | 1635.1 | 407.7 | 786.1 | 16.01 | 19.58 |
| 1000 | 500 | 19.9 | 62 | 2487.7 | 390.9 | 627.2 | 32.02 | 39.11 |
| 10000 | 10 | 61.9 | 10 | 98.2 | 65.0 | 15.0 | 0.59 | 0.89 |
| 10000 | 50 | 54.6 | 50 | 354.0 | 117.2 | 174.3 | 2.98 | 3.90 |
| 10000 | 100 | 100.5 | 62 | 537.6 | 378.5 | 279.9 | 5.98 | 7.77 |
| 10000 | 250 | 82.8 | 62 | 593.5 | 341.3 | 951.9 | 14.99 | 19.42 |
| 10000 | 500 | 72.4 | 62 | 2999.5 | 1057.8 | 793.8 | 29.99 | 38.84 |
| 50000 | 10 | 125.1 | 10 | 122.6 | 130.3 | 14.5 | 0.60 | 1.15 |
| 50000 | 50 | 114.1 | 50 | 1054.7 | 946.7 | 98.2 | 3.00 | 3.88 |
| 50000 | 100 | 179.2 | 62 | 2137.3 | 2069.5 | 139.7 | 6.00 | 7.77 |
| 50000 | 250 | 245.9 | 62 | 1507.9 | 3615.6 | 209.6 | 15.00 | 19.37 |
| 50000 | 500 | 163.6 | 62 | 3577.7 | 4584.1 | 439.4 | 30.05 | 38.74 |
| 100000 | 10 | 425.6 | 10 | 337.5 | 436.4 | 7.0 | 0.61 | 1.29 |
| 100000 | 50 | 384.3 | 50 | 1181.9 | 471.9 | 31.9 | 3.02 | 3.93 |
| 100000 | 100 | 384.3 | 62 | 2694.0 | 1329.1 | 165.2 | 6.03 | 7.79 |
| 100000 | 250 | 712.4 | 62 | 3611.1 | 7527.0 | 508.5 | 15.07 | 19.44 |
| 100000 | 500 | 261.4 | 62 | 7788.1 | 8408.4 | 523.5 | 30.11 | 38.81 |

Run `scripts/benchmark.sh --full` to reproduce the matrix. This run covers
Autotune, initial generation, incremental extension and XMLTV serialization.
Isolated startup and disk-write benchmarks, large Jellyfin library ingestion,
steady-state CPU/GPU, disk consumption during playback and viewer scaling
beyond two sessions remain open.

## Shared library lookup

A second full run reused one candidate index for scopes restricted to named
libraries. In the 100,000-item, 500-channel scenario, initial generation
measured 4,328.7 ms and the two-hour extension measured 2,127.3 ms. The
first run measured 7,788.1 ms and 8,408.4 ms for the same operations.
Both runs generated 151,785 entries and exactly 31,572,411 XMLTV bytes.
Single runs on a shared host give observed timings. They do not establish
a controlled percentage speedup.

## Shared candidate ordering

The qualification worktree ran all 20 scenarios before and after sharing the
validated, canonically ordered candidates for simple single-library sources.
The sharing is confined to one schedule generation with a 64-source and
250,000-item-reference limit. Shuffle and repeat history remain per channel.

| Items | Channels | Measurement | Before | After |
|---:|---:|---|---:|---:|
| 100,000 | 500 | Initial schedule | 2,068.1 ms | 485.8 ms |
| 100,000 | 500 | Two-hour extension | 2,919.4 ms | 197.0 ms |
| 100,000 | 500 | XMLTV | 808.0 ms | 527.9 ms |
| 250,000 | 1,000 | Initial schedule | 23,909.8 ms | 2,742.6 ms |
| 250,000 | 1,000 | Two-hour extension | 43,348.9 ms | 2,432.1 ms |
| 250,000 | 1,000 | XMLTV | 1,727.8 ms | 4,329.3 ms |

The emitted guide at 100,000 items had 151,785 entries and 31,572,411
bytes in both runs. The 250,000-item stress fixture produced 303,201 entries
and 63,270,252 bytes in both runs. Managed retained memory changed from
40,731,280 to 40,723,056 bytes at 500 channels, and from 81,617,832 to
83,448,024 bytes at 1,000. Guide serialization does not use the ordering
cache. Other isolated tests were active on the host, and the slower stress
serialization needs a controlled repeat before attributing it to the change.
The 1,000-channel measurement uses the core harness with `scripts/benchmark.sh
--stress`. The server still validates a maximum of 500 configured channels.

## Exact 0.2.0.2 measurements

The complete matrix was repeated while isolated Jellyfin services ran
on the host. At 100,000 items and 500 channels, initial generation was
872.2 ms, extension was 152.9 ms, and 14-day XMLTV serialization was
402.8 ms for 151,785 entries and 31,572,411 bytes. The saved
pre-qualification baseline was 4,328.7 ms initial and 2,127.3 ms
extension. At 250,000 items and 1,000 channels, initial generation was
4,637.6 ms, extension was 1,280.3 ms and XMLTV serialization was
4,044.5 ms for 303,201 entries. These measurements show scheduler
behavior under the actual shared-host load. The two CSV records are
in the 0.2.0.2 artifact directory.

An isolated HLS viewer received its first media playlist in 6.72
seconds. Over 38 seconds the cache held at most 20 fragments and
3,481,498 bytes, with zero bytes after required cleanup. An 85-second
decoder test on the preceding 0.2.0.1 package read 93 HLS fragments
with a maximum 1.43-second arrival gap. Its sampled peak was 31
fragments and 5,393,475 bytes. The latter was a different cache
profile, with the default playlist window and grace interval.

## Native playback

The isolated server had zero PseudoTV FFmpeg workers before tuning and
returned to zero after both readers disconnected. In a controlled software
test, first transport data arrived in 0.55 seconds. Over 44.7 seconds of
native MPEG-TS, the largest video and audio DTS gaps were 66.7 ms and
65.3 ms. The stock Web test reached two seconds of playback 10.99 seconds
after Play and continued past 25 seconds. Client buffering is included in
the Web measurement.

## Exact 0.2.0.3 comparison

The complete 20-case matrix and the optional stress case ran after the
Series Marathon and Recent First changes. The 100,000-item, 500-channel
case measured **366.4 ms** initial generation and **104.6 ms** for the
two-hour extension. The 0.2.0.2 comparison was 872.2 ms and 152.9 ms.
The older recorded baseline was 4,328.7 ms and 2,127.3 ms. All 21 cases
retained the same programme counts and XMLTV byte lengths across the
0.2.0.2 and 0.2.0.3 runs. At 250,000 items and 1,000 test channels,
the corresponding measurements were 1,725.9 ms and 844.7 ms. The
test profiles leave the server's 500-channel validation limit unchanged.

The exact-build device and host samples have distinct timings.
The median host MPEG-TS switch to decoded video was 658.6 ms. Android
HLS median Play-to-visible-video was 7.10 seconds, including the first
playlist window and playback buffering. See [the detailed timing
distribution](playback-accuracy.md).

## Exact 0.2.0.3 short HLS resource sample

The isolated software profile used 640×360 at 30 fps with synthetic media.
Each row samples 12 seconds once the playlist is ready. The sampler read
Jellyfin's diagnostics and the isolated Jellyfin process and its FFmpeg
children. CPU is a percent of one core, summed across these processes.
Worker CPU sampling misses ticks from processes that both start and exit
between samples. The trials kept playlists refreshing without decoding
client-side video. The Android measurements cover actual player decode.

| Active viewers | Median CPU on one core | Peak Jellyfin RSS MiB | Peak worker RSS MiB | Peak workers | Peak HLS bytes |
|---|---:|---:|---:|---:|---:|
| None | 0.92% | 422.9 | 0 | 0 | 0 |
| One | 27.67% | 433.3 | 73.2 | 2 | 3,505,498 |
| Two on one channel | 63.15% | 449.0 | 146.9 | 4 | 7,895,236 |
| Two on different channels | 49.80% | 456.3 | 144.9 | 4 | 7,783,507 |
| One after switching to another channel | 23.52% | 452.8 | 71.7 | 2 | 3,518,598 |

The maximum sampled Jellyfin descriptor and thread counts were 557 and
25. The isolated server wrote 5.91 MiB in the same-channel sample, as
reported by Linux process I/O accounting. It returned to zero streaming
workers, playlists and HLS bytes after the last connection. The current
HLS path keeps separate authenticated pipelines even for the same channel.
These short software trials establish a resource baseline. GPU utilization,
higher simultaneous viewer counts and live operation with a large
Jellyfin library still require separate measurements.

One warm isolated restart took 31.21 seconds to reach the startup script's
HTTP readiness check. The synthetic fixture's Jellyfin database file
occupied 4,759,552 bytes. Both figures include the test server's loaded
libraries and plugins. Cold startup and large-library storage remain
unmeasured.

## Exact 0.2.0.4 comparison

All 20 scheduler scenarios and the 250,000-item stress case passed.
They matched 0.2.0.3 on programme counts and XMLTV byte lengths in
every case. The first run at 100,000 items and 500 channels measured
559.5 ms initial, 456.2 ms for the two-hour extension and 437.9 ms
for XMLTV. The 250,000-item, 1,000-channel stress case measured
4,356.1 ms initial, 1,847.2 ms extension and 2,542.7 ms XMLTV.

The long extension in the first run prompted three alternating complete
matrix runs of the two exact source revisions on the same shared host.
The 100,000-item, 500-channel results were:

| Revision | Initial median ms | Extension median ms | XMLTV median ms |
|---|---:|---:|---:|
| 0.2.0.3 | 413.6 | 114.5 | 316.6 |
| 0.2.0.4 | 478.3 | 125.7 | 364.1 |

The 0.2.0.4 extension measured 96.9–142.9 ms in the alternating runs,
overlapping the earlier candidate's 94.7–121.9 ms range. Both revisions
had substantial between-run variance. The scheduler and Autotune
implementations are identical, while channel validation and guide
export rules changed. The measurements do not establish the cause of
the remaining median difference. The original 4,328.7 ms initial and
2,127.3 ms extension baseline remains preserved. Raw CSVs are under
`.artifacts/qualification/0.2.0.4/`.

## Exact 0.2.0.6 comparison

The complete 20-scenario matrix and 250,000-item stress case produced the
same number of programmes and XMLTV bytes as the exact 0.2.0.4 run.
At 100,000 items and 500 channels, the 0.2.0.6 run measured **346.3 ms**
initial, **85.5 ms** for the two-hour extension, and **212.5 ms** to
serialize 31,572,411 XMLTV bytes. The 0.2.0.4 paired-run medians
were 478.3 ms, 125.7 ms and 364.1 ms.

At 250,000 items and 1,000 core test channels, the exact 0.2.0.6 run
measured 1,369.6 ms initial, 719.4 ms for the extension and 845.3 ms
for 63,270,252 XMLTV bytes. The server still validates the normal
500-channel maximum. These timings come from separate shared-host runs.
The observed differences do not isolate the effect of any one change.
The CSV records are in `.artifacts/qualification/0.2.0.6/`.

The independent 135-second mixed HLS probe on exact 0.2.0.6 decoded
145 fragments over 135.7 seconds, with a maximum arrival gap of
1.564 seconds. The rolling cache peaked at 33 fragments and
5,361,596 bytes. The isolated Jellyfin process measured 524–547 MiB
RSS, 20–23 threads and 554–565 open descriptors in five-second
samples. All active streaming workers, reservations and cache data
cleared. These figures describe the requested short probe. The 24-hour
gate remains **DEFERRED**.

## Network classification candidate 0.2.0.14

The 20-scenario synthetic fixture matrix ran on the production host in
development isolation. At 100,000 items and 500 plain-library channels,
initial scheduling took 363.8 ms, the two-hour extension took 103.4 ms,
and XMLTV serialization took 241.8 ms for 151,785 slots. The earlier
measured 0.2.0.6 comparison was 346 ms and 86 ms. Nearby isolated Jellyfin
tests were active during this run.

A separate 100,000-item configuration generated 300 typed network/studio
stations and filled the remaining 200 slots with plain-library stations.
Autotune took 384.2 ms, initial scheduling 1,473.1 ms, extension 501.1 ms
and XMLTV serialization 957.0 ms for 151,633 slots. The fixture retained
approximately 40.0 MiB of managed memory above baseline. These timings
measure core scheduling and serialization, independently of provider calls,
Jellyfin guide ingestion and production storage.

## Network-first Autotune

The existing 20-scenario synthetic matrix completed with the network-first
priority. At 100,000 items and 500 plain-library channels, Autotune took
197.0 ms, initial scheduling 321.7 ms, two-hour extension 97.2 ms and XMLTV
serialization 238.3 ms. There were 151,785 programme slots. The separate
typed-affiliation run generated 300 network and studio stations. Autotune
took 293.7 ms, initial scheduling 1,038.1 ms, extension 335.8 ms and XMLTV
serialization 851.3 ms. These are single synthetic runs. Folder discovery,
external provider requests and native Jellyfin guide ingestion are outside
their scope.

## Exact 0.2.0.15 synthetic regression

The 20-scenario matrix passed in the exact release worktree. In a repeat
with the concurrent streaming suite finished, the 100,000-item,
500-channel case generated 151,785 slots. Initial scheduling took
291.5 ms, a two-hour extension took 86.6 ms, and XMLTV serialization
took 195.7 ms. An earlier concurrent run of the same case took
999.5 ms, 183.7 ms and 738.9 ms respectively. These synthetic timings
measure core scheduling and serialization. The production report
records Jellyfin's separate guide ingestion and real-device playback.

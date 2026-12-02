# Performance report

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

## Native playback

The isolated server had zero PseudoTV FFmpeg workers before tuning and
returned to zero after both readers disconnected. In a controlled software
test, first transport data arrived in 0.55 seconds. Over 44.7 seconds of
native MPEG-TS, the largest video and audio DTS gaps were 66.7 ms and
65.3 ms. The stock Web test reached two seconds of playback 10.99 seconds
after Play and continued past 25 seconds. Client buffering is included in
the Web measurement.

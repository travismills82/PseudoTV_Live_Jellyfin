# Endurance qualification

## Preserved development run

The first 24-hour run started on 2026-12-02 at 13:18 CST on isolated
port 18096. It is reading MPEG-TS from version 0.1.0.0, produced at
`fbc4b2024fdc26891db4a14ad4d768ccdddc51e2`. Its earliest completion is
2026-12-03 at 13:18 CST. The status remains **NOT TESTED** for the full
24 hours while the harness is active.

The preserved package SHA-256 is
`05cb38daaba0cab53f6783c7146907e4f242594522e67667a89175fdecdeec13`.
The checkpoint branch `checkpoint/validated-0.1.0.0` points to that source.
The subsequent commits through `fd04c5a` change docs and test tooling.
They contain no changes to the packaged plugin or its core.

The original reader had received 463,015,424 aligned MPEG-TS bytes at
2,400.829 seconds, with one FFmpeg process at that sample. A separate
read-only observer tracked worker identities, RSS, CPU ticks, thread
and descriptor counts, file counts and recovery/error markers. In its
first 137 samples, Jellyfin used 383.4–384.1 MiB RSS, 514–519 file
descriptors, 20–22 threads and 1.2–4.3% of a single core. The largest
sampled FFmpeg RSS was 45.6 MiB. The observer saw 71 worker starts,
including ordinary programme changes, and no sampled error, recovery
or fallback log markers. Neither the worker PID count nor the MPEG-TS
reader proves the exact programme transition count. The isolated cache
held 184 bytes, with no HLS segments. This is a software and MPEG-TS
run. GPU utilization, decoder presentation, programme timecode
accuracy and A/V sync measurements are unavailable in this run.

The isolated worktree owns the observer output. Read the original
`endurance.samples.jsonl` and `endurance.result.json` under its
`.artifacts/endurance-24h` directory. Use `scripts/observe-endurance.py`
with a new output path outside the original worktree to start another
passive observer. It checks the tested package digest and process
command identities before sampling.

## Exact 0.2.0.2 HLS development run

The 0.2.0.2 ZIP began continuous decoded HLS playback on isolated port
18496 at about 14:25 CST on 2026-12-02. The earliest completion is
2026-12-03 at about 14:25 CST. The package SHA-256 is
`d0a23db46a86501fd064aabed9af1870112b2a63c12775ef141b5689976a3dd5`.
The run verifies both installed assemblies against the ZIP before tuning.
It records every media sequence and decodes the normalized audio and video
through FFmpeg. The harness records cache bytes, segments and encoder
count in `.artifacts/qualification/0.2.0.2/hls-24h/samples.jsonl`.
Read the final `result.json` before recording a completed result. Status
is **NOT TESTED** for the full 24 hours while it runs. This is a
single-viewer software HLS run.

## Release candidate

**NOT TESTED** for 24 hours. Changes to source access, playout or
HLS cache behavior require a new, exact-build qualification run.
The short MPEG-TS and HLS tests can establish isolated behavior and
help diagnose regressions. A full run also needs decoded playback,
both transports, concurrent viewers, channel switching, recording,
cap enforcement, cleanup, fault recovery and the hardware and
software paths exercised within the documented qualification scope.

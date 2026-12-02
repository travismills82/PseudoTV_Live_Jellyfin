# 0.2 development qualification

The tested package is `0.2.0.2` from
`2d572c4cf22704015e35b4752ce117f9b4de87c7` on
`feature/release-qualification`. The target is Jellyfin 12.4.0, ABI
12.4.0.0, `net10.0`, and SDK 10.0.403. PseudoTV uses a native
`ITunerHost` and `IListingsProvider`, supervised MPEG-TS playout and
a plugin-owned rolling fMP4 HLS muxer. The native recorder is opt-in.
See [streaming](streaming.md), [artwork](artwork.md) and
[security](security.md) for the scoped behavior.

| Package evidence | Value |
|---|---|
| ZIP | `.artifacts/qualification/0.2.0.2/PseudoTV.Live.Jellyfin-0.2.0.2.zip` |
| SHA-256 | `d0a23db46a86501fd064aabed9af1870112b2a63c12775ef141b5689976a3dd5` |
| Jellyfin MD5 | `e3e0ed6d5da300eda77100a22b084c64` |
| Catalogue manifest | `.artifacts/qualification/0.2.0.2/manifest.candidate.json`, with a loopback download URL |
| SBOM | CycloneDX 1.6 with archive member digests, in the package directory |

| Verification | Status and scope |
|---|---|
| Reproducible locked build | PASS. The local ZIP and hosted push/manual development ZIPs match byte for byte. |
| Unit tests | PASS. 52 tests, zero failures, zero skipped. 94.34% of unique executable Core lines and 98.55% for scheduling, rule models and source selection in the exact package checkout. A test-only follow-up passed 57 tests and reached 96.64% across Core. |
| Native authorization | PASS in the exact 0.2.0.2 hosted native run and local isolated policy matrix. Checked known resource IDs for anonymous, disabled, parental and restricted accounts. Revocation closed an active MPEG-TS response while another viewer continued. |
| HLS cache and authorization | PASS with the exact ZIP. First playlist in 6.72 seconds. A 38-second run peaked at 20 fragments and 3,481,498 bytes. The cache cleared after idle and access revocation. Anonymous viewers and another signed-in viewer could not read the playlist or fragments. Byte caps, active-reader leases, free-space checks and stale cleanup also passed unit tests. |
| Continuous decoded HLS | PASS for 85 seconds on 0.2.0.1. 93 fragments, 1.43-second maximum arrival gap, peak sampled cache 5,393,475 bytes. |
| Native Web artwork | PASS in stock Web Channels, Guide and upcoming Details, the isolated native artwork suite and physical Android channel artwork. Episode, series, native collection and eligible public playlist artwork passed API tests. Invalid or missing art and viewer, source and session changes passed targeted regressions. Recorded programme artwork remains NOT TESTED. |
| Individual administrator DVR | PASS in exact 0.2.0.2 hosted CI. Recorded 20.87 seconds of H.264/AAC in hosted CI and 19.53 seconds locally. Verified permissions for timers, active and completed media, play and download. Per-user, series and active DVR policy-revocation scenarios remain open. |
| Concurrent config and corrupt-state recovery | PASS in exact 0.2.0.2 hosted CI and the isolated local test. Two writers produced one success and one conflict. Corrupted primary state recovered from the previous complete revision. |
| Native catalogue | PASS. Installed the preserved 0.1.0.0 ZIP from the isolated catalogue, upgraded to the exact 0.2.0.2 ZIP, preserved lineup configuration and removed the plugin without losing its data or Jellyfin health. The fixture stages each manifest to control Jellyfin's automatic updater. |
| Stock Web | PASS with the exact ZIP for the dashboard, Autotune and unsaved previews, save, delete, native guide and playback past a programme boundary. The player reached 2 seconds of playback 10.24 seconds after tune. |
| Jellyfin Android 2.7.3 | PASS with the exact ZIP on a physical OnePlus 7 Pro. Native channel names and programme rows, channel artwork, playback across a programme boundary and switching to a second channel over USB loopback. Android programme poster display, audible A/V checks, and subtitles remain NOT TESTED. Other physical clients are NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |
| Worker recovery and fillers | PASS with the exact ZIP in controlled tests for a missing synthetic source, an isolated FFmpeg termination, and an on-air post-roll filler, including a strict one-minute audio decode. Long-run mixed HDR, subtitle and repeated mid-roll qualification remain open. |
| Native hardware | PASS with exact 0.2.0.2 on Intel VA-API and software fallback with an unavailable NVENC encoder. Other hardware remains NOT TESTED. |
| Hosted CI and development build | PASS with exact source. CI run `46962784589`, push package `46962784624` and manual package `46962821507`. |
| Read-only hosted release validation | PASS for package validation with draft publication skipped, run `46962819352`. The original release build used a version override that changed the core assembly. After the fix, read-only run `46964480867` matched the same-source hosted development package byte for byte. That follow-up source contains tooling and tests, and its ZIP differs from the tested ZIP only in assembly commit and debug metadata. See [automation](automation.md). |
| Hosted dependencies | PASS for the locked NuGet dependency audit. No applicable advisory reported. See [automation](automation.md). |
| Core performance | PASS for all 20 standard scenarios and the optional 250,000-item stress scenario. Native server and cache scaling beyond the controlled fixtures remain open. |
| Production | PASS. The original Jellyfin process on port 8096 remained active. Qualification used separate loopback instances and generated media. |
| Original MPEG-TS endurance | NOT TESTED for 24 hours. Stopped by owner request on the preserved exact 0.1.0.0 build. Current 24-hour gate deferred. |
| 0.2.0.2 HLS endurance | NOT TESTED for 24 hours. The exact-build decoded HLS run was stopped by owner request. Current 24-hour gate deferred. |
| Stable readiness | BLOCKED on remaining parity, DVR policy, instrumented playback, physical Android qualification and final security qualification. Stable publication and production installation require administrator approval. |

The complete source-based inventory and unresolved behaviors are in
[feature parity](feature-parity.md). Exact earlier package evidence is
retained in [0.1 qualification](qualification.md). See
[endurance qualification](endurance.md) for both stopped runs.

## Outstanding scope

The single-audience model requires every enabled account to be allowed
to see the source media. A viewer's entitlement change invalidates its
current session, and changes affecting the active shared source can
invalidate other viewers' access to it. Per-viewer station catalogs and
shared processing across viewers remain unqualified.

Catch-up/start-over, original-source stream copying, arbitrary station
overlays, complete Kodi rule and localization parity, recurring DVR
and per-user recordings remain open. The detailed [feature parity
matrix](feature-parity.md) identifies the applicable limitations and
their tests. Available samples establish transport and feature behavior
in controlled cases. Repeated sub-two-second tuning alignment, decoded
A/V synchronization, HDR and subtitle behavior, large-library runtime
scaling and remaining official Android checks are open.

Production installation and rollback will be prepared for approval
after isolation qualification. The tracked stable manifest contains no
release entries.

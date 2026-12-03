# 0.2.0.6 development qualification

Official Jellyfin Android and automated stock Jellyfin Web are required.
Other physical clients are outside required qualification scope. The
24-hour gate is **DEFERRED**. Both historical runs remain stopped.
Production changes and stable publication require the owner's approval.
[Endurance evidence](endurance.md)

| Build identity | Value |
|---|---|
| Source | `47b7aa911403f677c03fa01d7f5b7881d5331836` |
| Branch | `feature/release-qualification` |
| Target | Jellyfin 12.4.0, ABI 12.4.0.0, .NET 10, SDK 10.0.403 |
| Archive | `PseudoTV.Live.Jellyfin-0.2.0.6.zip` |
| SHA-256 | `b5666fad95c05372975aea42d537fcc97b16d65eafd4474e8190700c87e4516b` |
| Catalogue checksum | MD5 `0c63e96dbbc354531240c9ef7aa9bec3` |
| Rollback source | `7362acf412fd7706c2b3f892989f632d734e1b34`, local ref `checkpoint/validated-0.2.0.4` |

| Gate | Result |
|---|---|
| Build | PASS. Locked Release build with zero warnings and errors. The package inspector verified ABI assembly identity and framework. |
| Unit tests | PASS. All 115. Unique executable Core line coverage was 96.85%. |
| Hosted native integration | PASS. Indexed migration, guide and artwork revocation, isolated users, HLS segment authorization, timed captions, graphic upload limits and protected DVR authorization passed. The 38-second HLS retention probe peaked at 19 fragments and 3,309,650 bytes before cleanup. |
| Stock Jellyfin Web | PASS. The channel editor saved and reopened subtitle, graphic and export settings, and exercised the Kodi import preview, confirmation and rollback. HLS playback reached two decoded seconds in 11.59 seconds and passed a programme boundary. |
| Local software and Intel VA-API | PASS. Combined MPEG-TS and fragmented MP4 pixel tests decoded captions, mixed-codec programme boundaries, station numbers and RGBA graphics. The filler had no graphic. Native Intel VA-API and fallback from unavailable NVENC passed. |
| Recovery | PASS. The isolated missing media and killed FFmpeg cases kept the native stream valid. |
| Catalogue | PASS. Upgraded validated 0.2.0.4 to exact 0.2.0.6, preserved the full lineup, removed the plugin, and restored 0.2.0.4 from the saved package and two original lineup files. Candidate-only subtitle and graphic settings were discarded on rollback. |
| Reproducible build | PASS. Hosted push, manual and read-only release workflow ZIPs and CycloneDX SBOMs matched the exact local files byte for byte. |
| Dependency advisories | PASS for the locked dependency scan. |
| Physical Android authorization | PASS. The restricted profile showed no recordings. Revocation stopped worker and reader activity in 1.31 seconds. Previously received video advanced until 6.20 seconds. A new tune from the cached grid delivered no picture and started no worker. |
| Physical Android subtitles and graphics | PASS. Official Jellyfin Android 2.7.3 on the OnePlus 7 Pro displayed timed captions and the uploaded station graphic in native live playback and in protected DVR. The mirrored live capture contained 548 graphic-bearing programme frames and 236 bumper frames with no graphic. A caption visible at the 19.20-second programme marker was absent at the first bumper frame. [Live programme](screenshots/android-0.2.0.6-programme.png) · [Bumper](screenshots/android-0.2.0.6-filler.png) · [Protected recording](screenshots/android-0.2.0.6-protected-recording.png) |
| Physical Android secure screen wake | BLOCKED. The phone reached secure keyguard during actual playback. An owner unlock was requested. Post-unlock playback recovery was unavailable in this run. |
| Physical Android lifecycle | PASS. Stock Android displayed the native guide and original programme poster, rendered fullscreen in landscape, resumed from backgrounding in 2.06 seconds and recovered automatically 6.85 seconds after an 18-second loss of its test-only USB reverse. |
| Physical Android live timing | PASS for 9 of 9 tunes through movie, episode and filler sources. Source position error was 0.55 seconds median and 0.75 seconds maximum, separate from 6.48 seconds median live display delay. Maximum A/V cue skew was 136 ms across 103 matched markers. Maximum measured video gap across the five observed transitions was 69 ms. |
| Performance | PASS for all 20 scenarios and the 250,000-item stress case. At 100,000 items and 500 channels, initial generation took 346.3 ms and two-hour extension took 85.5 ms. All rows matched 0.2.0.4 guide size and programme counts. [Performance report](performance-report.md) |
| Short mixed HLS probe | PASS. The exact ZIP decoded for 135.7 seconds, consumed 145 fragments and recorded a maximum fragment arrival gap of 1.564 seconds. Cache peaked at 33 fragments and 5,361,596 bytes. Idle worker, reservation and cache cleanup passed. |
| 24-hour endurance | DEFERRED. No new long run is required by this qualification. |
| Other physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |

[Exact hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46998256914) ·
[Advisory audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46998256899) ·
[Manual build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46998256130) ·
[Read-only release validation](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46998260976)

## Readiness

This is a development qualification checkpoint. The secure post-unlock
device case remains open, and applicable differences are tracked in the
parity matrix. The stable catalogue and production installation were
left for explicit approval.

## Changes and limits

The native tuner remains in process with supervised FFmpeg. The plugin
burns one selected local text subtitle track over the channel graphic
and number badge before hardware upload. Captions retain their scheduled
source offsets and do not carry over into commercials. Graphics accept
bounded PNG, JPEG and WebP uploads, plus authorized Jellyfin artwork.
Kodi import resolves paths and identifiers through Jellyfin's authorized
index, previews conflicts, and supports revision-bound rollback.

The current Live TV route has no selectable subtitle rendition. DVB,
PGS and other bitmap captions remain unsupported. The two-second
extraction budget can skip captions in long or slow media. Kodi smart
playlist paths can map to existing Jellyfin objects. Arbitrary Kodi
query execution, add-on feeds and unindexed standalone asset paths
require manual conversion. [Subtitles](live-subtitles.md) ·
[Migration](migration.md) · [Feature parity](feature-parity.md)

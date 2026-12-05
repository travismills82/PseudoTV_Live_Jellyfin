# Development progress

The [0.2.0.21 public production preview](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases/tag/v0.2.0.21) targets Jellyfin 12.4.0 on .NET 10. See [catalogue installation](installation.md) and the [release notes](releases/0.2.0.21.md).

## Network-first Autotune

- PASS for the Release build and 170 unit tests. Autotune preview and apply
  prioritize verified TV networks, genres, playlists and directories when
  assigning new channel numbers, including when the automatic cap is reached.
- PASS on an isolated Jellyfin 12.4.0 instance. A newly indexed physical
  subfolder produced the same channel number in preview and scheduled refresh.
  The channel appeared in native Live TV and scheduled its two descendant
  movies. Existing channel IDs, numbers, logos and the airing slot were preserved.
- PASS for the 20-case synthetic scheduling run and the typed-affiliation
  benchmark. See [performance results](performance-report.md#network-first-autotune).
- PASS for the packaged source `4d0b489ea8f7878e9159752669b4684af7514ec3` in
  stock Jellyfin Web. The dashboard loaded the Directories category and native
  HLS playback continued across a scheduled boundary. Native stream ownership,
  active revocation and the standard authorization matrix also passed.
- PASS for loopback catalogue installation, upgrade from 0.2.0.20, removal
  and restoration of the pre-upgrade lineup during rollback.
- PASS for the dependency audit and byte-identical local and hosted ZIP and
  SBOM. ZIP SHA-256
  `2a11abe5554870a23f859666addf4a76b2e6371dc3fb4031ae17f8841ded0607`.
  [Hosted package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47567505930) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47567505913).
- PASS for the hosted build, unit and native integration suites. The
  manually triggered release workflow created the draft for the exact tested
  commit, and public ZIP, checksum and SBOM downloads matched the draft.
  [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47567505902) ·
  [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47568140345).
- PASS for clean installation from the public catalogue on isolated
  Jellyfin 12.4.0. Autotune, the native guide, MPEG-TS playback across
  programme boundaries and subsequent removal passed. Jellyfin's built-in
  Update Plugins task upgraded 0.2.0.20 and preserved the full saved
  configuration. 0.2.0.20 remains available for rollback.
- NOT TESTED in production or on a physical Android client for this checkpoint.

## HLS startup blue screen

- Production logs on 0.2.0.20 recorded the four-second HLS watchdog
  stopping a channel 6 encoder and substituting a station slate. Two
  later tunes on the same channel decoded real programme video in
  6.83 and 9.41 seconds, respectively.
- FAIL on the exact public 0.2.0.20 ZIP. An isolated station carrying
  valid video with delayed audio hit the same watchdog and decoded a
  solid slate.
- PASS on 0.2.0.21. The same isolated fixture decoded programme video in
  7.97 seconds. A new HLS encoder has ten seconds for its first packet
  before the four-second watchdog takes over. The regression runs in
  hosted native integration via `scripts/test-recovery.sh --hls-startup`.
- PASS on the packaged source `a0f4eadd6b8ee7f1e2f96d2a8a430b804dc4cda3`
  for 169 unit tests and both HLS regressions. The delayed-audio video
  decoded in 7.92 seconds. An injected stall after startup recovered on
  the original playlist in 4.79 seconds.
- PASS for a Jellyfin 12.4.0 Web playback transition and staged catalogue
  upgrade from 0.2.0.20, removal and rollback with lineup state preserved.
- PASS for the dependency audit and byte-identical local and hosted
  packages and SBOMs. ZIP SHA-256
  `b35b13a90e2f361fe9835522b57521b090a64c50ab0344696e22abccd826daa9`.
  [Hosted package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47564707950) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47564707932)
- PASS for hosted native integration, including the delayed-audio
  startup regression and in-progress encoder stall.
  [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47564707939)

## Public catalogue reset

- The new catalogue baseline builds the latest prior main commit with a
  version increment for existing installations. Tagged source
  `d11869264fb38f394d57faf30c0dd7dd0b8cf272`. Jellyfin ABI
  `12.4.0.0` and the permanent plugin GUID are retained.
- PASS for 169 unit tests, assembly identity, dependency audit and
  byte-identical local and hosted ZIPs and SBOMs. SHA-256
  `bf9db2dafd1e122db3cba56c58aff8ec592f7cce5f2858d800190654c6a2d3c8`.
  [Build and draft](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47558528235) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47558481721)
- PASS in isolated Jellyfin 12.4.0 for channel limits, native guide
  windows, artwork and authorized metadata, imports, Autotune,
  XMLTV exports and stock Web playback across a programme boundary.
  With 13 synthetic stations, a repeat native refresh took 11.64 seconds
  at seven days and 6.04 seconds at three days.
- PASS in a staged catalogue for upgrade from 0.2.0.19, plugin removal
  and rollback, with the saved channel definitions and settings preserved.
- PASS for all 20 synthetic benchmark scenarios. With 100,000 items and
  500 channels, initial scheduling took 396.5 ms and the two-hour
  extension took 118.0 ms.
- PASS for hosted build, unit tests and native integration.
  [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47558481678)
- PASS for the single-entry public catalogue, including clean
  installation, native guide, Web playback across a programme boundary,
  and removal with library data intact. Jellyfin's built-in updater
  upgraded 0.2.0.19 and preserved the four saved channel definitions
  and configuration. Installed assemblies matched the public ZIP.
- The public catalogue and GitHub Releases list each contain only
  0.2.0.20. The retired 0.2.0.15 and 0.2.0.19 release records were
  removed after verifying local backups of the historical assets,
  original release metadata and catalogue. Git source tags were preserved.
- Production installation and physical Android playback on this version
  are NOT TESTED. Production DVR and 24-hour endurance are DEFERRED.

## Automatic channel limit and native guide window

- PASS for the 0.2.0.19 Release build and 169 unit tests, including a
  fixture that reduces 412 automatic definitions to 300 active automatic
  channels and restores them. Hosted core line coverage was 97.29%.
  Source `a5b0ae2de960c38155bf95029b96a7ac793e372e`.
- PASS for the dependency audit. The hosted ZIP and CycloneDX SBOM match the
  local artifacts byte for byte. The ZIP SHA-256 is
  `05b5ece1c1717398e436ed68a5c604a7583bd08ae8886c493b2651b01bf0fd17`.
  [Hosted package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47555116648) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47555116642)
- PASS in isolated Jellyfin 12.4.0 for lower and higher limits, preserved
  identities, on-air programming and manual stations, rejection of a paused
  channel's playback URL, and native guide and XMLTV horizons. Stock
  Jellyfin Web passed the settings changes and decoded playback across a
  programme transition.
- PASS for isolated catalogue installation of 0.2.0.18, upgrade to
  0.2.0.19, removal and rollback. Both install and rollback preserved
  the saved lineup.
- PASS for hosted build, unit tests and native integration, including the
  automatic limit and guide regression. [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47555116634)
- PASS for the public prerelease ZIP, SHA-256, Jellyfin archive checksum
  and SBOM. The public files match the qualified local build and the
  release tag resolves to the tested source. [Draft-release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47556395183)
- PASS for a clean install from the public catalogue on isolated Jellyfin
  12.4.0, including Autotune, the native guide, stock Web playback across
  a programme boundary and plugin removal with Jellyfin libraries intact.
  The stock **Update Plugins** task also upgraded an existing 0.2.0.18
  fixture and preserved all four channel definitions and its settings.
  Both instances loaded assemblies matching the public ZIP.
- The 0.2.0.16 through 0.2.0.18 GitHub release ZIP URLs returned HTTP 404
  during this publication. The upgrade test started with the preserved
  0.2.0.18 installation.
- The native import defaults to three days. The 14-day PseudoTV schedule
  and XMLTV horizon are independently configurable. [Native guide measurements](performance-report.md#native-guide-refresh-window-02019)
- Production and physical Android runtime qualification for 0.2.0.19 are
  NOT TESTED. Production DVR and 24-hour endurance are DEFERRED.

## TheTVDB and IMDb preview

- PASS on a clean 0.2.0.18 Release build with 168 unit tests. Source
  `d5bc48936ef28217aef05f06a37cb12146f3708e` produced the verified ZIP
  SHA-256 `5056e9318eb55085369a683882972e3a9b847adc6f4715af8527742283e70af3`.
- PASS in simulated TheTVDB tests for login, exact movie and series ID
  lookups, conflicting networks, cached source attribution, credential
  privacy and revocation between requests. Live TheTVDB credentials were
  unavailable for an API qualification run.
- PASS in isolated Jellyfin 12.4.0 for both settings switches and their
  persistence after the page reload. The scheduled enrichment task used a
  synthetic IMDb JSON Lines fixture and added the matching title's verified
  studio and distributor credits. Disabling IMDb removed its evidence.
  Stock Jellyfin Web also passed native guide and HLS playback across a
  scheduled boundary.
- PASS for a staged catalogue install of 0.2.0.17, upgrade to 0.2.0.18,
  removal and rollback. The synthetic channel configuration was preserved.
- PASS for the hosted package and dependency audit. The unauthenticated
  public ZIP and CycloneDX SBOM matched the tested local artifacts byte for
  byte. Jellyfin catalogue MD5 `f793858d0a339b0a6660dd77b0e7246f`.
  [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47546873815) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47546873298)
- PASS for the stock **Update Plugins** task using the public catalogue.
  Isolated Jellyfin upgraded 0.2.0.17 to 0.2.0.18 and preserved all four
  channel configurations after restart. The guide and both new dashboard
  options loaded, and the installed assemblies matched the public ZIP.
  The published build also passed the scheduled IMDb enrichment and
  disablement test. [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47546873219)
- The licensed IMDb production export is NOT TESTED. See [provider setup](metadata-provider-configuration.md).

## HLS encoder stall recovery

Wholphin 1.1.2 on Fire TV reported HTTP 404 after about eight hours of
playback. The server recorded an HLS worker cancellation and closed its
tuner reservation eight seconds before the client error. The logs did not
capture the first cause of the gap in muxer output.

- FAIL on the exact 0.2.0.16 release. Pausing a synthetic programme encoder
  returned HTTP 404 on the same media playlist after 15.47 seconds.
- PASS on 0.2.0.17. The same fault caused the encoder to switch to a slate.
  The existing playlist advanced and delivered a decodable fragment in
  5.00 seconds. Viewer disconnect reclaimed the workers.
- PASS for HLS cache retention, access revocation, cross-user denial and
  idle cleanup. Native MPEG-TS also recovered from a missing source and a
  terminated encoder. Decoded MPEG-TS and fMP4 passed mixed-codec transitions.
- PASS for the local Release build and all 164 unit tests. The tested ZIP
  was built from `4e60daa6f27cae09bb49b4140776c0c5bbc7b886` and its
  SHA-256 is `c2beedb3cec516bbcb12422addcfa1a6b76d4841b7aa1df4f4681ec371fff982`.
- PASS for a staged catalogue install of 0.2.0.16, upgrade to 0.2.0.17,
  removal and rollback with the synthetic channel configuration preserved.
- PASS for the hosted package and dependency audit. The unauthenticated
  public ZIP and CycloneDX SBOM matched the tested local artifacts byte for
  byte. Jellyfin catalogue MD5 `78b234569ed2aa7259980d58f878c956`.
  [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47542875222) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47542876171)
- PASS for the stock **Update Plugins** task from the public catalogue.
  Isolated Jellyfin upgraded 0.2.0.16 to 0.2.0.17, preserved all four
  channel configurations after restart, and loaded assemblies matching
  the public ZIP. The installed package delivered a decodable HLS fragment
  from the original playlist in 5.05 seconds after the injected stall.
  [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47542876142)
- Physical Wholphin on Fire TV and the production upgrade are NOT TESTED
  for 0.2.0.17. The 24-hour qualification remains DEFERRED.

## Live TV viewer preferences preview

Version 0.2.0.16 uses Jellyfin's audio preference when tuning and adds an
opt-in lineup default for viewer subtitle preferences. Live audio still has
one output track and captions are rendered into the video. See [audio
setup](streaming.md#live-audio-language) and [live subtitles](live-subtitles.md).

- PASS for a native Jellyfin 12.4.0 guide query at two times three hours
  apart on 0.2.0.15. Each query returned the programme airing at the requested
  time. The TV application's visible time window is client-controlled. See
  [the Android TV and Fire TV workaround](troubleshooting.md).
- PASS for a clean Release build, 164 unit tests and package verification
  from exact 0.2.0.16 source `bca910cb2deae4f100c654f2045f328abe647c27`.
  ZIP SHA-256 `4ce8b16df7f9edac7d466ba84a2b938d7f15ffcfe199c145edf8bd465bb2bdbd`.
- PASS for native integration and stock Jellyfin Web dashboard, guide and
  HLS playback across a scheduled boundary on the exact package.
- PASS for concurrent Spanish MPEG-TS and English HLS tunes, the source
  default override, stream ownership and worker cleanup. Decoded audio
  measured the corresponding synthetic 880 Hz and 440 Hz tones.
- PASS for caption timing across a filler and HEVC transition, captioned HLS
  using viewer preferences, explicit channel Off, HLS revocation and worker
  cleanup. The test closes reservations using the viewer that opened them.
- PASS for native MPEG-TS ownership, active permission revocation and the
  Live TV and library authorization matrix. The guide was refreshed after
  restoring the normal smoke channel from the caption fixture.
- PASS for a staged catalogue install of 0.2.0.15, upgrade to 0.2.0.16,
  removal and rollback with the synthetic channel configuration preserved.
- PASS for the hosted dependency audit and repeatable ZIP and CycloneDX
  SBOM. The published prerelease assets downloaded anonymously and matched
  the qualified build. Jellyfin catalogue MD5
  `28ca4946101ae36bc7cdee7dc12279c0`.
  [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47465430587) ·
  [Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47465121464)
- PASS for hosted build, unit tests and the full native integration job.
  [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47465121453)
- PASS for stock Jellyfin's **Update Plugins** task using the actual public
  catalogue. The isolated 0.2.0.15 server installed and activated 0.2.0.16
  after restart. All four synthetic channel configurations were identical.
  The guide and administration page loaded and both DLLs matched the public
  release ZIP byte for byte. Native software playback decoded through
  multiple programme boundaries and released its workers after disconnect.
- NOT TESTED for this build in the official Jellyfin Android phone app.
  Android TV and Fire TV are NOT TESTED — OUTSIDE REQUIRED QUALIFICATION
  SCOPE. Tests were isolated from the production server.

## Historical development phases

The early development phases below record their historical test scopes.
Unless stated otherwise, they used isolated Jellyfin and synthetic media.

| Phase | Status and evidence |
|---|---|
| 1. Discovery, audit, licensing | PASS for current development target. The host, upstream commits, sources, assets and rights decisions are tracked in the host, upstream and licence documents. |
| 2. Repository, scaffold, native load | PASS for Release build and isolated plugin load. Permanent GUID d6e690ae-2c3b-44fb-b983-ef57483bfee0. |
| 3. Media discovery | PASS for a synthetic movie library and local media paths. Collections, playlists, TV and music libraries require runtime fixtures. |
| 4. Channel management and Autotune | PASS for revisioned API save, a manual channel and automatic generation from a three-item library. Stock Web create, save, preview and delete passed. Advanced and bulk workflows remain open. |
| 5. Scheduling | PASS for the current deterministic unit fixtures and contiguous schedule preview. Coverage and higher-scale persistence remain open. |
| 6. Native Live TV and guide | PASS for plugin-owned tuner/listings registration, native channel enumeration and redacted programme guide. Authorized programme details project at request time. A synthetic native DVR recording completed at 20.73 seconds. Native logos and programme artwork remain open. |
| 7–8. Streaming and transitions | PASS for two concurrent readers, native MPEG-TS, multiple 20-second programme boundaries, explicit H.264/HEVC fixture transitions, mid-file seek in the decoded FFmpeg fixture and reader cleanup. Stock Web HLS crossed a programme boundary. Measured end-to-end wall-clock alignment remains open. |
| 9–10. Rules and fillers | PASS for the covered core rule and filler timing cases. Native post-roll filler, missing-input slate and child-process recovery passed. Remaining upstream rule and filler differences are tracked separately. |
| 11. Acceleration | PASS for Intel VA-API native MPEG-TS and decoded fixture. A failing NVENC probe fell back to software on the Intel host. Other hardware implementations are NOT TESTED. |
| 12–13. Dashboard, import and parity | PASS for native embedded resource serving and Kodi migration dry-run through the isolated administrator API. Administrator XMLTV and M3U export passed over localhost. Additional legacy data sets and rule mappings remain open. |
| 14. Security | PASS for the isolated administrator/anonymous policy checks, native stream ownership, and rich guide revocation without refresh. Locked dependency audit reported no applicable advisories. Wider HLS, artwork and recording authorization remain open. |
| 15. Automated testing | PASS for 33 unit tests, isolated integration and native streaming. Unique covered core source lines reached 93.03%, including 98.33% across the scheduler, source index, calendar, pools, filters and rule models. |
| 16. Clients | PASS for stock Jellyfin Web dashboard and HLS playback through one scheduled boundary. PASS for physical Jellyfin Android 2.7.3 native channels, playback across a boundary and channel switching. Other physical clients are NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. Automated stock Web coverage remains required. |
| 17. Performance | PASS for the requested core load matrix and zero FFmpeg processes when idle or after controlled disconnect. Isolated server performance and viewer scaling remain open. |
| 18. Endurance | DEFERRED. The 8-second harness passed. A continuous MPEG-TS test of the development ZIP began at 13:18 CST on 2026-12-02 and was stopped at the owner's request. The 24-hour gate is deferred for the current qualification. |
| 19. Builds and distribution | PASS for byte-identical ZIP construction from two independent checkouts of the development source commit. PASS for a localhost catalogue install of 0.1.0.0, upgrade to 0.1.0.1 with preserved channel state, and removal with Jellyfin data intact. Repeated on the exact development ZIP. Hosted CI remains NOT TESTED. |
| 20. Release candidate | At the initial checkpoint, qualification for stable publication and production installation remained open. |

## Runtime evidence

The production Jellyfin public API identified version 12.4.0 running as the
native systemd service. The development server used the same executable with
its own configuration, cache, logs, plugins, user accounts, libraries and
database. Its only HTTP listener was 127.0.0.1:18096.

The native software capture yielded 44.70 seconds of video DTS and 44.67 seconds
of audio DTS across multiple programme changes. Maximum sampled gaps were
66.7 ms and 65.3 ms respectively. The local first-read latency for that run
was 0.55 seconds. The standalone six-second normalized fixture had a 33.3 ms
maximum video DTS gap and 40.0 ms audio DTS gap in both software and VA-API.

The station watermark development change passed 74 unit tests. Software
and Intel VA-API fixtures decoded the badge in MPEG-TS and fMP4 across four
segments, including a filler and a generated slate. The maximum DTS gaps
were 33.3 ms for video and 40.0 ms for audio in each encoder run. Disabled
watermark settings produced the original FFmpeg arguments. An isolated
native tune on port 18896 showed a blank sampled region with the setting
off and the expected bottom-left digits after enabling it through the
administrator configuration API. The stock Web dashboard saved and
reopened the selected settings. The fixtures qualified the watermark
development build. Android watermark presentation is NOT TESTED.

## Resume

1. Build and start the isolated instance using [development](development.md).
2. Run the integration and native streaming suite against the current build
   and rerun the relevant checks after changes to authorization or playout.
3. Complete official Android and automated stock Web coverage, plus security and DVR verification.
4. Bound native HLS cache growth, complete the remaining parity features and
   finish the current system tests before requesting review.

## Endurance handoff

Both long development runs were stopped at the owner's request. Their exact
packages, worktree state and partial evidence are preserved. The owner has
deferred 24-hour runs during the current qualification. See [endurance](endurance.md).

## Qualification branch

See the [0.2 development qualification](qualification-0.2.md) for package
identity and validation. Work for this development checkpoint is on
`feature/release-qualification` in a separate worktree. The isolated
Jellyfin service used port 18196. Dedicated artwork, catalogue and
security fixtures used independent localhost listeners and state.
The original 18096 endurance instance retains its exact 0.1.0.0
plugin and configuration. Port 18496 retains the exact 0.2.0.2 HLS test instance. Both readers and their FFmpeg workers exited. Keep the saved evidence available. See [endurance qualification](endurance.md).

| Work area | Status and evidence |
|---|---|
| Rollback checkpoint | PASS. Recomputed the historical ZIP SHA-256 and verified that later development commits through `fd04c5a` contain no packaged source changes. |
| Native artwork | PASS for Web Channels, Guide and upcoming programme Details and native API authorization. Changed, corrupt and deleted source images were exercised. See [artwork](artwork.md). |
| Bounded HLS | PASS for rolling-cache API and ownership test. The 38-second trace peaked at 3,311,815 bytes and 19 segments, then returned to zero after revocation or idle expiry. Recheck the exact package and longer playback. |
| Scheduling and Autotune | PASS for focused deterministic core regressions. Mixed channel sources and genre weighting are tracked in [feature parity](feature-parity.md). |
| Performance | PASS for the 20-scenario scheduler matrix and 250,000-item core stress fixture, with the server's 500-channel validation limit kept in place. See [measurements](performance-report.md). |
| Hosted Actions | PASS for hosted CI, development package, manual build, dependency audit and package-only release validation of the named tooling commits. Refer to [automation](automation.md) for exact builds and reproducibility. |
| Full release qualification | BLOCKED pending exhaustive security and DVR verification, instrumented Android playback, the current candidate catalogue and rollback tests, and remaining parity work. |

## 0.2.0.3 Android checkpoint

The qualification branch now includes native Series Marathon and Recent
First settings, current-policy DVR guards, and an instrumented Android
timing matrix. The exact 0.2.0.3 package and its hosted artefacts match.

- PASS for 30 host-native MPEG-TS tuning attempts and targeted
  programme transitions, plus 30 physical Android HLS tunes.
- PASS for native DVR authorization, stock Web, hosted package
  validation, catalogue upgrade from 0.2.0.2 and rollback.
- PASS for scheduling benchmarks and bounded HLS cleanup.
- PASS for physical Android logos, programme details, landscape, app resume
  and automatic reconnection after an isolated 18-second transport loss.
- FAIL for playback of an authorized protected MPEG-TS recording in the
  stock Android player. Static recorded bytes and protected access passed
  isolated server tests.
- The owner deferred 24-hour runs. Physical Jellyfin Android remains
  required, and other clients are NOT TESTED — OUTSIDE REQUIRED
  QUALIFICATION SCOPE.

See [the exact 0.2.0.3 qualification record](qualification-0.2.0.3.md).

## 0.2.0.4 development checkpoint

This candidate ports the served playlist and XMLTV rules, adds an
optional channel-number watermark, and allows authorized static native
DVR when a client advertises the equivalent MPEG-TS container spelling.
It retains the packaged 0.2.0.3 Android baseline and 0.2.0.2 rollback ZIP.

The development ZIP and CycloneDX inventory match the hosted push,
manual build and read-only release artifacts. All 81 unit tests passed.
The exact candidate passed hosted native integration, Web playback,
catalogue upgrade and rollback, 30 instrumented host tunes, and the
scheduler benchmark matrix. A subsequent physical retest passed 30
live tunes, protected recording playback and seek, network recovery,
and revocation. See [the exact candidate record](qualification-0.2.0.4.md).

## 0.2.0.6 development checkpoint

The pinned native tuner and protected HLS paths now render optional text
captions and graphic station branding. Kodi migration previews conflicts,
maps authorized indexed sources and persists rollback. Follow-up fixes
put captions above graphics, reclaim render files after interrupted
server runs, and restore the accessible subtitle selector in Web.

The exact candidate passed 115 unit tests, hosted native integration,
reproducible builds, catalogue upgrade and rollback from 0.2.0.4,
Web, runtime software and Intel VA-API tests, and the scheduler matrix.
Stock Android passed nine measured live tunes, displayed captions
and graphics in live programmes and protected DVR, resumed after
backgrounding and network loss, and rejected revoked viewing. Check
the [exact qualification report](qualification-0.2.0.6.md) for the
remaining device or parity limits. The 24-hour gate is DEFERRED.

## 0.2.0.12 development and production checkpoint

The production deployment started from the verified 0.2.0.6 ZIP, then
qualified a metadata authorization repair, updated Autotune defaults,
and improved the stock Web dashboard. Channel branding now uses
named badges for broad stations and source artwork for dedicated
sources. The production lineup reached 153 channels through staged
guide refreshes, with 150 automatic and three manual stations.

See the [production qualification report](production-qualification.md)
for exact package hashes, platform evidence, performance and rollback.
Production DVR remains blocked by the dedicated recording-library access
requirement. The long-duration gate remains DEFERRED.

## Incremental Autotune development checkpoint

Version 0.2.0.13 at `b509527f50b8073bdf02ca4aff73f610bad0bfe5` passed
123 unit tests, isolated incremental additions with preserved manual
settings, stock guide refresh, native streaming, HLS retention, DVR
authorization, storage recovery, and stock Jellyfin Web playback.
[Hosted build and native CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47014606664) passed.
The exact development ZIP SHA-256 is
`d3cfab8e6c1c6f9e239a9413a1d0b739633c3b55122d1776d8bb4b7d083fb60a`.
This is an isolated development checkpoint. Production stayed on 0.2.0.12.

## Network classification qualification

A read-only production audit counted 1,489 movies, 367 series and 33,134
episodes. Almost every movie and series had a known provider ID. Explicit
original outlet and distributor tags were absent. The native scheduled
metadata task, plugin-owned evidence cache, typed Autotune and dashboard
preview extend the existing architecture. Review provider limitations in
[network classification](network-classification.md) and the authorized
lineup in the [production channel record](production-channel-lineup.md).
Other physical clients remain outside the required scope. DVR and
long-duration endurance remain deferred at the owner's direction.

0.2.0.14 was qualified and installed in production. The
[exact version report](qualification-0.2.0.14.md) and
[production qualification](production-qualification.md) specify the
tested binary, hosted reproducibility, provider evidence and open
coverage. Owner-approved production use and public stable publication
are separate gates. The development branch also contains the subsequent
0.2.0.15 provider-cache privacy and fallback-diagnostics repair, which
passed targeted isolated checks.

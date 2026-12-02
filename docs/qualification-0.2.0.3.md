# 0.2.0.3 development qualification

The checkpoint covers the official Jellyfin Android app and automated stock
Jellyfin Web. Android TV, iOS, Roku, Jellyfin Media Player, smart TVs and
third-party clients are **NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE**.
The owner deferred 24-hour runs. The original tests were stopped and their
partial data remains separate. See [endurance](endurance.md).

| Identity | Value |
|---|---|
| Source | `2eb85cd09fff360ccb8855663672491d90d84a40` |
| Development branch | `feature/release-qualification` |
| Plug-in and target | `0.2.0.3`, Jellyfin 12.4.0, ABI 12.4.0.0, .NET 10 |
| ZIP SHA-256 | `da7385d81b9aa16d200c3555f428311bf0fd815e384ee44db4dfb5e52e69edf9` |
| Jellyfin manifest MD5 | `988fc7395341992deca07975034a26c5` |
| Local artifacts | `.artifacts/qualification/0.2.0.3/` under the qualification worktree |
| Preserved previous ZIP | 0.2.0.2, `d0a23db46a86501fd064aabed9af1870112b2a63c12775ef141b5689976a3dd5`, source tracked by `checkpoint/validated-0.2.0.2` |

| Gate | Result |
|---|---|
| Reproducible build | PASS. Both hosted development builds, the package from the read-only release workflow and the local ZIP and CycloneDX SBOM match byte for byte. |
| Automated tests | PASS. 66 unit tests, 96.75% of unique executable Core lines and 98.63% in the scheduling and rules scope on the exact source. |
| Hosted Actions | PASS. Native and unit CI, dependency advisory scan, push build, manual build, and read-only release packaging. GitHub skipped draft creation. |
| Isolated catalogue | PASS. Installed 0.2.0.2, upgraded to exact 0.2.0.3, compared the full configuration, removed the plugin and restored both saved lineup files for rollback. The earlier package loaded from the catalogue and it read the saved pre-upgrade state. Jellyfin retained the plugin data after removal. |
| Stock Web | PASS. Dashboard, manual and Autotune previews, saves, deletion, native guide, artwork, and HLS playback across a boundary. Web reached two seconds of decoded playback in 11.30 seconds. |
| New upstream rule support | PASS for unit and native HTTP migration preview with rules 703 and 704. The catalogue rollback fixture also persisted candidate-only settings before restoring the old state. See [feature parity](feature-parity.md). |
| Recording authorization | PASS for current administrator-only control of protected DVR media. Isolated tests exercised creator and delegated roles, restricted sources, pre-start and active recorder revocation, live view concurrency, completed-recording reads, cancellation and deletion, and current viewer access checks. The stock native timer-to-tuner integration lacks creator identity; per-user ownership and recurring PseudoTV timers remain unsupported. See [security](security.md). |
| Physical Android tuning | PASS for 30 of 30 tunes across three channels with decoded picture and audio. Position error was 0.66 seconds median, 1.96 p95 and 2.18 maximum. First picture was 7.10 seconds median and the median live-display delay was 6.48 seconds. Source transitions and A/V marker timings are in [playback accuracy](playback-accuracy.md). |
| Physical Android guide and artwork | PASS. The guide showed three numbered channels with distinct logos. The app rendered a current programme poster, programme times and the synthetic title and description. The channel detail listed upcoming movies and episodes. [Channels](screenshots/jellyfin-android-0.2.0.3-channels.png) · [Programme details](screenshots/jellyfin-android-0.2.0.3-programme.png) |
| Physical Android session recovery | PASS. Playback advanced for 123.94 seconds with 25 marker samples. Landscape fullscreen displayed. Playback resumed in 1.89 seconds after backgrounding and recovered without manual retuning 6.87 seconds after an 18-second loss of the isolated USB transport. |
| Physical Android lock and unlock | BLOCKED. Playback was verified before screen sleep. Android required the owner to unlock the device on wake. Post-unlock recovery remains unmeasured. |
| Physical Android access control | PASS. The library-restricted account saw an empty recordings list. During live playback, revoking its Live TV permission stopped the worker and readers in 1.37 seconds. Downloaded buffer continued briefly, with the last advancing frame observed 6.45 seconds after revocation. A later tap from the cached channel grid produced no picture and opened no producer. |
| Physical Android recorded playback | FAIL. The stock integrated player listed the administrator's recording and metadata but remained at 0:00 during two attempts. Native static recording delivery passed on the server. The recording protection retains a closed default for stock HLS and transcoder routes. |
| Live subtitles | NOT TESTED on Android. The current live stream profile forwards video and audio and drops source subtitle tracks. |
| Host playback accuracy | PASS. 30 instrumented native MPEG-TS tuning attempts had 56.5 ms median, 96.0 ms p95 and 179.6 ms maximum absolute positioning error. The largest measured A/V marker skew was 66.7 ms. See [playback accuracy](playback-accuracy.md). |
| Native hardware | PASS. The exact package delivered MPEG-TS with Intel VA-API. Requesting unavailable NVENC exercised the software fallback. This verifies encoder selection and transport on the controlled host. |
| Bounded HLS | PASS in exact hosted integration. First playlist in 5.79 seconds. After 38 seconds the cache peaked at 19 fragments and 3,308,170 bytes and cleared after revocation or inactivity. |
| 24-hour endurance | NOT TESTED. Deferred by the owner for current qualification. Neither preserved historical run reached 24 hours. |
| Production | PASS for the read-only health check. Jellyfin remained active. Isolated software and device tests used generated media. The stable catalogue remains empty. |

[Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46969352720) ·
[Dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46969352832) ·
[Manual development build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46969352386) ·
[Read-only release build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46969358317)

## Release status

Stable release is blocked by protected recording playback in the stock
Android app and remaining applicable parity. The owner must approve
publication and production installation after qualification.
[Feature parity](feature-parity.md) tracks watermarks, export customization,
legacy migration and other outstanding behavior. Post-checkpoint changes
to the test harness added three mid-roll scheduling assertions. All 69
tests passed on that follow-up code. The exact package retains its
66-test result.

# 0.2.0.4 development qualification

The official Jellyfin Android app remains the required physical client.
Automated stock Jellyfin Web remains in scope. The owner deferred 24-hour
runs for the current qualification. The stopped historical tests retain
their separate partial evidence. See [endurance](endurance.md).

| Identity | Value |
|---|---|
| Source | `7362acf412fd7706c2b3f892989f632d734e1b34` |
| Branch | `feature/release-qualification` |
| Plugin, server and ABI | 0.2.0.4, Jellyfin 12.4.0, ABI 12.4.0.0 |
| Runtime and SDK | .NET 10, SDK 10.0.403 |
| ZIP | `.artifacts/qualification/0.2.0.4/PseudoTV.Live.Jellyfin-0.2.0.4.zip` |
| SHA-256 | `3a5dc7a87281ea79fd87866707821ec2261d580700bb3f8c396cf7cc2458d9aa` |
| Jellyfin manifest MD5 | `59c7b12f31f11cd1d55d7d80828f22c0` |
| Previous checkpoint | [Exact 0.2.0.3 qualification](qualification-0.2.0.3.md) and `checkpoint/validated-0.2.0.3` |

| Gate | Result |
|---|---|
| Locked Release build and metadata | PASS. Zero compiler warnings and errors. The package inspector verified framework and assembly version. |
| Unit tests | PASS. 81 tests, with 97.04% coverage of unique executable Core lines. |
| Development and release reproduction | PASS. The hosted push build, manual build and read-only release workflow each produced a ZIP and CycloneDX inventory identical to the local files. No draft was created. |
| Dependencies | PASS. GitHub's advisory workflow completed successfully using the locked dependency set. |
| Native installation, upgrade and rollback | PASS. Installed 0.2.0.2 from a loopback catalogue, upgraded to exact 0.2.0.4, preserved the previous configuration, removed the plugin and restored both lineup files. After reinstalling 0.2.0.2 the complete prior configuration was present and a candidate-only name and enabled watermark were discarded. |
| Stock Web | PASS. Native guide and HLS crossed a programme boundary. The client reached two decoded seconds in 10.91 seconds. The dashboard exercised Autotune, preview, watermark and export-rule round-trips, save and deletion. |
| Exact authenticated guide exports | PASS. M3U and XMLTV dropped the same group, preserved stable native channel identities, obeyed metadata redaction and applied export numbering and labels. |
| Production health | PASS for the read-only health check. The production service remained active. All candidate runtime tests used isolated servers and generated media. |
| Instrumented host tuning | PASS. 30 native MPEG-TS tunes and three targeted programme transitions. Absolute position error was 68.4 ms median, 145.3 ms p95 and 631.4 ms maximum. Maximum measured A/V cue skew was 65.5 ms. [Playback accuracy](playback-accuracy.md) |
| Intel VA-API and software fallback | PASS. The exact package delivered native MPEG-TS using VA-API and returned to software when the selected NVENC encoder was unavailable. |
| Physical Android protected DVR | PASS. Official Jellyfin Android 2.7.3 on the OnePlus 7 Pro played the protected recording on the exact package. The app presented 503 source-marked video frames and 20 audible tones on the short recording, with 86 ms maximum skew across 17 matched cues. A separate 74.5-second native recording showed paused playback, seek to the 40.8-second source marker and resumed advancing video. The paused on-screen controls obscured automated barcode reads. Screenshots show the paused and sought positions, and barcode extraction resumed when controls hid. [Recorded seek](screenshots/jellyfin-android-0.2.0.4-dvr-seek.png) |
| Physical Android live playout | PASS for picture and audio in 30 of 30 tunes. The OnePlus showed channels, native guide, distinct programme artwork, live tuning and movie, episode and bumper transitions. It played fullscreen in landscape and resumed after backgrounding and a USB transport interruption. [Programme poster](screenshots/android-0.2.0.4-poster.png) |
| Android positioning under load | Positioning target missed in the loaded-host run. Tap-to-source error was 2.02 seconds median and 3.15 seconds p95. The host clock capture uncertainty was 0.94 seconds median and 1.56 p95. Playback started on every tune. The host MPEG-TS probe independently met the source position target. |
| Physical Android secure screen wake | BLOCKED. Native playback was verified before screen sleep in the prior attempt. The owner unlock and recovery afterward were unobserved. |
| Physical Android authorization | PASS. A restricted viewer saw an empty Recordings screen. Revoking Live TV access stopped all workers in 0.21 seconds. The last advancing device sample was at 6.26 seconds while downloaded data drained. Retuning produced neither video nor a new worker. |
| Hosted native integration and security | PASS. Exact package source passed mixed programme transitions, ownership and active revocation, restricted guide and stream access, concurrent writes and recovery from a corrupted primary lineup. |
| Native artwork | PASS. Hosted native checks verified logos, programme posters and backdrops, generated PNG, scoped browser images, artwork updates and immediate revocation. The earlier exact 0.2.0.3 handset displayed logos and a poster. |
| Bounded HLS | PASS. Hosted 38-second rolling playback peaked at 20 retained fragments and 3,459,192 bytes. The first playlist arrived in 5.84 seconds. Owner, anonymous and revoked requests were checked and cache cleanup passed. |
| Protected DVR negotiation and authorization | PASS in the exact hosted integration. Jellyfin recorded 20.80 seconds of H.264/AAC. The Android device profile negotiated authorized static MPEG-TS ranges. Incompatible and unauthorized requests were rejected. The native suite exercised timer management, revocation before and during a recording, protected static playback, download and deletion. |
| Upstream rules | PASS on the isolated feature branches for authenticated export group exclusions, sequential M3U numbering and channel labels, and optional generated watermarks. Native guide identity and permission boundaries remained in force. |
| Performance | PASS for all 20 scenarios and the 250,000-item stress case. Repeated 100,000-item, 500-channel medians were 478.3 ms initial and 125.7 ms for a two-hour extension. Guide counts and byte lengths matched 0.2.0.3. The [performance report](performance-report.md) records the first-run variance and comparison. |
| 24-hour endurance | DEFERRED. Both historical runs remain stopped. |
| Other physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |

[Exact hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976750661) ·
[Advisory audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976750729) ·
[Push package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976750911) ·
[Manual package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976751994) ·
[Read-only release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976760427)

This development checkpoint preserves the earlier device and server evidence. Stable release still
requires exact current candidate Android qualification and completion of
[applicable upstream behavior](feature-parity.md).
The development package and manifest remain staged for internal
qualification. The owner must approve production changes and stable
publication.

## Android DVR retest

Use the official Jellyfin Android app against the isolated synthetic
fixture over its USB test connection. Sign in with the fixture
administrator. Verify the installed DLL hashes against the ZIP before
testing. The Android recording fixture prepares one individually scheduled
native recording inside the test server's dedicated recording library.

```bash
python3 tests/PseudoTV.IntegrationTests/android_dvr_setup.py \
  "$PWD/.test-server" "$PSEUDOTV_TEST_PORT" "$PWD/.artifacts/android-dvr-before.json"
```

Open Live TV, then Recordings. Play the latest fixture recording in the
stock integrated player. Record its first advancing source marker and
confirm the stream has audio. Also verify a restricted test account
cannot see or open the recording. Restore the isolated settings by rerunning
the fixture command with `--restore`. Complete the screen lock and wake
case with the device owner available to unlock the handset.

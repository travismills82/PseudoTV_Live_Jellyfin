# Production-preview qualification for 0.2.0.15

The first public production preview targets Jellyfin **12.4.0**, ABI
**12.4.0.0**, and the Jellyfin server's **.NET 10** runtime.

| Release identity | Value |
| --- | --- |
| Exact executable source | `a1b0c7721dd613e34dfec1bd578752e104a8fa2c` |
| Plugin package | `PseudoTV.Live.Jellyfin-0.2.0.15.zip` |
| ZIP SHA-256 | `ae5a0b8b7de4369eba7b7d7b16a3263f6f1d7fd9060b7f09dc10b31059c591a1` |
| Jellyfin catalogue MD5 | `87f5112ef7e5944fd582a4d8bef877e8` |
| CycloneDX SBOM SHA-256 | `bd079dd7ecf7cf77918432fbe8d3162241a102ed72523e8e4daa42065175b54e` |

A clean local Release build with `CI=true` produced a ZIP and CycloneDX
SBOM that matched the manually triggered GitHub artifact byte for byte.
The isolated Jellyfin runtime and catalogue tests used those verified
executable bytes. [GitHub package workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47019973033)

## Isolated verification

| Gate | Result |
| --- | --- |
| SDK, dependency lock, and ABI | **PASS** Zero build warnings or errors. Package assembly identity, framework, and version matched the advertised target. |
| Unit coverage | **PASS** 164 passed, 0 failed, 0 skipped. Core line coverage was 97.28% and core branch coverage was 89.65%. |
| Library, schedule, and guide | **PASS** Native plugin loading, synthetic library, automatic discovery, bounded Autotune growth, protected programmes, stable channel identities and logos, schedule preview, and authorized native guide publication. |
| Networks and migration | **PASS** Distinct movie and TV roles, canonical aliases, read-only previews, administrator correction, scoped Kodi path mapping, revision-bound import, and rollback. |
| Cache privacy | **PASS** The TVmaze and Wikidata provider caches opened with owner-only permissions on Linux. Existing `0644` fixtures changed to `0600` on server startup with contents byte-identical. |
| Stock Jellyfin Web | **PASS** Desktop and mobile-width layouts, settings validation, network configuration, artwork, Autotune, guide, and HLS playback across a programme boundary. |
| Native streaming | **PASS** H.264, HEVC, filler, slate, graphic overlays, and live text captions. A native transport sample decoded for 44.33 s on video and 44.31 s on audio and delivered initial bytes in 0.30 s on the local synthetic fixture. |
| Live text subtitle burn-in | **PASS** Exact release runtime respected timing and language preference, cleared captions at filler boundaries, survived mixed-codec transition, excluded symbolic-link caption sources, and revoked access to caption-bearing HLS resources. |
| Mid-roll timing | **PASS** Isolated playback decoded the feature at 55.3 s, switched to filler at 0.0 s and resumed the same feature at 60.000 s. |
| Hardware and fallback | **PASS** Intel VA-API selected and played MPEG-TS. An unavailable NVENC request used software and retained the `Software fallback` diagnostic through the qualified playback sample. |
| Authorization and HLS | **PASS** User-bound stream ownership, active revocation, authorized native artwork, concurrent reads, and administrator, disabled-account, anonymous, Live TV, and library policies. The rolling HLS sample retained 20 segments, peaked at 3,454,240 bytes, and cleaned up after disconnect and revocation. |
| DVR and configuration recovery | **PASS** Jellyfin recorded a 20.70-second synthetic H.264/AAC programme. Isolated tests covered scheduled and completed recording permissions, Android container selection, authorized byte ranges, simultaneous viewing, access revocation, concurrent configuration writes and recovery from a corrupt primary lineup. |
| Failure recovery | **PASS** Isolated playout used the station slate for a missing source, and the viewer stayed connected after a supervised FFmpeg worker was stopped. |
| Versioned catalogue | **PASS** Clean 0.2.0.14 catalogue installation and exact 0.2.0.15 upgrade preserved channel configuration. Removal left Jellyfin healthy with the lineup on disk, and rollback restored the saved 0.2.0.14 lineup. The fixture suspended the Jellyfin startup updater while making deliberate catalogue install requests to avoid simultaneous archive extraction, then restored its task schedule. |

## Synthetic performance

The synthetic benchmark covered all 20 combinations of 1,000–100,000
library items and 10–500 channels. The 100,000-item, 500-channel run
scheduled 151,785 entries after extension. Initial generation took
306.5 ms and a two-hour extension took 102.0 ms. In a separate run using
typed affiliation fixtures, initial generation took 989.9 ms and
extension took 360.6 ms for 151,633 entries. These timings measure
schedule construction in memory. Production guide timings include
additional library and Jellyfin guide work.

## Hosted verification

- **PASS** Exact-source locked build and dependency security audit. [Build workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47021343454) · [Dependency security](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47021343508)
- **PASS** Exact-source hosted build, automated tests, and native integration. [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47021343531)

## Qualification scope

- **DEFERRED** The 24-hour endurance run and production DVR qualification. Isolated DVR exercises the recording authorization and storage policy. Production recording requires a restricted recording library.
- **NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE** Android TV, iOS, Roku, Jellyfin Media Player, smart TVs, and other third-party clients.

## Production and publication scope

- **DEFERRED** The 0.2.0.15 production upgrade and physical Android
  retest. The owner authorized publication using the existing isolated
  and hosted qualification. The production 0.2.0.14 deployment and
  its 253-channel lineup remain operational. Previous physical Android
  results apply to [the version tested](qualification-0.2.0.14.md).
- **PASS** The manual release workflow prepared the exact 0.2.0.15
  archive, both checksums, and its CycloneDX SBOM. Each matched the
  qualified release artifacts byte for byte.
  [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47022474020)

## Public catalogue verification

- **PASS** An anonymous download of the public prerelease ZIP matched
  both the qualified SHA-256 and the Jellyfin MD5. The published
  CycloneDX SBOM matched the qualified SBOM.
- **PASS** A clean, unprivileged Jellyfin 12.4.0 instance discovered
  0.2.0.15 from the public repository, installed the prerelease
  through its catalogue, restarted and served the administration
  page. The installed plugin DLLs matched the downloaded archive
  byte for byte.
- **PASS** Autotune generated fixture channels, stock Jellyfin Web
  rendered the dashboard and network settings, and the native guide
  populated. The synthetic MPEG-TS test decoded 44.50 seconds of
  video and 44.46 seconds of audio across programme boundaries.
  Concurrent viewing, access enforcement and stream cleanup passed.
- **PASS** Catalogue removal and restart preserved the plugin state.
  The isolated instance was stopped after testing.

[Public release](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases/tag/v0.2.0.15) · [Public Jellyfin repository manifest](https://raw.githubusercontent.com/travismills82/PseudoTV_Live_Jellyfin/main/manifest.json)

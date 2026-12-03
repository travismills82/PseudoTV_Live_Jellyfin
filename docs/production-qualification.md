# Production qualification

The owner authorized installation, a maintenance restart, a limited
real-library lineup and playback checks. The development ZIP is preserved
with its SBOM and isolated qualification record. Stable publication
requires separate approval. [0.2.0.6 isolated baseline](qualification-0.2.0.6.md)

| Check | Result |
|---|---|
| 0.2.0.6 identity, ABI, installation and server health | PASS. Manual native installation from the exact verified ZIP on Jellyfin 12.4.0, ABI 12.4.0.0 and .NET 10. Authenticated plug-in and library checks confirmed recovery. |
| Backup and supported database recovery | PASS. A private stopped-service snapshot contains the server configuration, application data, plug-ins and service definitions. The automated inventory read all bytes for 319,543 entries, including directory and symlink records. The copied SQLite database passed `quick_check`. |
| Plugin-only rollback | PASS in a fixture with an unrelated plugin. The first production health gate failed because the validation and quarantine scripts expected different GUID representations from the service. The corrected checks restored the service. No database restore was needed. |
| Service stop behavior | FAIL on the first shutdown. The existing systemd unit timed out and terminated the old Jellyfin process. Jellyfin's database copy verified, and the subsequent shutdown and start succeeded. |
| Existing functionality | PASS for authentication, all twelve existing plug-ins and unchanged catalogue counts. Authenticated movie, episode and song reads returned HTTP 206 with unchanged recorded watch and resume state for those items. |
| Native channel discovery and schedule | PASS. Published 30 channels numbered 1–30, including four music channels. The original 26 channel IDs were preserved through renumbering. |
| 0.2.0.6 native programme details and artwork | FAIL on this account configuration. The plugin hid all rich details when any account used a library allowlist, including accounts allowed to see every broadcast library. A separate candidate exercises an allowance for fully covered folder allowlists. |
| Native MPEG-TS and HLS | PASS for the decoded production probes. HLS playlists, initialization and media fragments returned HTTP 401 when credentials were removed. |
| Official Android, 0.2.0.6 | PASS for sign-in state, native Live TV discovery, visible production playback and secure screen wake. After the owner unlocked the handset, the player's position advanced 5 seconds over a 5-second observation. |
| Production DVR | BLOCKED. An existing standard account can access newly added libraries. The protected recorder requires a dedicated library with no standard account access. Production recording stayed disabled. |
| Fault injection | NOT TESTED in production. The isolated 0.2.0.6 evidence covers missing sources, FFmpeg failure and encoder fallback. |
| 24-hour endurance | DEFERRED. Historical runs remained stopped. |

The backup and streaming evidence contain private operational data.
The public repository tracks the verified scope and measurement summary.
[Installation](production-installation.md) · [Rollback](production-rollback.md)
· [Performance](production-performance.md) · [Channel lineup](production-channel-lineup.md)

## 0.2.0.10 production follow-up

Source `6b69c9821881a73a23b5446c8a7b4fafde6a3d5f`. The installed
development ZIP had SHA-256
`93158b881647179f7b3d487935a0562cebf57f9c55c93a1e882c5f8d6fbfe3f6`.
A stopped-service upgrade snapshot captured the previous version,
plugin state and native Live TV configuration. PASS for exact assembly
read-back, preserved lineup and settings, and all existing Jellyfin plugins.

- PASS for native metadata and artwork after the production guide repair.
  The API returned 30 named stations, 30 channel images and 60 programme
  images across the current and next slots on each station. Authenticated
  movie, TV and music artwork requests succeeded. Anonymous requests failed.
- PASS in stock Chrome on production. All Television rendered 46 titled
  programmes in the checked guide window. The movie and music samples
  rendered 16 and 360 titled programmes respectively. The settings page
  reported start 1, maximum 150 and automatic additions enabled. A warm
  page loaded successfully after the initial cold-index run exceeded the
  original 15-second test wait.
- PASS for physical Android production programme details and moving live
  playback. The secure screen-wake test is separately recorded on 0.2.0.6.
- PASS for exact-archive local 116-unit regression tests, scoped artwork
  revocation, native request authorization, and stock Web layout and playback.
- PASS for hosted build, manual build and dependency advisory scan. A local
  `CI=true` rebuild matched the hosted ZIP and SBOM byte-for-byte. The
  installed ZIP came from the default local build, which has a different
  DLL build-path mapping. The hosted/CI-mode SHA-256 is
  `c45aecf97eb678f0d524340e25ee7c12619d68b1f9896540af424c18b1bbeec4`.
  The installed artifact is tracked independently.
- The isolated VA-API driver test passed. The forced NVENC fallback
  diagnostic assertion failed on this checkpoint. Normal software playback
  passed Web tests. The earlier 0.2.0.6 fallback PASS remains version-scoped.
- BLOCKED for production DVR by the existing account access described above.

## 0.2.0.12 production checkpoint

| Field | Result |
|---|---|
| Exact source | `a848c24a35a767b29c7d7c7cffb18dd0a39a804b` |
| SHA-256 | `07126b2fa938917fd0452f8cb734271bb26dfbe23832d512365bce38be0b3bf8` |
| Catalogue checksum | MD5 `91848ff1c70410c4434e97b0d36f1b2f` |
| Installation and health | PASS. Existing settings and 153 schedules preserved. Installed DLLs matched the verified archive. Jellyfin 12.4.0 reported Healthy. |
| Archive reproducibility | PASS. The CI-mode local ZIP and CycloneDX SBOM matched the hosted build byte-for-byte. |
| Unit tests | PASS. 117 tests and 96.85% unique-line Core coverage. |
| Channel expansion | PASS. Native guide checks at 50, 100 and 153 channels. 150 automatic channels and three manually configured music channels. |
| Stock Chrome | PASS. Native programme titles rendered on movie, TV and music channels. The deployed settings page showed readable navigation, spaced channel rows and the expected Autotune values. |
| Native playback | PASS for short decoded production tests on television and music channels. The stock Android 2.7.3 app displayed a television programme and its playback position advanced on 0.2.0.12. |
| Channel logos | PASS. Corrected 150 older autogenerated logo assignments. Production checks fetched 14 distinct named PNG badges and rejected anonymous requests to their known image URLs. |
| Artwork restrictions | PASS. Isolated tests covered explicit artwork, episode images, dedicated series and collection artwork, playlist eligibility, and image revocation. The playlist restore case needed a rerun after the first assertion observed the old state. |
| Candidate catalogue and rollback | PASS in an isolated server. Installed the 0.2.0.10 and 0.2.0.12 archives via the catalogue, preserved the lineup, removed the plugin, then restored the prior lineup while rolling back. |
| Production DVR | BLOCKED by the existing administrator-only recording-library requirement. |
| 24-hour endurance | DEFERRED. |

The development build remains available for production evaluation.
The longer instrumented HLS check on the preceding 0.2.0.10 production
build and the secure screen-wake check on 0.2.0.6 are recorded separately. No stable catalogue
publication was part of this checkpoint.

## 0.2.0.14 production network qualification

Production uses the exact [0.2.0.14 qualification package](qualification-0.2.0.14.md)
on Jellyfin 12.4.0. The backed-up local installation used the existing
versioned native plugin directory and one controlled service restart. The
preflight verified zero active viewers, recordings and PseudoTV workers.
Backup and post-start checks preserved the 153 original channels, the
three manual music channels, native Live TV settings, unrelated plugins
and the set of Jellyfin libraries.

| Verification | Scope and result |
| --- | --- |
| Production service and metadata providers | PASS. Healthy service, exact plugin loaded, TVmaze and Wikidata scheduled enrichment completed against actual eligible library identifiers. |
| Automatic growth | PASS. 253 enabled channels, 250 automatic and three manual. 70 new verified network, streaming or studio stations. Cap 500, starting number 1, automatic additions on. |
| Native guide and artwork | PASS. All 253 stations had exactly one current programme. Sampled television, streaming TV and streaming-movie guide entries had contiguous times and descriptions. Authorized station and programme artwork returned HTTP 200 for all three Android playback channels. Anonymous station artwork requests were denied. |
| Physical Android | PASS. Jellyfin Android 2.7.3 reported advancing native playback for generated TBS, Netflix Movies and Netflix TV. All three runs used Intel VA-API. |
| Worker cleanup | PASS. Zero native plugin streaming workers, readers, reservations and HLS playlists after disconnect. |
| Existing permissions and storage limits | PASS for the unchanged production shared-library/broadcast policy and HLS settings. Exact candidate also passed isolated revocation, retention and DVR authorization. |
| Production DVR and long-duration endurance | DEFERRED by the owner. |
| Other physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |

The production plugin data directory is limited to the Jellyfin service
owner and group. The next development version also makes individual
provider cache files private on creation and reopening. Existing media
was accessed through Jellyfin APIs and supervised streaming.

# Changelog

## 0.2.0.2 development

- Handle immediate Jellyfin policy-change events and source access updates during active MPEG-TS playback. Close the revoked stream while another entitled viewer keeps watching.
- Add a continuous HLS decoder and cache monitor that verifies the installed package hash and every fragment sequence.
- Cover studio, TV network, decade, seasonal, collection and playlist Autotune behavior in the core suite.

## 0.2.0.1 development

- Close the current native MPEG-TS response promptly when viewer or source policy revokes access.
- Run the expanded native authorization, artwork, HLS, DVR and configuration recovery suites in hosted CI.

## 0.2.0.0 development

- Added authenticated native channel and programme artwork, including generated fallback logos.
- Added bounded, per-viewer HLS with rolling media playlists, segment leases and storage limits.
- Tightened native resource and recording authorization with a dedicated DVR storage policy.
- Added mixed Autotune categories, previews, channel pagination and genre-weighting migration.
- Reused bounded candidate ordering across schedule scopes and expanded the isolated test suite.

## 0.1.0.0 development

- Added a native Jellyfin tuner and listings provider for scheduled virtual TV.
- Added the library index, Autotune, manual lineup management and persistent UTC schedules.
- Added on-demand FFmpeg MPEG-TS normalization, station slates and optional hardware encoding.
- Added protected rolling guide regeneration, scoped calendar rules and timed filler insertion.
- Added revisioned configuration, administrator export and Kodi migration preview.
- Added isolated runtime, core, streaming, browser and catalogue test tooling.
- See [progress](docs/progress.md) for the verified scope and release gates.

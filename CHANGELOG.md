# Changelog

## 0.2.0.21 (production preview)

- Gives a new HLS encoder time to emit its first packet before applying the
  four-second watchdog for stalled playback. Slow starts no longer switch
  prematurely to the blue station slate.
- Autotune gives original television networks and eligible streaming television
  channels the first new numbers, ahead of genres, playlists and directories.
- The Directories category creates channels from indexed media subfolders.

## 0.2.0.20 (production preview)

- Starts a new public release and catalogue baseline for Jellyfin 12.4.0.
- Keeps the 0.2.0.19 channel-limit and guide-refresh fixes. The version
  number advances so existing installations can use Jellyfin's updater.

## 0.2.0.19 (production preview)

- Lowering the automatic channel limit now pauses the highest-numbered enabled automatic channels. Raising the limit restores saved channels, including their IDs, numbers and custom settings.
- The native Jellyfin guide imports up to three days of PseudoTV programming by default. The native guide window is adjustable independently of the scheduling and export horizon.

## 0.2.0.18 (production preview)

- Add optional TheTVDB v4 network and company enrichment and local licensed IMDb company credits in **Networks & streaming → Metadata enrichment**.

## 0.2.0.17 (production preview)

- Recover a stalled Live TV encoder with a station slate before it can close the viewer's HLS playlist. Log the encoder and muxer timeouts separately.

## 0.2.0.16 (production preview)

- New Live TV sessions use the viewer's Jellyfin audio language preference when resolving each programme's audio track.
- Administrators can opt in to using Jellyfin viewer subtitle settings across the lineup. Channels can still override the default.
- Documented the Jellyfin Android TV and Fire TV guide returning to an old time after playback.

## 0.2.0.15 (first public production preview)

- Retain the software-fallback diagnostic through successful programme transitions.
- Make Linux provider cache files private and restrict existing cache files when reopened.

## 0.2.0.14 (development)

- Index verified original network, streaming release, studio, distributor and movie-network relationships independently. Use them in native Autotune and scheduling.
- Add optional background TVmaze season and Wikidata movie distributor enrichment, with local aliases and corrections.
- Add dashboard metadata review, relationship filters and an authorized network lineup preview.

## 0.2.0.13 (development)

- Detect incremental library changes and extend matching channels' future programming.
- Make automatic growth configurable. Fresh lineups start at channel 1 with a 250-automatic-channel cap and additions during refresh enabled.

## 0.2.0.13 development

- Default to channel 1 and a 250-channel Autotune maximum. Add supported category, library and media-type controls, equivalent-lineup filtering and a separate automatic growth limit per refresh.
- Consume incremental Jellyfin media, folder and group changes. Update affected future schedules after the protected window and queue the native guide after successful lineup refresh.
- Let the channel list open before source selection loads. Add an automatic/manual list filter and cache generated station badges with a size limit.

## 0.2.0.12 development

- Give broad channels named station badges. Dedicated series, collection and playlist channels can use their source artwork.

## 0.2.0.11 development

- Match the dashboard navigation and channel buttons to the active Jellyfin theme. Use a distinct controller URL to refresh browser clients from the older channel layout.
- Show the automatic channel count and limit separately from the total channel count.

## 0.2.0.10 development

- Preserve the explicit accessible label on the live subtitle selector in the redesigned editor.

## 0.2.0.9 development

- Add quick navigation, clearly spaced channel rows and responsive form layouts to the Jellyfin administration page.

## 0.2.0.8 development

- Enable adding eligible automatic channels during scheduled refresh by default for new configurations.

## 0.2.0.7 development

- Restore native guide details and artwork when an account’s folder allowlist covers all configured broadcast libraries. Programme and image requests still check current access to each source.
- Start Autotune at channel 1 and set the default maximum to 150 automatic channels.

## 0.2.0.6 development

- Keep live captions visible above station graphics and reclaim abandoned subtitle render files on restart.
- Associate the subtitle control with its accessible label in the embedded channel editor.

## 0.2.0.5 development

- Add opt-in live text captions with channel or viewer language selection and scheduled cue timing.
- Add uploaded graphic station watermarks, placement preview and optional suppression during fillers.
- Extend Kodi migration with indexed path mappings, conflict preview, explicit replacement and revision-bound rollback.
- Keep 24-hour qualification deferred and retain the stopped runs.

## 0.2.0.4 development

- Added a configurable per-channel number watermark, disabled by default.
- Added upstream output rules for export group exclusions, playlist numbering and channel labels.
- Added native MPEG-TS recording format negotiation for compatible clients.
- Added decoded mid-roll qualification and expanded catalogue rollback coverage.

## 0.2.0.3 development

- Added migration and scheduling support for the upstream Series Marathon and Recent First rules.
- Strengthened native administrator DVR controls and access checks for active and completed recordings.
- Added exact-package native and physical Android accuracy probes with generated source clocks and synchronized audio markers.
- Added a catalogue rollback check that restores the previous complete lineup before reinstalling the saved package.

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

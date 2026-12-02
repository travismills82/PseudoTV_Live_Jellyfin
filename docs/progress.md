# Development progress

Development targets Jellyfin 12.4.0 on .NET 10. The catalogue branch has no
published packages. All runtime evidence below comes from the localhost
Jellyfin instance and synthetic media unless a row names a different scope.

| Phase | Status and evidence |
|---|---|
| 1. Discovery, audit, licensing | PASS for current development target. The host, upstream commits, sources, assets and rights decisions are tracked in the host, upstream and licence documents. |
| 2. Repository, scaffold, native load | PASS for Release build and isolated plugin load. Permanent GUID d6e690ae-2c3b-44fb-b983-ef57483bfee0. |
| 3. Media discovery | PASS for a synthetic movie library and local media paths. Collections, playlists, TV and music libraries require runtime fixtures. |
| 4. Channel management and Autotune | PASS for revisioned API save, a manual channel and automatic generation from a three-item library. Stock Web create, save, preview and delete passed. Advanced and bulk workflows remain open. |
| 5. Scheduling | PASS for the current deterministic unit fixtures and contiguous schedule preview. Coverage and higher-scale persistence remain open. |
| 6. Native Live TV and guide | PASS for plugin-owned tuner/listings registration, native channel enumeration and redacted programme guide. Local metadata artwork and native DVR remain open. |
| 7–8. Streaming and transitions | PASS for two concurrent readers, native MPEG-TS, multiple 20-second programme boundaries, explicit H.264/HEVC fixture transitions, mid-file seek in the decoded FFmpeg fixture and reader cleanup. Stock Web HLS crossed a programme boundary. Measured end-to-end wall-clock alignment remains open. |
| 9–10. Rules and fillers | PASS for the covered core rule and filler timing cases. Upstream rule gaps and full media recovery tests remain open. |
| 11. Acceleration | PASS for the Jellyfin FFmpeg VA-API fixture on the Intel N100. Native accelerated streaming, hardware failure fallback and additional devices remain open. |
| 12–13. Dashboard, import and parity | PASS for native embedded resource serving and Kodi migration dry-run through the isolated administrator API. Administrator XMLTV and M3U export passed over localhost. Additional legacy data sets and rule mappings remain open. |
| 14. Security | PASS for the isolated administrator/anonymous policy checks and user-bound native stream ID probes. BLOCKED for rich native EPG qualification pending verified revocation of materialized metadata. |
| 15. Automated testing | PASS for 32 unit tests, isolated integration and native streaming. Unique covered core source lines reached 92.95%, including 98.46% across the scheduler, calendar, pools, filters and rule models. |
| 16. Clients | PASS for stock Jellyfin Web dashboard and HLS playback through one scheduled boundary. Physical clients are NOT TESTED. |
| 17. Performance | PASS for the requested core load matrix and zero FFmpeg processes when idle or after controlled disconnect. Isolated server performance and viewer scaling remain open. |
| 18. Endurance | NOT TESTED. A continuous 24-hour playback run is required for qualification. |
| 19. Builds and distribution | PASS for initial ZIP construction and checksum verification. Catalogue install, upgrade and removal require isolated execution. |
| 20. Release candidate | BLOCKED on incomplete feature and qualification gates. Stable publication and production installation require owner approval. |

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

## Resume

1. Build and start the isolated instance using [development](development.md).
2. Run the integration and native streaming suite against the current build
   and rerun the relevant checks after changes to authorization or playout.
3. Verify the dashboard in Jellyfin Web, exercise safe native guide permission
   changes and catalogue install/upgrade/removal, and verify native DVR.
4. Complete feature differences, system benchmarks and continuous endurance
   before requesting release candidate review.

# 0.1 development qualification

This report records the historical 0.1 checkpoint. See [0.2 development qualification](qualification-0.2.md) for subsequent development and [0.2.0.15 qualification](qualification-0.2.0.15.md) for the first public production preview.

These results apply to the isolated Jellyfin 12.4.0 environment, Ubuntu
x86-64, .NET 10 and generated media. The plugin version is 0.1.0.0.
The source and fixture commands are in [testing](testing.md).

| Release gate | Status | Scope |
|---|---|---|
| Native build, package identity and ABI | PASS | Locked .NET 10.0.403 build. The package inspector checked assembly name, four-part version, target framework and permanent GUID. |
| Install and plugin load | PASS | Native isolated installation, repeated service starts and plugin discovery. |
| Actual catalogue install, upgrade and removal | PASS | Localhost catalogue verified baseline 0.1.0.0, upgrade to 0.1.0.1, preserved lineup revision and removal. The development source checkpoint was rebuilt byte-for-byte and the resulting ZIP was installed through the isolated catalogue. |
| Administration | PASS | Stock Web configuration page, manual source selection, save, preview and delete. Advanced, duplicate and bulk browser workflows remain open. |
| Automatic and manual channels | PASS | Three-file movie library, deterministic Autotune and manual creation. More media kinds and relationships require isolated coverage. |
| Native programme guide | PASS | Native tuner/listings API and Web. The same programme ID returned redacted data immediately after source access revocation. |
| Native channel logos and programme artwork | NOT TESTED | Secure native artwork delivery and browser display remain open. |
| Mid-programme tuning | PASS | Schedule positions and decoded FFmpeg seek fixture. Repeated native wall-clock and client clock measurements remain open. |
| Programme transitions and channel changes | PASS | Native software transport through multiple 20-second boundaries, two channels and viewers, and stock Web HLS through a boundary. HDR and subtitle transitions remain open. |
| Rules and fillers | PASS | Scoped ordering, filters, calendar and timing tests. Native decoded post-roll fixture. Additional upstream rules and filler roles remain open. |
| Schedule persistence and restart | PASS | Snapshot round-trip, actual restart, catalogue upgrade and config revision readback. Corrupt-state recovery and migrations beyond schema 1 remain open. |
| Viewer access and concurrent playback | PASS | Two authorized viewers on separate channels. Anonymous and cross-user native MPEG-TS stream requests rejected. Broader policy and HLS tests remain open. |
| Cleanup and worker recovery | PASS | Zero idle FFmpeg workers, disconnect cleanup, missing-source station slate and continued playback after forced isolated FFmpeg exit. |
| Software and Intel acceleration | PASS | Decoded software and VA-API fixture, native VA-API, and software fallback after unsupported NVENC probe. QSV, NVENC on NVIDIA and AMD acceleration remain NOT TESTED. |
| Native recording | PASS | Manual opt-in captured a 20.73-second synthetic programme via Jellyfin DVR. Background recording defaults off. Recording authorization and retention qualification remain open. |
| Kodi configuration migration | PASS | Authenticated dry-run, known path resolution, legacy rule ambiguity and unsupported reference reporting. Full compatibility matrix remains open. |
| XMLTV, M3U and secrets | PASS | Authenticated exports, matching channel IDs, no embedded credentials and parseable XMLTV. |
| Dependency security | PASS | Reported zero applicable NuGet advisories for the locked dependency graph during this run. Full application security review remains open. |
| Core performance | PASS | Complete 20-scenario scheduling matrix. Server idle, streaming and storage tests at scale remain open. |
| Jellyfin Web | PASS | Real browser UI, guide and HLS playback. Fullscreen, subtitles and longer retention remain open. |
| Physical Jellyfin Android | PASS | Jellyfin Android 2.7.3 on a physical OnePlus 7 Pro displayed native channel listings, played past a programme boundary and switched channels over USB loopback. Audio, subtitles, grid and fullscreen remain open. |
| Other physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE | Android TV, Media Player, iOS, Roku, smart TVs and third-party clients. |
| 24-hour endurance | DEFERRED | The original run began at 13:18 CST on 2026-12-02 and was stopped by owner request. Partial evidence is preserved. The 24-hour gate is deferred for current qualification. |
| Production isolation | PASS | Localhost-only development services. Production remained active with its original process throughout validation. |
| Hosted GitHub workflows | NOT TESTED | Workflow YAML and pinned action refs passed local validation. No hosted run was visible for the development branch. |
| Stable release and catalogue publication | BLOCKED at this checkpoint | Remaining qualification work and owner approval. |

The detailed feature-by-feature differences remain in
[feature parity](feature-parity.md). Known streaming and security limits
are described in [streaming](streaming.md) and [security](security.md).

## Exact development package

- Source commit fbc4b2024fdc26891db4a14ad4d768ccdddc51e2
- Target ABI 12.4.0.0 and target framework net10.0
- ZIP SHA-256 05cb38daaba0cab53f6783c7146907e4f242594522e67667a89175fdecdeec13
- Jellyfin manifest MD5 d9073f5cbcb2796c4027b9018f646867
- Run evidence under .artifacts/endurance-24h in the development workspace

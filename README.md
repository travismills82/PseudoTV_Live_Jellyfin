# PseudoTV Live for Jellyfin

[![GitHub release](https://img.shields.io/github/v/release/travismills82/PseudoTV_Live_Jellyfin?include_prereleases&label=release)](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases)
[![CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/workflows/ci.yml)
[![Jellyfin 12.4.0](https://img.shields.io/badge/Jellyfin-12.4.0-7b5fc4)](docs/compatibility.md)
[![GPL 3.0 or later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
[![GitHub release asset downloads](https://img.shields.io/github/downloads/travismills82/PseudoTV_Live_Jellyfin/total?label=GitHub%20downloads)](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases)
[![C# and .NET 10](https://img.shields.io/badge/C%23-.NET%2010-512bd4)](docs/building.md)
[![Production preview](https://img.shields.io/badge/status-production%20preview-8a5b24)](docs/production-qualification.md)

**Turn your Jellyfin media library into your own television lineup.** PseudoTV Live schedules your movies, shows, music and collections into virtual channels with a native programme guide, station artwork, commercial breaks and live playback. Tune in at any time and join the programme already in progress.

The plugin runs inside Jellyfin and uses Jellyfin's FFmpeg installation. Your existing Jellyfin server and the plugin are sufficient for normal operation.

[Install](#install) · [Set up your first channels](#set-up-your-first-channels) · [Screenshots](#screenshots) · [Compatibility](#compatibility) · [Documentation](#documentation)

## Install

**Version 0.2.0.21 targets Jellyfin 12.4.0, plugin ABI 12.4.0.0, and the .NET 10 runtime.** Check your server version in its Dashboard before installing. [Production-preview release notes](docs/releases/0.2.0.21.md)

1. Sign in as a Jellyfin administrator. Open **Dashboard → Plugins → Manage Repositories**.
2. Choose **New Repository**. Set **Repository Name** to `PseudoTV Live for Jellyfin`, paste the URL below into **Repository URL**, and select **Add**.

   ```text
   https://raw.githubusercontent.com/travismills82/PseudoTV_Live_Jellyfin/main/manifest.json
   ```

3. Return to **Plugins**, select **Available**, and open **PseudoTV Live for Jellyfin**. Install the compatible version and restart Jellyfin when prompted.
4. Return to **Plugins**, select **Installed**, open **PseudoTV Live for Jellyfin**, and choose **Settings**.

Use the catalogue for routine installation and upgrades. Advanced users can download a verified, ready-to-install ZIP from [GitHub Releases](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases). See [manual installation for Linux, containers and Windows](docs/installation.md#manual-installation) and [rollback](docs/production-rollback.md).

## Screenshots

These are captures of the functioning plugin with synthetic libraries. The [full screenshot gallery](docs/screenshot-gallery.md) identifies the captured version and includes Android playback, programme details and station graphics.

![Stock Jellyfin Web showing separate Netflix TV and Netflix Movies channels generated from synthetic media, with distinct station artwork](docs/screenshots/jellyfin-netflix-channels-0.2.0.15.png)

*PseudoTV 0.2.0.15 generated separate TV and movie channels with test metadata in an isolated Jellyfin library.*

![The Network and Streaming Channels panel with separate streaming TV and movie categories](docs/screenshots/jellyfin-network-autotune-0.2.0.14.png)

*Choose which network, streaming and studio categories can become channels.*

![PseudoTV channel manager showing automatically generated and manually configured channels](docs/screenshots/jellyfin-channel-manager-0.2.0.15.png)

*Review and edit channels, preview upcoming programming and control which stations appear in Jellyfin.*

| Native Live TV guide | Official Jellyfin Android |
| --- | --- |
| <img src="docs/screenshots/jellyfin-native-guide-0.2.0.15.png" width="560" alt="Stock Jellyfin Web guide listing separate stations with scheduled synthetic movie and episode cells"> | <img src="docs/screenshots/jellyfin-android-0.2.0.3-channels.png" width="235" alt="The official Jellyfin Android app showing three synthetic Live TV channel cards and their current programmes"> |

## Set up your first channels

1. In the plugin toolbar, select **Settings** to open **Configuration**. Under **Scheduling and programme guide**, select your movie, television and music libraries under **Shared libraries**, then turn on **Enable native Live TV**. Share only libraries whose content can be accessed by every enabled Jellyfin account. Turn on **Display authorized programme details in the Jellyfin guide** if you want titles and artwork in the native guide.
2. Under **Autotune**, choose **Channel categories**, **Media types**, and any **Include libraries** or **Exclude libraries** filters. Start with **Genres**, **Original television networks**, **Streaming-service TV**, **Streaming-service movies** and **Movie studios**. Keep **Add new automatic channels during refresh** enabled to let eligible new channels appear as Jellyfin's library changes. Select **Save settings**.
3. In **Network and Streaming Channels**, choose the network and streaming sources for the lineup. Optional metadata enrichment uses TVmaze, Wikidata, TheTVDB or a licensed local IMDb export. Save metadata and lineup settings separately. **Preview network channels** lists the proposed stations and representative programmes. [Provider setup](docs/metadata-provider-configuration.md)
4. In **Channel Manager**, select **Preview Autotune**, review the lineup, and select **Create proposed channels**. Use **Create channel** for a custom station. In **Diagnostics**, select **Refresh Jellyfin guide** when the lineup is ready.
5. Open **Live TV → Channels** or **Live TV → Guide** in Jellyfin, then pick a station. Playback starts at the scheduled position in the current programme.

New installations start numbering at **1**, skip numbers already assigned within the PseudoTV lineup and default to **250 automatic channels**. Choose another starting number if an existing tuner uses the same range. The limit is configurable up to **500**. Existing channel numbers and manually created stations are preserved when Autotune adds channels. PseudoTV schedules **14 days** by default. From 0.2.0.19, a separate **Native guide days (Jellyfin)** setting defaults to **3 days** to keep guide refreshes shorter. Streaming workers start on demand. Watermarks and live text subtitle burn-in are optional. Start with **Software** under **Hardware acceleration**, or choose **Vaapi** on a Jellyfin server with a supported Intel VA-API setup. [Configuration](docs/configuration.md) · [Automatic channels](docs/automatic-channels.md) · [Hardware acceleration](docs/hardware-acceleration.md)

## Features

### Channels and guide

- Native Live TV channels, electronic programme guide, station and programme artwork, and a built-in administration page.
- Automatic movie, TV, music, genre, library, collection, playlist, dedicated series, studio, original network and streaming-service channels. Qualifying new items and channels enter the lineup through incremental background updates.
- Manual channel creation, channel artwork and schedule previews, import and export, diagnostics, and supported PseudoTV Live Kodi migration with authorized path mapping, preview and rollback.

### Network and streaming channels

PseudoTV classifies your local media using explicit Jellyfin metadata and optional provider enrichment. Original-network evidence identifies a broadcaster that first aired a programme or season. Original streaming evidence identifies its release service. Studio credits identify production companies, and distributor credits describe who brought a film to an audience. Historical affiliations and current regional streaming availability each require their own evidence. Aliases and manual corrections keep the resulting classifications understandable, and persistent caches let provider lookups run outside playback. [Network classification](docs/network-classification.md) · [Metadata enrichment](docs/metadata-enrichment.md)

Depending on your library and available evidence, you may see local stations such as **Nickelodeon**, **Cartoon Network**, **Disney Channel**, **HBO**, **AMC**, **Netflix Movies**, **Netflix TV**, **Prime Video Movies**, **Prime Video TV**, **Apple TV+** and movie studio channels. PseudoTV only plays media available in your Jellyfin libraries. Subscription streams and actual cable feeds require their own services.

### Programming and playback

- Persistent linear schedules, mid-programme tuning, sequential and randomized playback, time-based rules and repeat prevention.
- Commercials, trailers, bumpers, pre-roll, mid-roll, post-roll and padding from your own authorized clips.
- Station text and custom graphic watermarks, plus live text subtitle burn-in.
- Viewer audio language selection at tune-in and an optional lineup default for [viewer subtitle preferences](docs/live-subtitles.md).
- Concurrent viewing, on-demand FFmpeg workers, bounded HLS storage, automatic stream cleanup, Intel VA-API and software fallback.

### Recording

Native DVR support passed isolated testing. Provision a dedicated administrator-only recording library before enabling **Enable administrator-owned native recordings**. The plugin checks recording paths and library access before capture. Production DVR qualification is **DEFERRED**. [Recording setup](docs/configuration.md#protected-recording) · [Recording security](docs/security.md)

## Compatibility

| Component | Qualification |
| --- | --- |
| Jellyfin server | **12.4.0** with plugin ABI **12.4.0.0** and **.NET 10** |
| Stock Jellyfin Web | Tested administration, native guide and playback |
| Official Jellyfin Android 2.7.3 | Physical playback passed on 0.2.0.14. Physical playback on 0.2.0.21 is **NOT TESTED**. |
| Streaming | Software playback passed on 0.2.0.21. Intel VA-API and software fallback passed earlier qualification. |
| Other physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE |

The plugin uses Jellyfin's native Live TV interfaces. Guide, artwork and playback behaviour may differ across clients. [Compatibility details and test scope](docs/compatibility.md)

## Production performance

The 0.2.0.14 production trial on Jellyfin 12.4.0 with an Intel N100 used **253 enabled channels**, including **250 automatic** and **three manual music** stations. All 253 had a current programme. Netflix Movies and Netflix TV were separated according to verified relationships and media type. [Production qualification](docs/production-qualification.md)

| Production measurement from 0.2.0.14 | Observed |
| --- | ---: |
| Native 14-day guide refresh at 253 channels | 6 min 37 s |
| Time from tap to Android playback report across three sampled channels | 1.14–2.20 s |
| Difference between the scheduled offset and FFmpeg's requested seek in one Netflix TV sample | 0.17 s |
| PseudoTV workers and active HLS playlists after disconnect and cleanup | 0 workers, 0 playlists |

The Android timing measures the server-side playback report. Hardware, library size, metadata coverage and streaming settings affect results. In a separate synthetic test with 100,000 items and 500 library channels, 0.2.0.14 scheduled the initial lineup in 363.8 ms and extended it by two hours in 103.4 ms. Version 0.2.0.21 passed **170 unit tests**. Its hosted and local ZIPs and software bills of materials matched byte for byte. [Hosted CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47567505902) · [Production measurements](docs/production-performance.md) · [Synthetic benchmarks](docs/performance-report.md)

## Known limitations

- Live subtitles support text burn-in. Selectable tracks and bitmap captions are outside the supported live subtitle formats.
- Some Kodi-specific queries need manual conversion. Some Kodi add-on sources have no automatic migration equivalent.
- Network, streaming outlet and distributor channels depend on the evidence available for eligible local items. Some relationships and regional availability remain unknown.
- Production DVR and 24-hour endurance qualification are **DEFERRED**. Other physical clients are **NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE**.
- This is a public production preview. Use the explicitly qualified Jellyfin version. [Upstream feature parity](docs/feature-parity.md)

## Documentation

| Set up and organize | Operate and troubleshoot | Develop and release |
| --- | --- | --- |
| [Installation](docs/installation.md) | [Scheduling and channel rules](docs/channel-rules.md) | [Production qualification](docs/production-qualification.md) |
| [Configuration](docs/configuration.md) | [Commercials and fillers](docs/fillers.md) | [Compatibility](docs/compatibility.md) |
| [Channel management](docs/channel-manager.md) | [Hardware acceleration](docs/hardware-acceleration.md) | [Feature parity](docs/feature-parity.md) |
| [Automatic channel generation](docs/automatic-channels.md) | [Kodi migration](docs/migration.md) | [Development](docs/development.md) |
| [Network classification](docs/network-classification.md) | [Security](docs/security.md) | [Building from source](docs/building.md) |
| [Metadata enrichment](docs/metadata-enrichment.md) | [Troubleshooting](docs/troubleshooting.md) | [Release process](docs/release-process.md) |
| [Metadata provider configuration](docs/metadata-provider-configuration.md) | [Uninstallation](docs/uninstallation.md) and [rollback](docs/production-rollback.md) | [Screenshot gallery](docs/screenshot-gallery.md) |

## License and credits

PseudoTV Live for Jellyfin is an independently maintained port of the original [PseudoTV Live project](https://github.com/PseudoTV/PseudoTV_Live) for [Jellyfin](https://jellyfin.org/). It is distributed under GPL-3.0-or-later. Network and service names identify affiliations in your media metadata. [License](LICENSE) · [Notices](NOTICE) · [Authors](AUTHORS.md) · [Third-party licenses](THIRD_PARTY_LICENSES.md)

Optional metadata providers include TVmaze, Wikidata, TheTVDB and IMDb. [Provider configuration and attribution](docs/metadata-provider-configuration.md)

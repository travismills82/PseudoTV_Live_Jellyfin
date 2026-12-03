# Compatibility

The initial public production preview targets **Jellyfin 12.4.0**, plugin ABI **12.4.0.0**, and **.NET 10**. Install the catalogue version matching that target.

| Target | Qualification |
| --- | --- |
| Jellyfin 12.4.0 on native Ubuntu x86-64 | Tested server and ABI. See [production qualification](production-qualification.md). |
| Stock Jellyfin Web | Tested plugin administration, native channels, programme guide, artwork and live playback. |
| Official Jellyfin Android 2.7.3 | Native Live TV and playback passed on a physical OnePlus 7 Pro with plugin 0.2.0.14. Retesting the physical client with 0.2.0.15 is **DEFERRED**. |
| Jellyfin FFmpeg with Intel VA-API | Tested hardware-accelerated H.264 encoding and software fallback. |
| Software streaming | Tested. |
| Jellyfin 12.3 and other server versions | NOT QUALIFIED. An earlier compile-only probe against the 12.3 packages is separate from runtime qualification. |
| Android TV, Jellyfin Media Player, iOS, Roku, smart TV and third-party physical clients | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |
| Native Windows and container deployment | NOT QUALIFIED at runtime. The [manual install guide](installation.md#manual-installation) documents Jellyfin's standard plugin paths. |

Native recording and its permission rules passed isolated tests. Production DVR, the 0.2.0.15 production upgrade, and 24-hour endurance qualification are **DEFERRED**. The plugin uses native Live TV interfaces, so presentation and playback behaviour may differ across clients.

The [screenshot gallery](screenshot-gallery.md) identifies the client, capture context and version. Historical qualification records retain their original scope. [0.2.0.3 Android](qualification-0.2.0.3.md) · [0.2.0.6 Android and protected DVR](qualification-0.2.0.6.md) · [0.2.0.14 network release candidate](qualification-0.2.0.14.md)

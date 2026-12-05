# Third-party licenses and provenance

PseudoTV Live for Jellyfin uses `GPL-3.0-or-later`. The full GNU GPL text in [LICENSE](LICENSE) matches the pinned PseudoTV Live copies. `addon.xml` on both pinned branches specifies `GPL-3.0-or-later`.

## Behavioral sources

| Port area | Upstream material | Treatment |
| --- | --- | --- |
| Channel definitions and identifiers | PseudoTV `channels.py`, `manager.py`, `remotes/channels.json` | Compatibility review. Port IDs use stable Jellyfin-side identifiers. Retain any imported upstream identifier as migration provenance when needed. |
| Autotune and source selection | PseudoTV `autotune.py`, `predefined.py`, `library.py`, `xsp.py` | C# implementation of applicable behavior against Jellyfin metadata. |
| Linear scheduling and tuning | PseudoTV `builder.py`, `plugin.py`, `services.py` | C# scheduling and wall-clock offsets. Kodi playback code, timeline payloads and player state are reference material. |
| Rule identifiers, defaults and types | PseudoTV `rules.py`, `constants.py` | Record compatible identifiers, behavior and legacy imports in the parity report. Retain file-level notices for any adapted implementation. |
| Filler and guide behavior | PseudoTV `fillers.py`, `m3u.py`, `xmltv.py`, `xmltvs.py` | Define expected output and timing from source. The port uses C# data models and .NET XML APIs. |
| Kodi migration | PseudoTV `backup.py`, `constants.py`, `remotes/channels.json` | Treat the input schema and documented legacy mapping as compatibility material. Preserve upstream notices if code or data is adapted. |

All PseudoTV paths are relative to `plugin.video.pseudotv.live` or its `resources/lib` directory at the [pinned revisions](docs/upstream-versions.md). Record additional code, algorithm or data adaptations here when introduced.

## Runtime and reference software

| Source | License at the pinned revision | Use |
| --- | --- | --- |
| Jellyfin server and Jellyfin Web | Source repositories contain GPL version 2 texts. The pinned Jellyfin 12.4 NuGet packages declare `GPL-3.0-only`. | Jellyfin provides the runtime, APIs and UI. Link to installed Jellyfin components through the plugin API. Keep Jellyfin-owned binaries out of the ZIP. |
| Jellyfin Plugin Template | GPL version 3 license text | Reference for plugin structure, configuration pages and build metadata. |
| Jellyfin TVHeadend plugin | MIT, copyright 2016 Media Browser | Reference for service registration, channel listings and stream lifecycle. |
| ErsatzTV legacy | zlib, copyright 2026 Jason Dove | Reference for scheduled playout, FFmpeg session management and HLS. |
| Tunarr | zlib, copyright 2020 Dan Ferguson and Victor Hugo Soliz Kuncar | Reference for lineup lookup, stream sessions and XMLTV. |
| Jellyfin documentation | CC BY-ND 4.0 International | Reference links and source of installation behavior. Write independent documentation. |
| FFmpeg and FFprobe | Depends on the particular installed build and its configure flags | Invoke the Jellyfin-installed executables as child processes. Plugin ZIPs omit both executables. |

Review the versioned dependency lock files and final package contents for every release. Record the license, upstream homepage, version and required notice for each binary actually distributed. Keep development-only test tooling and Jellyfin's provided assemblies outside the installation archive. The CycloneDX sidecar reports the locked external package graph, published NuGet license metadata and the exact ZIP file hashes. References to license files preserve what the upstream package declares. Any future redistribution of Jellyfin binaries requires reconciling the source and package notices.

## Asset review

| Asset category | Origin observed upstream | Redistribution decision |
| --- | --- | --- |
| PseudoTV icon, fanart, channel images, screenshots, UI art and sounds | `resources/images`, `resources/skins/default/media`, packaging ZIPs | Use original port art or material with documented rights. Upstream package availability alone does not establish the rights to individual assets. |
| CRT overlays and animated MST3K silhouettes | Skin asset tree and optional resource packages | Use original branding only. The legacy MST3K assets are excluded. |
| Studio, genre and channel marks | Kodi resource packages listed in `addon.xml` and local or cached artist and studio assets | Keep reference URLs and third-party trademarks out of the release archive. Use Jellyfin item artwork in an authorized server context. |
| Ratings cards, bumpers and station IDs | Optional Kodi and PseudoTV resources including MPAA classic ratings assets | Receive administrator-authorized local content and generate original slates. |
| Commercials, trailers, extras, television, film, radio and music | Local or plugin sources in `fillers.py` and media-source configuration | Process only media administrators have permission to use. Use generated synthetic test inputs for qualification. |
| Holiday/logo lookups, YouTube thumbnails and generated art | Configuration and remote services in `seasonal.py`, `resources.py` and optional Kodi integrations | Treat as independent external assets with their own terms. Avoid bundling fetched assets, service credentials, and generated responses. |
| Documentation screenshots and community icons | Upstream wiki, websites and `wiki/images` | Use screenshots from the functioning isolated Jellyfin plugin and original artwork. |

## Optional network metadata

The installation archive contains provider client code and contains no
fetched provider records or logos. An administrator can opt in to fetch
publicly identified television or movie relationships. Runtime TVmaze
metadata retains the originating show link and is covered by CC BY-SA 4.0,
including normalized adaptations. Wikidata's runtime structured claims are
CC0 and retain the source item link.
[TVmaze API licence](https://www.tvmaze.com/api#licensing) ·
[Wikidata licensing](https://www.wikidata.org/wiki/Wikidata:Licensing)

The optional TheTVDB and IMDb integrations use administrator-supplied
access and data under their respective provider terms. The project does not
bundle provider credentials or licensed title exports. The classification
view attributes each provider and links to the source. [TheTVDB data licensing](https://www.thetvdb.com/api-information) ·
[IMDb bulk data licensing](https://data.imdb.com/documentation/bulk-data-documentation/)

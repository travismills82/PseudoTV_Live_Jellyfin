# Upstream revisions

The source audit uses the following refs captured on 2026-12-02. Keep the checkouts outside the plugin repository. The default PseudoTV branch establishes the older channel format and the nightly branch establishes the expanded feature and rule inventory.

| Reference | Ref and component version | Commit | Used for |
| --- | --- | --- | --- |
| [PseudoTV Live](https://github.com/PseudoTV/PseudoTV_Live/tree/71493e88a906d8b11aa9de0ddd14cb1f3dccea78) | `master`, add-on `0.6.1q` | `71493e88a906d8b11aa9de0ddd14cb1f3dccea78` | Older format, baseline behavior, notices |
| [PseudoTV Live nightly](https://github.com/PseudoTV/PseudoTV_Live/tree/54f5a10bdfd68c39b3c99cff02de8c2dbf902ad7) | `nightly`, add-on `0.8.0+nightly` | `54f5a10bdfd68c39b3c99cff02de8c2dbf902ad7` | Primary behavioral and migration audit |
| [PseudoTV Live wiki](https://github.com/PseudoTV/PseudoTV_Live/wiki) | Wiki `HEAD` | `7fa3b1677fc436668e3ec04cbbc774e427798858` | Workflow descriptions and rule documentation, cross-checked against source |
| [Jellyfin server](https://github.com/jellyfin/jellyfin/tree/83d0d0e7f76e23e2e085c8ff67d28b772d35967d) | `v12.4`, installed Debian server version `12.4+ubu2604` | `83d0d0e7f76e23e2e085c8ff67d28b772d35967d` | Native API, Live TV, plugin loader, catalogue manifest |
| [Jellyfin Web](https://github.com/jellyfin/jellyfin-web/tree/0a580ce8df89282dfd120b6d5efb8e106da23bd5) | `v12.4` | `0a580ce8df89282dfd120b6d5efb8e106da23bd5` | Dashboard configuration page and Live TV client behavior |
| [Jellyfin Plugin Template](https://github.com/jellyfin/jellyfin-plugin-template/tree/c93225a0a5a76d3843db05b4b5b77fcfc482fba3) | Default branch | `c93225a0a5a76d3843db05b4b5b77fcfc482fba3` | Plugin resource and catalogue conventions |
| [Jellyfin documentation](https://github.com/jellyfin/jellyfin.org/tree/b0662715c1c6e0f5feba2ebf18c1c1a930eeffca) | Default branch | `b0662715c1c6e0f5feba2ebf18c1c1a930eeffca` | Live TV, plugins, hardware acceleration, users |
| [ErsatzTV legacy](https://github.com/ErsatzTV/legacy/tree/82d683e93a09d71081a2592aa12a45ccaba56533) | Default branch of the repository reached by the supplied URL | `82d683e93a09d71081a2592aa12a45ccaba56533` | Playout persistence, HLS workers, FFmpeg supervision |
| [Tunarr](https://github.com/chrisbenincasa/tunarr/tree/e03ab79ca388bc7ef0ef0b44935d9681a959f5d0) | Default branch | `e03ab79ca388bc7ef0ef0b44935d9681a959f5d0` | Playout lookup, session management, HLS and XMLTV |
| [Jellyfin TVHeadend](https://github.com/jellyfin/jellyfin-plugin-tvheadend/tree/ec8c6631dd85b549c8227401e4c9150e5f2ed1c2) | Default branch | `ec8c6631dd85b549c8227401e4c9150e5f2ed1c2` | In-process `ILiveTvService` registration reference |

Use `git ls-remote` to locate refs and a shallow fetch of the recorded commit for review. GitHub wiki history is maintained in `https://github.com/PseudoTV/PseudoTV_Live.wiki.git`. The initial checkout root was `~/Development/.pseudotv-references`. The nightly checkout initially materialized Python, settings, languages, remotes and documentation with sparse checkout. The asset audit used its full tracked tree without duplicating generated packages.

The pinned Jellyfin controller targets `net10.0`. The pinned template uses .NET 9 and Jellyfin 10.11.5 and serves as a structural reference. The ABI and SDK chosen for the port are recorded in [host environment](host-environment.md) and the repository build files.

A second remote check on 2026-12-02 confirmed that PseudoTV Live `master` and `nightly` still point at the commits above. The current upstream check found no intervening revisions on either branch.

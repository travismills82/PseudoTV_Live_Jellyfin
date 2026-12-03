# PseudoTV Live for Jellyfin

PseudoTV Live for Jellyfin schedules media from Jellyfin libraries as virtual
television channels and supplies channels and programming to Jellyfin's
native Live TV interface. It is an independently maintained port of PseudoTV
Live for Kodi.

Development takes place on [`develop`](https://github.com/travismills82/PseudoTV_Live_Jellyfin/tree/develop). The [qualification branch](https://github.com/travismills82/PseudoTV_Live_Jellyfin/tree/feature/release-qualification) contains the work in progress for the next checkpoint.
The current development target is Jellyfin 12.4.0 and .NET 10. The stable
catalogue is empty while release qualification is in progress.

The official Jellyfin Android app is the required physical client.
Automated stock Web tests cover administration, guide, artwork and server
integration. Android TV, iOS, Roku, Media Player, smart TVs and third-party
clients are NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE.
The owner has deferred 24-hour runs for the current qualification.

- [Development setup](docs/development.md)
- [Progress](docs/progress.md)
- [Network classification](docs/network-classification.md)
- [0.2.0.14 qualification](docs/qualification-0.2.0.14.md)
- [Network channel generation](docs/network-channel-generation.md)
- [Metadata enrichment](docs/metadata-enrichment.md)
- [Metadata provider configuration](docs/metadata-provider-configuration.md)
- [Production qualification and test evidence](docs/production-qualification.md)
- [Isolated 0.2.0.6 qualification](docs/qualification-0.2.0.6.md)
- [Instrumented playback and Android method](docs/playback-accuracy.md)
- [Endurance runs](docs/endurance.md)
- [Upstream feature parity](docs/feature-parity.md)
- [Licence and attribution](NOTICE)

## Isolated Jellyfin screenshots

Channel manager, using synthetic fixtures.

![PseudoTV channel manager in stock Jellyfin Web](docs/screenshots/jellyfin-channel-manager-0.2.0.11.png)

Network and streaming Autotune, using the isolated dashboard.

![Network Autotune settings in stock Jellyfin Web](docs/screenshots/jellyfin-network-autotune-0.2.0.14.png)

Native programme guide with generated channel artwork.

![Programme guide in stock Jellyfin Web](docs/screenshots/native-artwork-guide.png)

[Programme artwork](docs/screenshots/native-artwork-programme.png) ·
[Live HLS playback](docs/screenshots/jellyfin-web-playback.png) ·
[Physical Jellyfin Android channels](docs/screenshots/jellyfin-android-0.2.0.3-channels.png) ·
[Android programme and station graphics](docs/screenshots/android-0.2.0.6-programme.png)

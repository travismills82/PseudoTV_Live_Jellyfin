# Compatibility

| Target | Status |
|---|---|
| Jellyfin 12.4.0, Ubuntu x86-64 and .NET 10 | PASS for development build, isolated native plugin load and the integration coverage listed in [progress](progress.md). Release qualification is open. |
| Jellyfin versions outside the 12.4.0 test target | NOT TESTED. |
| Jellyfin FFmpeg 8.1.3 with software or Intel VA-API | PASS for the controlled FFmpeg fixtures. See [progress](progress.md) for native tests. |
| Jellyfin Web | Administration resources verified. Check [progress](progress.md) for browser and playback evidence. |
| Android, Android TV, Jellyfin Media Player, iOS, Roku, smart TV, third-party | NOT TESTED. |

For a physical client, point the device at an authorized isolated Jellyfin
instance. Check Live TV channels, the guide, artwork and descriptions. Tune
mid-programme and verify against visible timecodes. Play through transitions,
switch channels, reconnect, and exercise audio, subtitles and fullscreen.
Record the exact app and device versions, network path and observed
playback behavior. The standard localhost test listener is reachable only
from the host.

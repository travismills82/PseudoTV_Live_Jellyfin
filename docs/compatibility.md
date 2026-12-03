# Compatibility

| Target | Status |
|---|---|
| Jellyfin 12.4.0, Ubuntu x86-64 and .NET 10 | PASS for development build, isolated native plugin load and the integration coverage listed in [progress](progress.md). Release qualification is open. |
| Jellyfin 12.3 and other releases | NOT TESTED at runtime. A compile-only probe against the 12.3 packages succeeded. The catalogue generator targets only 12.4.0.0. |
| Jellyfin FFmpeg 8.1.3 with software or Intel VA-API | PASS for the controlled FFmpeg fixtures. See [progress](progress.md) for native tests. |
| Jellyfin Web | PASS on exact 0.2.0.3 for stock Web administration, native guide and artwork, and HLS playback through a programme boundary on headless Chrome. |
| Jellyfin Android 2.7.3, physical OnePlus 7 Pro | PASS on exact 0.2.0.3 for sign-in, native guide and channel numbers, logos, programme descriptions and poster, 30 picture and audio tunes, programme and bumper transitions, fullscreen landscape, background resume, and network reconnection. Protected recording playback stalled in the stock player. Live subtitle transport is outside current support. See the [qualification record](qualification-0.2.0.3.md). |
| Android TV, Jellyfin Media Player, iOS, Roku, smart TV, third-party | NOT TESTED — OUTSIDE REQUIRED QUALIFICATION SCOPE. |

The official Jellyfin Android app is the only mandatory physical client.
Automated stock Jellyfin Web coverage remains required. Point the Android device at an authorized isolated Jellyfin
instance. Check Live TV channels, the guide, artwork and descriptions. Tune
mid-programme and verify against visible timecodes. Play through transitions,
switch channels, reconnect, and exercise audio, subtitles and fullscreen.
Record the exact app and device versions, network path and observed
playback behavior. The standard localhost test listener is reachable only
from the host.

[Stock Jellyfin Web playing a generated fixture](screenshots/jellyfin-web-playback.png)

[Android channel listing](screenshots/jellyfin-android-0.2.0.3-channels.png) · [Android programme poster and description](screenshots/jellyfin-android-0.2.0.3-programme.png)

See [0.2.0.6 qualification](qualification-0.2.0.6.md) for the current
exact candidate. It passed automated stock Web and physical Jellyfin
Android 2.7.3 live playback and protected DVR, including displayed text
captions and station graphics. All nine measured live tunes succeeded.
The earlier protected DVR problem was also retested successfully on the
preserved exact [0.2.0.4 package](qualification-0.2.0.4.md).

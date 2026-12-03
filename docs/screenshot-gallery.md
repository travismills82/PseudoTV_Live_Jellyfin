# Screenshot gallery

These captures use synthetic media in isolated Jellyfin instances. Each caption names the captured PseudoTV version where recorded. [Production test results](production-qualification.md) document the actual upgrade and workload.

## Live TV and programme artwork

![Stock Jellyfin Web channel listings for Netflix TV and Netflix Movies from isolated synthetic media](screenshots/jellyfin-netflix-channels-0.2.0.15.png)

*0.2.0.15 produced distinct virtual stations and station artwork from separate synthetic movie and television classifications.*

![Stock Jellyfin Web programme guide with synthetic movie and episode times on separate virtual channels](screenshots/jellyfin-native-guide-0.2.0.15.png)

*0.2.0.15 native programme guide and generated station artwork. The isolated demo repeats its two synthetic clips to show visible scheduling cells.*

![Stock Jellyfin Web programme detail with a synthetic poster, timestamp and channel information](screenshots/jellyfin-native-programme-0.2.0.15.png)

*0.2.0.15 native details for a synthetic movie. PseudoTV associates the programme with the fixture’s poster and backdrop.*

![Live HLS playback of a synthetic timecode clip in stock Jellyfin Web](screenshots/jellyfin-web-playback-0.2.0.15.png)

*The 0.2.0.15 timestamped test clip in native Jellyfin Web lets testers compare streaming position against the published schedule.*

## Administration and automatic channels

![The PseudoTV channel manager with edit, duplicate, preview and delete actions](screenshots/jellyfin-channel-manager-0.2.0.15.png)

*0.2.0.15 channel manager. Automatically generated stations and a synthetic manual channel are shown together.*

[0.2.0.15 Autotune configuration](screenshots/jellyfin-autotune-settings-0.2.0.15.png) shows source libraries, media types, scheduling, and streaming controls on the isolated fixture.

![Autotune preview explaining why two existing Netflix fixture channels are preserved](screenshots/jellyfin-autotune-preview-0.2.0.15.png)

*0.2.0.15 previews decisions and preserves channels already in the lineup.*

![Network and Streaming Channels panel with separate streaming TV and streaming movie switches](screenshots/jellyfin-network-autotune-0.2.0.14.png)

*0.2.0.14 network Autotune. Separate network, studio, streaming TV and streaming movie categories feed the same lineup.*

![Network preview in PseudoTV showing one Netflix TV series and one Netflix Movies movie on separate candidates](screenshots/jellyfin-streaming-service-preview-0.2.0.15.png)

*0.2.0.15 previews independent television and movie candidates. These classifications use synthetic test metadata.*

Production verification on 0.2.0.14 found two distinct virtual stations, **219 Netflix Movies** and **231 Netflix TV**. Both played on the official Android app and the sampled schedules matched their media types. [Production lineup](production-channel-lineup.md)

## Kodi migration

![The PseudoTV import panel displays Kodi source fields and a proposed synthetic channel addition](screenshots/jellyfin-kodi-migration-preview-0.2.0.15.png)

*The 0.2.0.15 migration dry run identifies the proposed addition before the user confirms the import. [Kodi migration](migration.md)*

## Official Jellyfin Android

<table>
<tr>
<th scope="col">Native channel listing</th>
<th scope="col">Live playback</th>
</tr>
<tr>
<td><img src="screenshots/jellyfin-android-0.2.0.3-channels.png" width="285" alt="The official Jellyfin Android app lists three synthetic channels with artwork and current programme names"></td>
<td><img src="screenshots/jellyfin-android-0.2-playback.png" width="285" alt="The official Jellyfin Android app plays a synthetic Live TV stream with a visible programme timecode"></td>
</tr>
</table>

*Physical Jellyfin Android captures from earlier isolated qualification. The left image shows the 0.2.0.3 channel listing. The right image shows playback from the 0.2 qualification series.*

![Live synthetic programme showing a PTV TEST watermark in the upper right and burned-in captions near the lower edge](screenshots/android-0.2.0.6-programme.png)

*0.2.0.6 on Android with an optional custom station graphic and live text subtitle burn-in.*

![A synthetic bumper clip with test timecode playing after a programme](screenshots/android-0.2.0.6-filler.png)

*0.2.0.6 synthetic bumper playback on the same physical Android client.*

[Configuration and first run](configuration.md) · [Compatibility](compatibility.md) · [Main README](../README.md)

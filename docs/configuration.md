# Configuration

## First run

Open **Dashboard → Plugins → Installed → PseudoTV Live for Jellyfin → Settings** as a Jellyfin administrator. Start in **Configuration**.

1. Under **Scheduling and programme guide**, select the media libraries you intend to share and enable **Enable native Live TV**. Share only libraries accessible to every enabled Jellyfin account. Native broadcast starts disabled. For authorized programme names, descriptions and artwork in the stock guide, select **Display authorized programme details in the Jellyfin guide**. The default native display uses neutral names, and administrators can inspect full schedules in the PseudoTV dashboard.
2. Under **Autotune**, choose **Channel categories**, **Media types**, and optional library filters. Use genre, original television network, streaming TV, streaming movie and studio categories for a varied lineup. Default eligibility requires three items and 60 minutes of content. The starting number is 1 and the initial automatic station limit is 250, configurable up to 500. Keep **Add new automatic channels during refresh** selected to add eligible stations in later refreshes. The default scheduled addition limit is 25 per refresh.
3. Choose **Save settings**. To enrich network relationships, open **Network and Streaming Channels**. Optionally enable **TVmaze** for original TV outlets and **Wikidata** for documented movie distributors, then choose **Save metadata settings**. The two providers are opt-in and use public IDs for eligible items in background tasks. Set the desired network station categories and choose **Save lineup settings**.
4. Use **Preview network channels** to inspect network and streaming candidates. In **Channel Manager**, select **Preview Autotune**, review the result, then use **Create proposed channels**. Use **Create channel** for a manually programmed station.
5. Open **Diagnostics** and choose **Refresh Jellyfin guide**. Use **Live TV → Channels** or **Guide** to start watching. Pick a channel to join whatever programme is scheduled at that time.

**Schedule days** defaults to 14 and controls PseudoTV scheduling and XMLTV exports. **Native guide days (Jellyfin)** defaults to three from 0.2.0.19 and limits how much PseudoTV data Jellyfin imports into its Live TV guide. Both settings accept 1 to 31 days. Jellyfin's own guide limit may shorten the native window further. A smaller native window gives Jellyfin fewer entries to import. The first refresh after reducing it may take longer while Jellyfin clears older entries. The native refresh also processes any other tuners configured in Jellyfin.

Choose an explicit IANA or supported system timezone and the number of minutes of published programming to protect when regenerating a schedule. The default protected window is two hours. [Automatic channels](automatic-channels.md) · [Network channels](network-channel-generation.md) · [Provider settings](metadata-provider-configuration.md)

## Streaming and exports

On-demand streams use Jellyfin's FFmpeg. The default **Hardware acceleration** setting is **Software**. Select **Vaapi** if your Jellyfin instance can access the appropriate Intel render device and its FFmpeg supports it. PseudoTV probes the chosen encoder and can fall back to software. [Streaming](streaming.md) · [Hardware acceleration](hardware-acceleration.md)

Optional station overlays and subtitle burn-in can be configured per channel. [Channel manager](channel-manager.md) · [Live subtitles](live-subtitles.md)

Authenticated M3U and XMLTV exports have an independent, disabled-by-default switch. A Jellyfin administrator can download the exports, and an IPTV application needs to supply administrator authentication to follow the exported URLs. Playlist URLs contain no credentials. Tune playback requires Live TV and media playback rights.

## Protected recording

Provision an administrator-only recording library using the dedicated `pseudotv-recordings` folder inside Jellyfin's application data path. Set Jellyfin's DVR recording path to that directory and keep movie and series recording overrides empty or identical. Enable **Enable administrator-owned native recordings** only after that setup.

Only an administrator can schedule an individual timer for a PseudoTV programme. Before starting a capture, the plugin verifies that overlapping virtual libraries are inaccessible to nonadministrators. The production preview includes DVR tested in isolation. Production DVR qualification is **DEFERRED**. [Recording security](security.md)

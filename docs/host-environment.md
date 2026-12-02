# Development host

Read-only discovery on 2026-12-02 identified Ubuntu 26.04.1 LTS, x86-64
Intel N100 with four cores and AVX2, 30 GiB RAM with 22 GiB available, and
570 GiB available on the workspace filesystem.

| Component | Observed configuration |
|---|---|
| Production server | Native apt packages `jellyfin-server` and `jellyfin-web` 12.4+ubu2604, systemd, API version 12.4.0 |
| Production endpoints | HTTP port 8096, API startup complete |
| Production paths | Data `/var/lib/jellyfin`, configuration `/etc/jellyfin`, cache `/var/cache/jellyfin`, logs `/var/log/jellyfin`, web `/usr/share/jellyfin/web` |
| Production libraries | Books, Home Videos and Photos, Movies, Music, Recordings, Shows |
| Production plugins | Bookshelf 13.0.0.0, File Transformation 3.0.3.0, Intro Skipper 12.0.8.0, Kodi Sync Queue 16.0.0.0, TVmaze 14.0.0.0, TheTVDB 24.0.0.0 |
| Framework | Server's bundled .NET Core and ASP.NET Core 10.0.14, target `net10.0` |
| SDK | No development SDK on PATH at discovery. SDK 10.0.403 installed in a user-owned tools directory |
| FFmpeg and FFprobe | 8.1.3-Jellyfin, under `/usr/lib/jellyfin-ffmpeg` |
| Graphics | Intel Alder Lake-N UHD Graphics, device 8086:46d1, DRM render node `/dev/dri/renderD128` |
| Acceleration | FFmpeg reports VA-API, QSV, CUDA, DRM, OpenCL, Vulkan and AMF. Twelve synthetic frames encoded with H.264 VA-API on the host |
| Source control | GitHub CLI authenticated as repository owner, HTTPS |

Use an independent localhost listener at port 18096, generated test media, and
a separate server home. Production paths are read-only observations.

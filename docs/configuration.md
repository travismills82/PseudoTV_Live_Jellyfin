# Configuration

Choose existing Jellyfin libraries as media sources. Enable native Live TV
and select the libraries intended for shared programming. Live TV stays
disabled when first installed. With the default metadata setting, the native
guide displays station numbers and generic programme titles. Administrators
can preview their schedules with full programme descriptions inside the
dashboard.

The guide starts with a rolling 14-day window. Choose 1 to 31 days, an explicit
IANA or supported system timezone and the number of minutes of published
programming to protect when regenerating a schedule. The default protected
window is two hours.

Authenticated M3U and XMLTV exports have an independent, disabled-by-default
switch. A Jellyfin administrator can download the exports, and an IPTV
application needs to supply administrator authentication to follow the
exported URLs. Playlist URLs contain no credentials. Tune playback requires
Live TV and media playback rights.

Player and encoding settings are described under [streaming](streaming.md).

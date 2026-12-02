# Uninstallation

Open the plugin dashboard and disable native broadcasting. Refresh
Jellyfin's guide and remove only the tuner and listing marked PseudoTV Live
for Jellyfin. Save a configuration export first when you intend to retain
the channel definitions.

Uninstall the plugin from Jellyfin's plugin page and restart the approved
target. Verify that unrelated tuners and streaming continue working.
Current plugin state is stored under the Jellyfin application data
directory in `pseudotv`. Archive the state if needed before explicitly
removing it. The [rollback procedure](release-process.md#rollback) covers
a failed production installation.

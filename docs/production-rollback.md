# Production rollback

The recommended rollback keeps Jellyfin user, watch and library data in
place. Use the private, deployment-specific backup receipt for exact
source and destination paths. The plugin-only rollback was exercised
against a fixture that also contained an unrelated plugin.

## Plugin-only recovery

1. If Jellyfin is responsive, disable the PseudoTV broadcast and leave
   other broadcasts and settings intact. Ensure PseudoTV recordings and
   viewers have stopped. Remove only the native tuner and listings
   entries identified by PseudoTV's component types and device ID
   `pseudotv-live-jellyfin`. Use the authenticated Live TV dashboard.
2. Stop the native Jellyfin service. Move the exact versioned PseudoTV
   plugin directory to the private quarantine location after checking
   its plugin GUID. Preserve PseudoTV state for diagnostics and a
   possible reinstall.
3. Start the original service. Check the health endpoint, authenticate
   and verify existing plugins, libraries, playback and Live TV
   settings. Examine the startup log for assembly or initialization
   errors.

The installation transaction automatically uses the quarantine procedure
if startup or verification fails. Its installation check runs before
broadcast is first enabled.

## Restore affected files if required

Only restore the backed-up Live TV configuration if plugin-specific
cleanup is unavailable and no later legitimate Live TV changes would be
lost. Stop Jellyfin first, stage the verified file from the private
snapshot and restore its original owner, group and permissions. Keep a
copy of the configuration from immediately before the restore.

Use the full database snapshot only for a confirmed database recovery.
Stop Jellyfin, preserve its newer database files in a separate private
location and restore the selected database and associated journal files
as a set. Restore the corresponding configuration if needed. Check the
snapshot manifest hashes and use its numeric ownership, modes, ACLs and
extended attributes. Start Jellyfin and verify health, existing library
indexes, authentication and ordinary playback. Restoring the database
loses changes since the backup. [Jellyfin backup and restore](https://jellyfin.org/docs/general/administration/backup-and-restore/)

## Roll back the 0.2.0.12 update

The latest verified upgrade backup retains the exact working 0.2.0.10
plugin and copies of the expanded lineup and native Live TV settings.
Use its matching maintenance script and the administrator dashboard to
confirm that playback and recording timers are clear before shutdown.
Keep the current state available if the rollback is only for binaries.
The private logo-correction snapshot records which automatic fields
changed, alongside copies of both verified archives. The isolated
catalogue rollback restored the pre-upgrade lineup from 0.2.0.12 to
0.2.0.10, with Jellyfin health verified after restart.

## Roll back network candidate 0.2.0.14

Use the private, deployment-specific upgrade helper with its `rollback`
action. It verifies the pre-upgrade snapshot and exact retained 0.2.0.12
package, shuts down the service after a session preflight, preserves
0.2.0.14's data in quarantine, restores the pre-upgrade PseudoTV lineup
files and restarts Jellyfin. Jellyfin service health, unrelated libraries
and plugins, and the 153 original channel identities are checked before
completion. The newest configuration and guide changes are retained in
the private rollback quarantine. A stale or absent temporary administrator
session requires fresh authenticated preflight.

The scoped filesystem procedure was tested with an interruption between
lineup replacements and a subsequent retry. The isolated Jellyfin
catalogue independently passed install, upgrade, removal and rollback
to 0.2.0.12.

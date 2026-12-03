# Release process

Keep changes on `develop` or a feature branch until qualification and owner
approval. CI builds and tests source, and development pushes generate build
artifacts. The manually dispatched release workflow validates an exact source
ref and produces a ZIP, its checksums, a candidate catalogue manifest and a
CycloneDX SBOM. Draft creation is opt-in. Catalogue and stable publication
require owner approval. See [automation and qualification evidence](automation.md).

Before asking for approval, verify the reproducible build, automated tests,
security, actual catalogue installation, upgrade from 0.2.0.4, removal
and rollback, bounded HLS storage, applicable upstream parity, tuned
playback accuracy and sync, benchmark results and completed documentation.
Run automated stock Jellyfin Web integration and qualify the exact
candidate in the official Jellyfin Android app. Android is the only
required physical client. Record other platforms as NOT TESTED —
OUTSIDE REQUIRED QUALIFICATION SCOPE. The 24-hour endurance status is
DEFERRED for the current qualification. Keep historical runs stopped.
Use short targeted tests for timing, resource growth, failure recovery,
recording and cleanup. Neither 24-hour nor 72-hour runs are required for
the next candidate. Record all untested, blocked and failed cases in
[progress](progress.md).

## Production preparation

Read the installed versions and confirm the exact candidate's ABI and
checksums. Record service paths, installed plugins, named Live TV settings and
existing tuners/providers. With owner approval, create verified backups of
configuration, plugin files and related Live TV settings. Plan consistent
backups of server state according to Jellyfin's supported procedure.
Schedule installation and any approved server restart; verify the service,
channels, guide, playback and resource usage immediately afterwards.

## Rollback

Remove the plugin through the supported administrator workflow, stop only
the approved target and restore the verified configuration and plugin
backup. Remove only the plugin-owned tuner/listings entries if required.
Restore unrelated tuners and providers from the recorded preflight values,
then start Jellyfin and verify health, plugin inventory and the existing
libraries. Preserve media, backups and plugin state until validation.

The isolated 0.2.0.4 to 0.2.0.6 rollback restores the prior
`pseudotv/lineup.json` and `pseudotv/lineup.backup.json` while the
server is stopped, then reinstalls the verified former ZIP from the
staged catalogue. The rollback fixture verifies the complete prior
configuration. The candidate-only channel edit, subtitle and graphic
watermark settings were absent after rollback. Restore
the pre-upgrade files before running an older binary against a newer lineup
schema. See [exact qualification evidence](qualification-0.2.0.6.md).

## Public production previews

Use the release workflow's manual **Run workflow** control and provide the
exact qualified source commit and four-part version. Select draft creation.
Check that the draft targets that source and that its ZIP, SHA-256, Jellyfin
MD5 and SBOM match the verified local artifacts. Prepare public notes and
publish the draft as a prerelease after production approval and verification.

Verify the ZIP through its public GitHub Releases download URL before
adding the version to `main/manifest.json`. The catalogue uses the permanent
GUID, the tested target ABI and the MD5 of the published archive. The
separate SHA-256 asset provides a stronger manual integrity check. The
optional `imageUrl` points to original project artwork. Use a clean isolated
server to install and remove the plugin from the actual public repository.
Record the tagged source independently from subsequent documentation and
catalogue commits.

If the executable needs a repair after publication, issue a new version and
preserve the previous versioned asset. Keep future release publication
manual.

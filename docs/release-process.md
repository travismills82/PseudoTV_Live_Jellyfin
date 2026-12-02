# Release process

Keep changes on `develop` or a feature branch until qualification and owner
approval. CI builds and tests source. The manual build workflow creates
artifacts. The release workflow is manually dispatched and creates a draft
with immutable versioned ZIP and checksum candidates. It prepares a
catalogue manifest with the package URL and Jellyfin checksum. Catalogue
publication and stable release publication require explicit owner approval.

Before asking for approval, verify the reproducible build, automated tests,
security, actual catalogue install/upgrade/removal, streaming, compatible
clients, benchmark results and a completed 24-hour playback run. Record
all untested, blocked and failed cases in [progress](progress.md).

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

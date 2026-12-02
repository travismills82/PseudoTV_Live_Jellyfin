# Troubleshooting

- **No PseudoTV channels.** Verify native TV is enabled, shared libraries are
  selected and the scheduled items are visible to every enabled Jellyfin
  account. Open the administrator preview, then refresh Jellyfin's guide.
- **Guide shows scheduled programming.** The plugin defaults to neutral
  channel and programme details. See [security](security.md) for rich guide
  metadata and Jellyfin caching behavior.
- **An old page cannot save.** Reload after a revision conflict, review the
  newer settings and apply the intended edits.
- **A station slate appears.** Check whether the scheduled media is missing
  or inaccessible, and check sanitized stream diagnostics and FFmpeg status.
- **Hardware mode falls back.** Verify FFmpeg drivers and the Jellyfin user
  account's read/write permissions on the configured device. Reproduce the
  probe from the isolated environment.

See [development](development.md) for evidence to include in a bug report.

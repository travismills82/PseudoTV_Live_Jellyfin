# Hardware acceleration

Select Software, Vaapi, QuickSync, Nvenc or Amf in the plugin settings.
The plugin uses the Jellyfin FFmpeg installation. VA-API and QSV use the
render device from Jellyfin's encoding configuration, with
`/dev/dri/renderD128` as the Linux default when none is configured.

The plugin runs an actual encode probe before using the selected accelerator
for playout. It caches probe outcomes for bounded intervals. A failed probe
selects software, and a failure after start retries the remaining media in
software before falling back to a slate where needed.

The Intel host passed the software and VA-API controlled transport fixtures.
See [compatibility](compatibility.md) and [progress](progress.md) for runtime
verification scope.

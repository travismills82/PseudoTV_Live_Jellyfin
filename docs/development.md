# Development

Work on `develop` or a feature branch. For the native integration target,
install the Jellyfin 12.4.0 server and Web builds and Jellyfin FFmpeg 8 through
the host's normal development environment. Scripts use a separate local
instance and check its PID and listener before conducting operations.

```sh
scripts/setup-dev.sh
scripts/build.sh
scripts/test.sh
scripts/install-local.sh
scripts/start-test-server.sh
scripts/test-integration.sh
scripts/test-streaming.sh
scripts/test-streaming.sh --native
scripts/stop-test-server.sh
```

The script defaults use the package-managed Jellyfin binaries and port 18096.
Set `PSEUDOTV_DOTNET`, `PSEUDOTV_JELLYFIN`, `PSEUDOTV_JELLYFIN_WEB`,
`PSEUDOTV_FFMPEG`, `PSEUDOTV_FFPROBE` or `PSEUDOTV_TEST_PORT` for a
different local environment. Generated test inputs and server files live in
the ignored `.test-server` directory. Place builds and diagnostic captures
under the ignored `.artifacts` directory.

Run `PSEUDOTV_TEST_ACCELERATION=Vaapi scripts/test-streaming.sh` to exercise
the hardware fixture. Use `scripts/validate-release.sh` for build, unit and ZIP
validation. Review [development progress](progress.md) for runtime gates.

For bugs, report the exact commit or plugin version, Jellyfin version, client,
steps and relevant redacted logs in the GitHub issue tracker. Include a
synthetic fixture or generic programme details when reproducing a media
problem. For code contributions, add deterministic regression coverage for
affected behavior and document the tested Jellyfin version.

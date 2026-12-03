# Testing

`scripts/test.sh` runs deterministic unit tests for schedules, calendars,
filters, Autotune, exports and Kodi migration. Add
`--collect 'XPlat Code Coverage' --results-directory .artifacts/coverage` for
coverage artifacts.

On the isolated server, `scripts/test-integration.sh` prepares generated
media and checks native registration, saved state, migration, exports and
guide population. `scripts/test-streaming.sh --native` opens concurrent
authenticated streams and checks authorization, continuity and cleanup.
Run `scripts/test-streaming.sh` for decoded software transport fixtures or
set `PSEUDOTV_TEST_ACCELERATION=Vaapi` for the hardware fixture.

The browser test uses Playwright and an independent temporary Chromium
profile. Set `PSEUDOTV_BROWSER_PYTHON` to an environment containing Playwright
and `PSEUDOTV_CHROME` if needed, then run `scripts/test-browser.sh`. The
catalogue test uses two packaged versions and starts a second localhost
listener for the fixture repository. Run `scripts/test-catalogue.sh` with
the two package directories only on the isolated instance.

Use `scripts/test-fillers.sh` and `scripts/test-recording.sh` for native
post-roll and DVR tests. Use `scripts/test-recovery.sh` for a missing
source and terminated FFmpeg worker, and `scripts/test-native-hardware.sh`
for Intel VA-API selection and software fallback. The isolated
`scripts/test-graphics.sh` and `scripts/test-live-subtitles.sh` fixtures
verify real rendered output and enforce the corresponding authorization
limits. The native integration script also exercises Kodi preview,
apply and rollback.

The physical Android timing probe and synthetic fixture are documented in
[playback accuracy](playback-accuracy.md). The optional Android
presentation fixture adds an original graphic, poster and text subtitle
only to generated assets in a separately verified isolated server.
Use its `--restore` mode after completing the capture. The temporary
viewer helper limits the test account to the shared synthetic libraries.

The 24-hour gate is DEFERRED. Preserve the stopped historical runs.
The decoded HLS probe accepts an explicit short duration in seconds and
an exact installed ZIP. It records playback and cleanup on an independent
isolated fixture. [Endurance evidence](endurance.md)

See [progress](progress.md) for PASS, FAIL, BLOCKED, NOT TESTED and DEFERRED results.

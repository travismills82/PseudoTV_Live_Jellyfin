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
post-roll and DVR tests. Use `scripts/test-recovery.sh` for a missing source and terminated FFmpeg
worker, and `scripts/test-native-hardware.sh` for validated VA-API selection
and software fallback on the Intel test machine. Run `scripts/test-endurance.sh`
for the continuous 24-hour native MPEG-TS test. Its evidence records the
requested duration, start and finish time, bytes, worker count and cleanup.

See [progress](progress.md) for PASS, FAIL, BLOCKED and NOT TESTED results.

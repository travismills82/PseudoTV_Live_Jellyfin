# Instrumented playback accuracy

The accuracy fixture adds three native Live TV channels to a dedicated
isolated Jellyfin server. Channel 871 sequences a movie and a television
episode. Channel 872 adds a post-roll bumper to that sequence. Channel 873
loops the movie. The source set includes H.264, HEVC, AAC, AC-3 and MP3 at
three raster sizes and frame rates. The source clock is visible on each
picture and readable by machine at 30 ticks per second. A flash and
100 ms audio cue start on each whole source second. The cue frequency
cycles through 800, 1000, 1200 and 1400 Hz.

Start and bootstrap a dedicated loopback test instance using
[development setup](development.md). Use a free isolated port and
keep the fixture separate from any active qualification run. Install
the candidate ZIP in its test plugin directory. Then run:

```bash
export PSEUDOTV_TEST_PORT=18596
scripts/test-playback-accuracy.sh --setup
scripts/test-playback-accuracy.sh 30 /path/to/qualified-plugin.zip
```

Setup registers synthetic libraries, publishes the three instrumented
channels, and sets their server profile to software H.264/AAC at
640×360 and 30 fps. The probe verifies the two installed assemblies
against the specified ZIP. The local evidence file is
`.test-server/playback-accuracy.json`. It stores the ZIP digest, assembly
digests, resolved channel/clip combination, measurement per attempt,
and median, nearest-rank 95th percentile and maximum.

## Host timing methodology

The probe opens Jellyfin's native stream reservation and reads native
MPEG-TS. The primary expected source position comes from the plugin's
schedule and UTC at the start of the transport request. The first visibly
decoded clock and source ID establish the actual position. For a request
that straddles a programme boundary, the matching slot is selected by
the encoded source ID and proximity to the request. The signed error
uses that slot's UTC and source offset. This measures programme
positioning at the tune boundary.

The host records transport startup separately from decoder output.
Switch time includes both the PlaybackInfo and reservation requests.
The first audio measurement uses the first decoded audio frame, which
can contain silence. Differences between due wall-clock position and
programme clock at first decode include buffering and decode latency
of the fixture path.

The probe measures A/V skew from the decoded presentation times of
whole-second visual clocks and matching audio cue onsets within
450 ms. The one-second cue cadence does not distinguish a shift of
one whole second from a correctly timed cue. The cue's distinct
frequency within each four-second cycle permits that check with a
separate audio capture. Programme-transition gaps record both decoded
video PTS and the host's received-frame monotonic clock. The full run
additionally targets movie-to-episode, movie-to-bumper and
bumper-to-episode transitions. These measurements apply to the host
decoder and native transport.

## Preserved 0.2.0.2 host baseline

The exact 0.2.0.2 rollback ZIP, SHA-256
`d0a23db46a86501fd064aabed9af1870112b2a63c12775ef141b5689976a3dd5`,
passed 30 native MPEG-TS tune attempts on the isolated Jellyfin 12.4.0
software fixture. The readings covered the movie, television episode
and bumper from 0.000 to 21.333 seconds into the source. The programme
positioning target for this run was an absolute error of 2 seconds or
less.

| Measurement | Samples | Median (ms) | P95 (ms) | Max (ms) |
|---|---:|---:|---:|---:|
| Absolute programme position error | 30 | 54.3 | 94.9 | 114.3 |
| Transport request to first bytes | 30 | 128.1 | 279.1 | 298.4 |
| Transport request to first decoded video | 30 | 544.9 | 714.1 | 750.1 |
| Transport request to first decoded audio | 30 | 545.0 | 714.7 | 750.2 |
| Switch request to first decoded video | 30 | 623.7 | 807.2 | 984.8 |
| Schedule-to-first-marked-frame delay at host decoder | 30 | 496.9 | 655.3 | 662.5 |
| Absolute A/V cue skew | 109 | 33.2 | 59.7 | 66.9 |
| Video presentation timestamp gap across programme changes | 8 | 83.3 | 100.0 | 100.0 |

In explicit transition probes, the decoded video timestamp gap was
33.3 ms for movie-to-bumper, 66.7 ms for bumper-to-episode, and
66.7 ms for movie-to-episode. The isolated fixture reported zero
reservations, active readers and FFmpeg workers after playback
cleanup. These are observations of the host transport and decoder.

## Physical Android evidence

Use the official Android app with the same isolated fixture. Store
the exact APK app version, candidate ZIP SHA-256, device model, and
host and device timing source with the captured measurements. For an
ADB screenshot containing letterboxing, supply the full video content
rectangle measured in screenshot pixels:

```bash
adb exec-out screencap -p > playback.png
python3 tests/PseudoTV.IntegrationTests/accuracy_markers.py \
    screenshot playback.png /usr/lib/jellyfin-ffmpeg/ffmpeg \
    --crop WIDTHxHEIGHT+X+Y
```

The parser returns a clip ID and source position. A screenshot marks
the acquisition window of one displayed frame. To measure the first
displayed frame, frame-by-frame transition gaps and client buffering,
capture the device output on a shared timebase and record the tap
or interruption boundary on that timebase. For measured first audio
and A/V sync, also capture the device audio on the same timebase.
With separate capture paths, calibrate their relative offsets using
a simultaneous audio/video reference. Use the marked clip and source
position to compare Android's presentation delay with the independent
host tune-position measurement.

## Physical Jellyfin Android timing

Use the stock Jellyfin Android app and the same three synthetic channels on
an isolated instance. Confirm Android is displaying the three fixture Play
buttons at stable locations and connect the test port with USB reverse.
Take the button centers from the native accessibility hierarchy. Use the
official scrcpy USB recorder with screen and audio mirroring and FFmpeg
from the isolated Jellyfin installation. The optional measurement tools
stay outside the plugin bundle and the Android app remains unmodified.

```bash
adb -d reverse tcp:18196 tcp:18196
python3 tests/PseudoTV.IntegrationTests/android_accuracy.py \
  "$PWD/.test-server" 18196 /path/to/scrcpy \
  /usr/lib/jellyfin-ffmpeg/ffmpeg /usr/lib/jellyfin-ffmpeg/ffprobe \
  "$PWD/.artifacts/android-qualification/run" 597,1162 1264,1163 593,2095 \
  --attempts 30 --long --package /path/to/exact-plugin.zip
```

The example coordinates are for the fixture layout on the 1440×3120
portrait OnePlus 7 Pro. Read the actual buttons before running. Start a
new evidence directory for each run. The probe verifies the DLL bytes
from the ZIP against the installed files.

The measurements use first decoded video with a valid source barcode,
first audible fixture tone, the captured time difference between source
flashes and tones, and device presentation intervals at transitions.
The audio metric can vary by up to the one-second marker interval
because the fixture deliberately alternates short tones with silence.
The source clock captured in an Android screenshot aligns the mirrored
timestamps with the host tune event. The report includes the uncertainty
from this screen capture and the USB tap round trip. The position reports
compare the first presented source clock with scheduled positions at
both tune and display. The latter incorporates HLS buffering and
device presentation latency.

The 0.2.0.3 and 0.2.0.4 profiles used for these measurements
normalized to H.264/AAC without captions. See [live subtitles](live-subtitles.md)
for the later opt-in renderer and its separate qualification fixture.

[Official scrcpy recording and audio documentation](https://github.com/Genymobile/scrcpy/blob/v5.0.1/doc/audio.md)

## Exact 0.2.0.3 host run

The native MPEG-TS probe passed 30 tunes at source positions 0.533–21.600
seconds and three targeted movie, episode and bumper transitions. The
installed package digest was
`da7385d81b9aa16d200c3555f428311bf0fd815e384ee44db4dfb5e52e69edf9`.

| Host-native measurement | Median ms | p95 ms | Maximum ms |
|---|---:|---:|---:|
| Absolute programme position error | 56.5 | 96.0 | 179.6 |
| Transport request to first byte | 145.3 | 352.5 | 371.7 |
| Transport request to first decoded video | 562.2 | 687.3 | 761.1 |
| Transport request to first decoded audio | 562.8 | 687.9 | 761.7 |
| Switch request to first decoded video | 658.6 | 944.1 | 1228.4 |
| Absolute A/V marker skew (110 matched cues) | 32.1 | 64.9 | 66.7 |
| Video timestamp gap at transition | 66.7 | 100.0 | 100.0 |

The targeted movie-to-episode and movie-to-bumper transitions each
measured 66.7 ms. Bumper-to-episode measured 100.0 ms. This was an isolated
host decoding run. The physical Android HLS path has its own measurements.

## Exact 0.2.0.3 physical Android run

All 30 attempts produced valid visible source clocks and audio cues on
a USB-connected OnePlus 7 Pro running official Jellyfin Android 2.7.3.
The application tuned channels 871–873 repeatedly, including movie,
episode and bumper sources. The first displayed source clocks ranged
from 0.267 to 20.800 seconds.

| Android measurement | Samples | Median ms | p95 ms | Maximum ms |
|---|---:|---:|---:|---:|
| Play tap to first valid displayed video | 30 | 7097.3 | 8887.7 | 9134.3 |
| Play tap to first audible fixture cue | 30 | 7522.4 | 9402.7 | 9851.3 |
| Absolute source-position error at tune time | 30 | 660.3 | 1955.3 | 2182.6 |
| Absolute difference from live schedule at first display | 30 | 6483.8 | 6951.7 | 7106.0 |
| Absolute A/V marker skew | 185 | 63.0 | 110.0 | 123.0 |
| Gap between marked frames at a transition | 9 | 68.0 | 70.0 | 70.0 |
| Host-to-screen timing anchor uncertainty | 30 | 571.8 | 715.4 | 885.2 |

One source-position observation exceeded two seconds. The measured host
MPEG-TS error was substantially smaller. The HLS playlist waits for six
seconds of complete fragments at startup. The Android screen presents
content from that buffered window, and the difference from the live
schedule includes this buffering. The exact device run establishes
tune-time positioning and shows the distinct live-display delay.

Raw evidence is under
`.artifacts/android-qualification/exact-0.2.0.3/`. The recorder files
contain generated media only and stay outside the Git repository.

### Android session recovery and authorization

A separate run held the official app in playback for 123.94 seconds.
The playhead advanced across 25 samples from two marked programmes.
Landscape fullscreen displayed. The application resumed in 1.89 seconds
after backgrounding. Removing the test-only USB reverse for 18 seconds
interrupted transport. Restoring it resumed advancing playback in
6.87 seconds without manual retuning.

A temporary standard account with restricted libraries used stock Android
Quick Connect to sign in. Its Recordings view had no accessible entries.
The test removed Live TV permission while an HLS channel played. The
fixture returned to zero producer processes and readers in 1.37 seconds.
The last advance seen on the phone was 6.45 seconds after the permission
change, consistent with the client playing previously received data. A
subsequent tune attempt from the cached channel grid produced no picture
and opened no producer.

### Native mid-roll capture

The isolated mid-roll test uses a 76-second marked feature and an
eight-second marked bumper. It tunes into the feature five seconds
before the planned break and decodes the feature, bumper and remaining
feature from one native MPEG-TS session. The exact 0.2.0.3 run started at
the measured 55.7-second source position and resumed the same feature
at 60.000 seconds. The test stores the observed PTS interval and source
clocks in the synthetic fixture's `midroll-evidence.json`.

Run it after the accuracy fixture setup on a fresh isolated test instance.

```bash
python3 tests/PseudoTV.IntegrationTests/midroll.py \
  "$PWD/.test-server" "$PSEUDOTV_TEST_PORT" /usr/lib/jellyfin-ffmpeg/ffmpeg
```

## Exact 0.2.0.4 host run

The exact 0.2.0.4 package passed 30 native MPEG-TS tunes and explicit
movie-to-episode, movie-to-bumper and bumper-to-episode checks. The
host tested the software profile using an independent local Jellyfin
12.4.0 process and generated sources.

| Measurement | Median ms | P95 ms | Maximum ms |
|---|---:|---:|---:|
| Absolute source position error | 68.4 | 145.3 | 631.4 |
| Transport request to first bytes | 161.3 | 342.2 | 995.4 |
| Transport request to first decoded video | 570.1 | 741.7 | 1,370.9 |
| Transport request to first decoded audio | 571.8 | 741.7 | 1,376.7 |
| Switch request to first decoded video | 696.2 | 952.7 | 2,161.7 |
| Absolute A/V marker skew (109 matched cues) | 39.7 | 60.7 | 65.5 |
| Video timestamp gap at programme transition | 83.3 | 100.0 | 100.0 |

The longest tune occurred on a busy shared host. Playback source
position stayed within the two-second limit on every attempt.
The physical Android timings apply to the preserved 0.2.0.3
checkpoint. [Exact candidate record](qualification-0.2.0.4.md)

## Exact 0.2.0.4 and 0.2.0.6 Android measurements

The official Jellyfin Android app 2.7.3 ran on the OnePlus 7 Pro.
The same synthetic media clocks and native HLS path distinguish
source positioning from the player's delivery delay.

| Exact package and run | Tunes with picture and audio | Median first picture | Median source position error | P95 source position error | Median live display delay |
|---|---:|---:|---:|---:|---:|
| 0.2.0.4, loaded development host | 30 of 30 | 9.78 s | 2.02 s | 3.15 s | 7.61 s |
| 0.2.0.6, quieter host, captions and graphics enabled | 9 of 9 | 7.04 s | 0.55 s | 0.75 s | 6.48 s |

Host acquisition uncertainty was 0.94 seconds median for 0.2.0.4
and 0.54 seconds for 0.2.0.6. The loaded-host run exceeded the
two-second Android position target. The smaller exact-candidate run
met it. These runs use different host loads and do not establish a
performance improvement caused by the new features. The exact 0.2.0.4
standalone host probe separately passed the source positioning target.

[0.2.0.4 results](qualification-0.2.0.4.md) · [0.2.0.6 results](qualification-0.2.0.6.md)

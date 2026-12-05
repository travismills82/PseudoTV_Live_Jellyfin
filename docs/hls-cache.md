# Bounded HLS on Jellyfin 12.4.0

PseudoTV routes native Live TV HLS negotiation for its own channels to an on-demand, viewer-bound HLS session. The same channel clock and supervised FFmpeg transport used for MPEG-TS feed a stream-copy fMP4 muxer. This keeps the plugin’s generated HLS data outside Jellyfin’s general transcode cache and adds no second video encode. Direct MPEG-TS and the separately controlled native recorder keep their existing streaming paths.

The native HLS request must belong to the authenticated viewer that reserved the Live TV stream. Child playlists and fragments use Jellyfin’s current `ApiKey` playback authentication convention and recheck the owner’s Live TV and source access. Responses carry `private, no-store`. A permission change can cancel active reads and invalidates subsequent requests. Media already delivered to a client remains outside the server’s control.

## Cache settings

| Setting | Default | Accepted range |
| --- | ---: | --- |
| Media fragments in the rolling playlist | 10 | 5–30 |
| Retention after a fragment leaves the playlist | 20 s | 10–120 s |
| Idle HLS session timeout | 25 s | 10–120 s |
| Cleanup interval | 2 s | 1–30 s |
| Per-channel storage limit | 256 MiB | 8–4096 MiB |
| Global storage limit | 1024 MiB | At least the channel limit, up to 16384 MiB |
| Minimum available disk space | 512 MiB | 64–131072 MiB |

The playlist preserves at least three target durations before expiring older fragments. Active fragment readers keep their files pinned and charged to the byte budget. Cleanup removes expired fragments and plugin-owned orphan files. The cache uses an instance lock, scoped filenames and owner-only UNIX permissions. New sessions reserve space up front and receive HTTP 503 when space is unavailable. A running muxer can also end when an unexpected output rate exceeds the configured limit. The worker removes its own files when it exits, subject to outstanding reads.

Starting with 0.2.0.17, an HLS programme encoder that stops emitting transport
packets for four seconds gives way to the generated station slate. The slate
keeps the same playlist during the remainder of the affected programme. A
subtitle or hardware retry is skipped for a stalled HLS input so the slate
can start promptly. The muxer waits up to 30 seconds for a fragment after
initialization. Native MPEG-TS and DVR retain their 15-second encoder timeout.

Disable bounded HLS in the dashboard if a client requires a different transport. The plugin closes its native HLS negotiation when the setting is disabled. Compatibility depends on whether the individual client can use direct MPEG-TS.

## Verification

`scripts/test-hls.sh` uses synthetic media on the isolated server and records measurements in `.test-server/bounded-hls-results.json`. `scripts/test-streaming.sh` decodes stream-copied fMP4 generated across codec and slate transitions. Unit tests cover ownership, stale files, leases, per-channel and global limits, and insufficient free disk space. The media format follows the FFmpeg fMP4 muxer and HLS playlist structure. [FFmpeg formats](https://ffmpeg.org/ffmpeg-formats.html#Fragmentation) · [RFC 8216](https://www.rfc-editor.org/rfc/rfc8216)

`scripts/test-recovery.sh --hls` pauses a synthetic programme's encoder on
the isolated instance and decodes media from the original playlist after
the stall. It also checks worker cleanup when the viewer disconnects.

The 38-second isolated qualification served the initial media playlist in 6.48 seconds. The sequence reached 48 while the cache held at most 19 fragments and 3,311,815 bytes. The final ten samples ranged from 3,129,938 to 3,308,018 bytes with a 16 MiB channel limit, 32 MiB global limit, 8-fragment playlist and 10-second retention. Native Jellyfin’s transcode cache had no new files during this run. The fixture denied wrong-user and unauthenticated access, denied new requests for retained media after Live TV permission revocation, and observed zero media bytes or active playlists after revocation and inactivity. This short run exercises steady cache retention. The owner has deferred the 24-hour run for current qualification. The official Jellyfin Android app is the required physical client.

Stock Jellyfin Web 12.4.0 received decoded video and reached two seconds of playback in 9.87 seconds from the Play action. Playback passed 25 seconds across a scheduled boundary. A captured frame shows the synthetic programme’s burned-in timecode. The AVC codec declaration comes from the actual initialization segment. The muxer waits for AAC decoder configuration before writing its initialization segment, and the software streaming fixture checks that decoder data is present. Use the exact candidate and official Android app to qualify mobile playback and recovery separately.

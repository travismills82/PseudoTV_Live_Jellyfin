# Troubleshooting

- **No PseudoTV channels.** Verify native TV is enabled, shared libraries are
  selected and the scheduled items are visible to every enabled Jellyfin
  account. Open the administrator preview, then refresh Jellyfin's guide.
- **Guide shows scheduled programming.** The plugin defaults to neutral
  channel and programme details. See [security](security.md) for rich guide
  metadata and Jellyfin caching behavior.
- **The Android TV or Fire TV guide returns to an earlier time after playback.**
  Back out to Jellyfin Home and reopen Live TV → Guide to jump to the current
  time. Jellyfin for Android TV 0.19.0 includes the upstream guide refresh fix,
  so update the TV app from your device's usual app store if it is older. The
  client controls the guide timeline. On 0.19.0 or later, fully close and
  reopen Jellyfin on the TV if the timeline is still stale after returning to
  the guide. If it recurs, record the TV model, app version and steps used to
  return to the guide. [Original report and workaround](https://github.com/jellyfin/jellyfin-androidtv/issues/440) ·
  [Android TV 0.19.0 release notes](https://github.com/jellyfin/jellyfin-androidtv/releases/tag/v0.19.0) ·
  [Client guide refresh code](https://github.com/jellyfin/jellyfin-androidtv/blob/v0.20.1/app/src/main/java/org/jellyfin/androidtv/ui/livetv/LiveTvGuideFragment.java#L221-L265)
- **Live TV has no subtitle or audio track menu.** Enable [live text captions](live-subtitles.md)
  in PseudoTV. The [live audio language](streaming.md#live-audio-language)
  comes from your Jellyfin playback preferences starting with 0.2.0.16.
  Reopen the channel after changing either preference.
- **An old page cannot save.** Reload after a revision conflict, review the
  newer settings and apply the intended edits.
- **A station slate appears.** Check whether the scheduled media is missing
  or inaccessible, and check sanitized stream diagnostics and FFmpeg status.
- **Hardware mode falls back.** Verify FFmpeg drivers and the Jellyfin user
  account's read/write permissions on the configured device. Reproduce the
  probe from the isolated environment.

See [development](development.md) for evidence to include in a bug report.

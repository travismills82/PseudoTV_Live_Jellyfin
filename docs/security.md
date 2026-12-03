# Security

Administrative APIs require Jellyfin's elevation policy. Native playback
checks the current authenticated user's Live TV and media playback
permissions. The tuner API uses a shared lineup. It supplies no viewer
identity at channel discovery or background tuner calls. Programme media
must belong to configured shared libraries and be visible to every enabled
Jellyfin account. HTTP playback retains the identity of the viewer who
opened the stream.

Jellyfin stores neutral guide items. Rich fields are projected at request
time after source and audience checks. Folder allowlists qualify for rich
metadata only when they cover every configured broadcast library. Rating,
tag and blocked-folder rules retain the neutral-guide default. Native images use synthetic Live TV
IDs and tags scoped to the viewer's Jellyfin session. Browser images use a
same-origin, short-lived authorization cookie. See [artwork](artwork.md)
for authorization, fallback and the boundary with unrelated Jellyfin
library image routes.

MPEG-TS reservations belong to a single viewer. HLS authenticates each
playlist, initialization fragment and segment request and checks the
current permissions and associated source access. Protected responses
carry no-store caching directives. Data already downloaded or buffered on
a client remains available to that client. External playlist and guide
exports are administrator-only and disabled by default. The exported URLs
contain no authentication material.

The internal native recorder transport accepts one reader, requires the
ephemeral loopback URL and rejects nonloopback or forwarded requests.
Client-facing media-source responses omit this URL. Isolated FFmpeg logs
can include the internal loopback URI, so retain server logs privately and
sanitize them before sharing.

The library index and migration resolve Jellyfin item IDs from known
sources. FFmpeg launches use structured arguments, a format allowlist and
restricted file protocols. XML import disables DTD processing. See
[automation](automation.md) for the locked NuGet advisory scan, package
validation and CycloneDX inventory.

## Native recordings

Recordings are disabled by default. An administrator can enable individual
timers for PseudoTV channels using a dedicated, restricted native DVR
library. Setup requires an explicit choice of Jellyfin's DVR recording
path as documented in [configuration](configuration.md). Other tuners
may use that global setting, so review it before enabling the feature.
The plugin checks access to virtual libraries overlapping the recording
root and rejects symlink ancestors.

An individual timer belongs to the Jellyfin administrator group. PseudoTV
requires a current enabled administrator account with Live TV playback
permissions and unrestricted library, channel and parental access. API keys
and standard users with delegated Live TV management do not satisfy that
request policy. Downloads, direct recording playback and management use
this policy alongside Jellyfin's native handling. A protected file
response rechecks the current account once per second and closes if its
access is revoked. Bytes already downloaded or buffered remain available
to the client.

The native DVR worker receives the timer and its channel. Its tuner-open
call supplies the channel without the scheduling user's identity, and
Jellyfin's finished item does not retain the source identity and rights
for every programme clip in the file. Administrator-group ownership and
the unrestricted-reader policy therefore apply to past recordings as well
as new ones. Existing recordings remain administrator-group assets when
an administrator leaves that group. Per-user ownership and PseudoTV
series timers are unsupported by this integration. PseudoTV closes native
legacy HLS playback for its dedicated recordings because that route cannot
provide the same reader checks.

When an authorized user requests native playback for a completed MPEG-TS
recording, the plugin maps the Android profile's `mpegts` spelling to
Jellyfin's `ts`. The plugin reads indexed audio tracks before the alias
can add direct-play eligibility because Jellyfin can skip audio codec
checks on transport streams without a default track. Native planning
still applies the client requirements. Jellyfin serves compatible files
through its guarded static video endpoint with byte ranges. Clients that
require DVR transcoding remain unsupported.

Every recording starts with the current opt-in, dedicated directory and
library access checks. At least one unrestricted administrator must
remain eligible. The tuner rechecks recording and shared source access
during capture. Deactivating recording or making the recording library
accessible to a standard account prevents a pending writer from starting
and stops an active writer. When an airing source stops being accessible
to the shared audience, the writer stops serving that source. A stopped
recording can leave an administrator-protected partial file.

## Release qualification

The isolated tests use synthetic content, known test IDs and temporary
administrator, authorized, restricted, parental, disabled and anonymous
identities. The native recording test covers creation, administrator-group
cancellation, completed recording deletion, concurrent authorized live
viewing, Android-profile negotiation, protected static byte-range playback
and downloads, and policy changes before,
during and after capture. It also checks that revoking Live TV access
closes the affected administrator's active recording response while the
recorder and an authorized viewer continue. See
[qualification](qualification.md) for package-specific results.


## Live subtitles

Live text captions are part of the authorized video stream. The renderer
opens an indexed text track from the same authorized local media source. It has no separate subtitle endpoint. Eligible sidecars must be in the
same folder and named for the media item. Symlink sidecars, network paths
and arbitrary configuration paths are excluded. Subtitle extraction,
working files and playback caches remain bounded. A caption-bearing HLS
fragment requires the same valid viewer session and current play
permission as an uncaptioned fragment. [Live subtitles](live-subtitles.md)

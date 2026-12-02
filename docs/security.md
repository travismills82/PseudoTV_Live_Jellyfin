# Security

Administrative APIs require Jellyfin's elevation policy. Native playback
checks the current authenticated user's Live TV and media playback
permissions. The tuner API uses a shared lineup. It supplies no viewer
identity at channel discovery or background tuner calls. Programme media
must belong to configured shared libraries and be visible to every enabled
Jellyfin account. HTTP playback retains the identity of the viewer who
opened the stream.

Jellyfin stores neutral guide items. Rich fields are projected at request
time after source and audience checks. Native images use synthetic Live TV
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

The individual timer belongs to administrator-managed Jellyfin DVR.
Standard users with generic Live TV management rights cannot control
these recordings. The plugin gates protected recordings along native DVR
and item routes. Administrator raw downloads and direct media can use
Jellyfin's restricted item access. Jellyfin's legacy HLS recorder playback
path cannot provide the same owner checks. PseudoTV closes that HLS path
for files in its dedicated root. Per-user and recurring series recording
remain open.

## Release qualification

The isolated tests use synthetic content, known test IDs and temporary
administrator, authorized, restricted, parental, disabled and anonymous
identities. See [qualification](qualification.md) for the exact scopes
that have passed and the authorization cases still open.

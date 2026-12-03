# Live TV artwork

Turn on **Publish programme metadata** and explicitly select the libraries eligible for shared Live TV. Jellyfin's tuner does not identify the requesting user. PseudoTV therefore checks the source against the shared libraries and every enabled Jellyfin account. Artwork follows the same conservative policy as programme metadata.

## Selecting artwork

- To assign an existing logo, edit the channel's **Logo item ID**. Use an item from an eligible library. Use Jellyfin's item image editor to upload your own logo. Available images are checked in Logo, Primary and Thumb order.
- A channel dedicated to one collection or series can use its logo or cover when the source item is eligible under the shared-library policy. Autotune uses source artwork only for dedicated channels.
- A selected Jellyfin-managed public playlist can supply its own logo or cover while its owner is enabled and every enabled account can see it. It must have one to 128 direct item links, all in permitted shared libraries.
- Broad stations receive a transparent PNG labeled with the channel name. The badge uses the channel number if its lettering cannot represent the name. Clear an older automatic logo in the editor to use the new badge.
- Programme details use movie covers or episode thumbnails. Eligible series artwork fills missing episode artwork. Programme backdrops, thumbnails, and title logos are exposed when available. A missing primary image receives the generated channel artwork.
- Library images must be local PNG, JPEG or WebP files. Source files are limited to 16 MiB and 5,000 pixels per dimension. Remote images need to be downloaded through Jellyfin's metadata system before PseudoTV can use them.

## Native requests and access changes

Jellyfin's existing item image routes serve the artwork. PseudoTV checks current session, Live TV policies, channel and programme identity, and source eligibility each time an image is requested. It uses Jellyfin's image processor and its derivative cache for eligible library images. Live TV items keep their neutral stored metadata, and the plugin does not make permanent copies of source artwork. Changed files receive new scoped image tags. Responses use `Cache-Control: private, no-store` and can return `404` when access changes. Media already downloaded or held in client memory cannot be recalled.

When Jellyfin Web loads its guide or programme details with native authentication, PseudoTV issues a short-lived HTTP-only cookie restricted to the `/Items` path. The cookie and the image tag must match to authorize a stock image request that omits an authorization header. The cookie is restricted to the current Jellyfin session and cannot authenticate other actions. A native client can use Jellyfin authentication directly on an image request. A client that sends neither native credentials nor the scoped browser grant cannot load the artwork. Sign-out, session removal, and viewer policy changes apply to subsequent requests.

Jellyfin's own recording presentation determines what artwork appears on saved recordings. Recording classification, permissions, and playback follow the recording rules for the target Jellyfin version.

Library item images served under their original item IDs follow Jellyfin's own image endpoint policy. Native PseudoTV clients receive synthetic Live TV item IDs and scoped tags for projected library artwork. The stock Web guide uses channel logos in the channel column and shows a programme's poster in its detail view.

## Verification

Run `scripts/test-artwork.sh` against the isolated synthetic test instance after it has a native test channel. This exercises native route authorization, scoped image tags, revocation, changed and missing art, logo rendering, programme posters and backdrops. Set `PSEUDOTV_TEST_ARTWORK_WEB=1` and `PSEUDOTV_BROWSER_PYTHON` to a Python environment with Playwright and use `PSEUDOTV_CHROME` if Chrome is installed at a nonstandard path. Web tests save screenshots under `.artifacts/screenshots`.

Set `PSEUDOTV_TEST_ARTWORK_SOURCES=1` for the separate source qualification. It builds a synthetic television library from the isolated test clips, creates a native collection and playlist, verifies mixed movie and TV Autotune, and checks image selection from those sources. The playlist test reuses a known artwork URL after changes to the playlist's public status, shared-library eligibility and a viewer's access.

The Jellyfin 12.4 isolated browser fixture captured the guide and upcoming programme details with generated artwork. See the [native guide](screenshots/native-artwork-guide.png) and [programme details](screenshots/native-artwork-programme.png).

Recorded programme images and Android artwork have yet to receive dedicated runtime qualification. Browsers without same-origin cookie support need to send native Jellyfin credentials on image requests.

Jellyfin server and Web source revisions are listed in [Upstream revisions](upstream-versions.md).

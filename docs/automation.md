# Build automation and dependency evidence

The build and release workflows share the packaging job. Pushes to `develop`
and `feature/release-*` produce a development artifact without release write
permissions. The package contains the ZIP, SHA-256 and Jellyfin MD5 checksums, a
candidate manifest, a CycloneDX 1.6 inventory and generated release notes. The
checkout and package identity are recorded at the exact source commit.

Manual release dispatch runs the same validation with draft creation off by
default. An explicitly requested draft needs a write-scoped job. The candidate
manifest remains an artifact until the release and catalogue receive approval.

| Check | State | Evidence |
| --- | --- | --- |
| GitHub-hosted build and unit tests on `develop` | PASS | [CI rerun](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46951075841/attempts/2) at `fd04c5a` completed and uploaded coverage. This workflow revision did not package a ZIP. |
| Locked dependency audit on `develop` | PASS | [Audit run](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46951075765) at `fd04c5a` completed. A local NuGet include-transitive vulnerability scan reported zero advisories at that revision. |
| Manual build dispatch | BLOCKED | The authenticated `gh workflow run build.yml --ref develop` returned HTTP 404. GitHub requires the workflow file on the default branch for manual dispatch. The artifact-only branch-push trigger exercises the shared job during development. See [GitHub Actions trigger rules](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#workflow_dispatch). |
| Manual release dispatch or draft | BLOCKED | `release.yml` has the same default branch requirement. The automated branch-push build exercises its reusable package job. |
| Enhanced hosted native integration and exact hosted/local ZIP comparison | NOT TESTED | Pending a hosted run of the workflow changes. The integration fixture runs software playout, native guide and metadata checks, and synthetic streaming in an isolated localhost Jellyfin instance. |
| Workflow syntax | PASS | Pinned actionlint 1.7.12 accepted the workflow definitions. |
| SBOM format and scope | PASS | [CycloneDX 1.6](https://cyclonedx.org/docs/1.6/json/) schema validation passed for 25 components and 26 dependency nodes from the baseline 12.4 build. |

To reproduce a hosted development package locally, use a clean checkout of the
artifact's commit with the SDK selected by `global.json`. Use the release
version through `PSEUDOTV_PACKAGE_VERSION` only if the run supplied a version
override. Compare the downloaded ZIP to the local ZIP before comparing secondary
metadata. The manifest records the Git commit timestamp by default. Candidate
manifests for an isolated localhost package and for a GitHub release use
different archive URLs.

```sh
CI=true scripts/validate-release.sh
(cd .artifacts && sha256sum -c PseudoTV.Live.Jellyfin-0.1.0.0.zip.sha256)
```

The inventory hashes every bundled file and separately enumerates the locked external plugin NuGet graph. For signed
NuGet packages it preserves both the signed archive hash and NuGet's lock
content hash. The runtime's Jellyfin, ASP.NET Core and FFmpeg packages and the
project's separate test dependencies are outside the shipped ZIP inventory.
The dependency audit covers the solution's transitive NuGet packages.

The native hosted job downloads the published Ubuntu 24.04 Jellyfin server and
web packages with checksums from the official package index. It also uses the
checksum-pinned [Jellyfin FFmpeg 8.1.3 portable release](https://github.com/jellyfin/jellyfin-ffmpeg/releases/tag/v8.1.3-2).
The job unpacks all three under the runner's temporary directory and starts
the fixture on loopback with its own generated media and Jellyfin state.

## ABI compatibility probe

[Jellyfin 12.4](https://github.com/jellyfin/jellyfin/releases/tag/v12.4) was the
latest stable release when checked on December 2, 2026. The build references
`Jellyfin.Controller` and `Jellyfin.Model` 12.4.0, targets `net10.0` and publishes
a candidate manifest ABI of `12.4.0.0`.

A source snapshot of `fd04c5a` compiled with `JellyfinPackageVersion=12.3.0` and
the same SDK. This compile probe did not run Jellyfin 12.3 or build a catalogue
package. An older target would require its own locked restore, package ABI
entry and native runtime qualification. The version property supports
checking source compatibility in one project.

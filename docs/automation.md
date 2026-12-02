# Build automation and dependency evidence

The build and release workflows share the packaging job. Pushes to `develop`
and `feature/release-*` produce a development artifact without release write
permissions. The package contains the ZIP, SHA-256 and Jellyfin MD5 checksums, a
candidate manifest, a CycloneDX 1.6 inventory and generated release notes. The
checkout and package identity are recorded at the exact source commit.

Manual release dispatch runs the same validation with draft creation off by
default. An explicitly requested draft needs a write-scoped job. A feature branch
push that changes the release workflow exercises the read-only package job. The
draft job only runs on manual dispatch. The candidate manifest remains an
artifact until the release and catalogue receive approval.

| Check | State | Evidence |
| --- | --- | --- |
| GitHub-hosted build and unit tests on `develop` | PASS | [CI rerun](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46951075841/attempts/2) at `fd04c5a` completed and uploaded coverage. This workflow revision did not package a ZIP. |
| Locked dependency audit on `develop` | PASS | [Audit run](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46951075765) at `fd04c5a` completed. A local NuGet include-transitive vulnerability scan reported zero advisories at that revision. |
| Hosted build on qualification branch | PASS | [Branch push](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46955826091) at `5122d639cc050c2078cb465a6dc1582bd0dc7a74` uploaded verified ZIP, SHA-256, MD5, candidate manifest, release notes and CycloneDX inventory. |
| Manual build dispatch | PASS | [Manual build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46956147804) built the exact qualification commit and uploaded a byte-identical ZIP to the branch-push build. The workflow API initially returned HTTP 404 before the branch-push run registered the workflow. |
| Hosted native integration | PASS | [Native integration job](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46955825882/job/143729703666) compiled the qualification checkpoint and ran software playout across H.264, HEVC and a slate, native plugin loading, guide and metadata access, migration, concurrent playback and cleanup in a loopback fixture. |
| Locked dependency audit on qualification branch | PASS | [Audit run](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46955825833) completed at `5122d639`. |
| Release workflow package-only run | PASS | [Feature branch push](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46957122588) and [manual dispatch with draft creation disabled](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46957188886) both built `2ff70199acb0d67d92f72ad060b270cf0fd5526a`. Both draft jobs were skipped. The manual dispatch validated an explicit version override to `0.1.0.1`. |
| Manual draft release | NOT TESTED | Draft creation requires an explicit version and a manual dispatch with `create-draft` enabled. |
| Exact hosted and local ZIP comparison at `5122d639` | FAIL | Both builds used SDK 10.0.403. Hosted ZIP SHA-256 was `1ca3b61747a6010a0302f9cea7b85c71da3dea1004f6c5aafcbb55a52f35d59b`. Two clean local builds matched at `9ca4d733d0e3662c86fb7caf623573aa8e30c95e947300e3726c829a0d1f9db8`. All four text files matched. Each DLL differed by 72 bytes across the PE build stamp, module version identifier, debug directory stamp, portable PDB identifier and PDB checksum. All other DLL bytes matched. Recompressing the downloaded entries locally reproduced the hosted ZIP byte for byte. |
| Package verification and tamper rejection | PASS | Both `2ff7019` release workflow ZIPs matched their SHA-256 and MD5 files, CycloneDX 1.6 schema, member digests, source commit and candidate manifests. Verification rejected altered manifest MD5 and SBOM digests. `package.sh --verify` accepted a locally reproduced ZIP and rejected modified copies of its manifest and SBOM. |
| Workflow syntax | PASS | Pinned actionlint 1.7.12 accepted the workflow definitions. |
| SBOM format and scope | PASS | [CycloneDX 1.6](https://cyclonedx.org/docs/1.6/json/) schema validation passed for 25 components and 26 dependency nodes from the baseline 12.4 build. |

To reproduce a hosted development package locally, use a clean checkout of the
artifact's commit with the SDK selected by `global.json` in a private .NET
installation. Roslyn embeds the active runtime version in the portable PDB, and
the DLL stores that PDB's hash. The hosted package job uses a fresh SDK directory
so a preinstalled newer runtime cannot affect compilation. Use the release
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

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
| Exact hosted and local ZIP comparison at `5122d639` | PASS | Matching the hosted Roslyn runtime 10.0.15 on a separate local SDK installation produced an identical ZIP, CycloneDX inventory and candidate manifest. Both ZIPs have SHA-256 `1ca3b61747a6010a0302f9cea7b85c71da3dea1004f6c5aafcbb55a52f35d59b`. See the runtime difference below. |
| Package verification and tamper rejection | PASS | Both `2ff7019` release workflow ZIPs matched their SHA-256 and MD5 files, CycloneDX 1.6 schema, member digests, source commit and candidate manifests. Verification rejected altered manifest MD5 and SBOM digests. `package.sh --verify` accepted a locally reproduced ZIP and rejected modified copies of its manifest and SBOM. |
| Catalogue install, upgrade and removal of hosted packages | PASS | An isolated Jellyfin 12.4.0 instance installed the downloaded `2ff7019` workflow ZIPs at versions `0.1.0.0` and `0.1.0.1` in succession through a loopback catalogue. Each restart loaded the expected version and preserved the channel configuration. Removal retained plugin data and Jellyfin started successfully. The archives were unchanged and the test manifests used loopback download URLs. |
| Workflow syntax | PASS | Pinned actionlint 1.7.12 accepted the workflow definitions. |
| SBOM format and scope | PASS | [CycloneDX 1.6](https://cyclonedx.org/docs/1.6/json/) schema validation passed for 25 components and 26 dependency nodes from the baseline and `0.2.0.1` builds. |

## Development build 0.2.0.1

Source `297faebf15b9b459af9bb693d60efb7497a272be` targets Jellyfin
12.4.0, ABI `12.4.0.0` and .NET 10.

| Check | State | Evidence |
| --- | --- | --- |
| Hosted development packaging | PASS | [Branch push](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46960991144) and [manual dispatch](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46961049499) produced identical ZIPs, release notes, manifests and SBOMs. Both packages matched their checksum files and archive inventory. |
| Hosted unit tests and coverage | PASS | [Build and test job](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46960991106/job/143748644751) passed all 46 tests and reported 92.61% core line coverage. |
| Hosted native integration | FAIL | [Native integration job](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46960991106/job/143748643835) passed synthetic playout, HLS fragment decoding, plugin smoke, guide metadata revocation and concurrent native playback. The authorization suite reported that an active MPEG-TS response stayed open after Live TV permission was revoked. Native HLS, artwork, recording and storage suites were skipped after the failure. |
| Hosted dependency audit | PASS | [Locked restore with NuGet advisories treated as errors](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46960991145) completed at the exact development source revision. |
| Hosted package reproduced locally | PASS | SDK 10.0.403 with Roslyn running under .NET 10.0.15 reproduced the hosted ZIP, manifest and SBOM byte for byte. The ZIP SHA-256 was `b6c6a51ce6270c377e8704443cdf437ccdfd0b0c88331aa6e57fd9ccd5badad9`. |
| Local package reproduced with checksum-pinned SDK archive | PASS | A fresh extraction of SDK 10.0.403 contained only .NET and ASP.NET Core 10.0.14. A clean checkout passed all 46 unit tests and reproduced the local ZIP and SBOM byte for byte. The ZIP SHA-256 was `231ccb61ca81ceff69003afbf9c9c2d3c7875546367a31603f8a035f53a4eb88`. |
| Hosted packaging with only the SDK's bundled runtime | NOT TESTED | The checksum-pinned SDK extraction was tested locally. Hosted execution awaits the next development package run. |

The hosted setup action installed .NET 10.0.15 from the LTS channel before SDK
10.0.403, even with a fresh installation directory. The two builds differed
only in PE and PDB metadata, affecting 70 bytes in the plugin assembly and
72 bytes in the core assembly. All other DLL bytes and bundled text matched.
The package workflow now downloads the exact official Linux x64 SDK archive and
checks its pinned SHA-512 before extracting it. This keeps Roslyn on the runtime
bundled with that SDK. [Microsoft .NET 10 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json).

To reproduce a hosted development package locally, use a clean checkout of the
artifact's commit with the SDK selected by `global.json` in a private .NET
installation. Roslyn embeds the active runtime version in the portable PDB, and
the DLL stores that PDB's hash. Use an installation containing only the runtime
bundled with that SDK to reproduce the package workflow. Use the release
version through `PSEUDOTV_PACKAGE_VERSION` only if the run supplied a version
override. Compare the downloaded ZIP to the local ZIP before comparing secondary
metadata. The manifest records the Git commit timestamp by default. Candidate
manifests for an isolated localhost package and for a GitHub release use
different archive URLs.

The earlier local build at `5122d639` used SDK 10.0.403 with runtime 10.0.14. Its ZIP
SHA-256 was `9ca4d733d0e3662c86fb7caf623573aa8e30c95e947300e3726c829a0d1f9db8`.
Each DLL differed from the hosted build by 72 bytes across the PE build stamp,
module version identifier, debug directory stamp, PDB identifier and PDB hash.
All other DLL bytes and the four bundled text files matched. Recompressing the
downloaded hosted entries locally also reproduced the hosted ZIP exactly.
Changing only the Roslyn runtime to 10.0.15 reproduced the hosted artifacts.
[Roslyn portable PDB specification](https://github.com/dotnet/roslyn/blob/main/docs/features/pdb-compilation-options.md)
and [hosted image software inventory](https://github.com/actions/runner-images/blob/ubuntu24/20261129.29/images/ubuntu/Ubuntu2404-Readme.md).

```sh
CI=true scripts/validate-release.sh
(cd .artifacts && sha256sum -c PseudoTV.Live.Jellyfin-0.2.0.1.zip.sha256)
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

## Development build 0.2.0.2

Source `2d572c4cf22704015e35b4752ce117f9b4de87c7` targets Jellyfin
12.4.0, ABI `12.4.0.0` and .NET 10.

| Check | State | Evidence |
| --- | --- | --- |
| Hosted push and manual development packages | PASS | The runner verified the official SDK archive and used .NET runtime 10.0.14. Both builds produced identical ZIPs, manifests, release notes and SBOMs. The hosted ZIP and SBOM matched the tested local build byte for byte. [Push package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962784624), [manual package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962821507). |
| Hosted unit tests and dependency audit | PASS | All 52 unit tests passed and core line coverage was 94.34%. The locked dependency restore completed with NuGet audit warnings treated as errors. [Unit tests](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962784589/job/143755218343), [dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962784763). |
| Hosted native integration | PASS | The fixture verified active MPEG-TS revocation, native HLS authorization and cleanup, artwork updates and authorization, recording and recording ACLs, concurrent configuration updates and storage recovery. The HLS cache plateaued for 38 seconds at 19 retained segments with a peak of 3,345,383 bytes. [Native integration job](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962784589/job/143755217868). |
| Read-only release execution | PASS | The requested `0.2.0.2` package was uploaded with checksums and a candidate manifest. The draft job was skipped. [Release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962819352). |
| Read-only release archive identity | FAIL | The version override changed `PseudoTV.Core` from `1.0.0` to `0.2.0.2`. Both DLLs differed from the development archive. [Package job](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46962819352/job/143755360206). |
| Manifest and inventory validation | PASS | All three downloaded packages matched their SHA-256 and MD5 files, candidate manifest metadata, CycloneDX 1.6 schema and archived file digests. |

The exact local and hosted development ZIP has SHA-256
`d0a23db46a86501fd064aabed9af1870112b2a63c12775ef141b5689976a3dd5`
and Jellyfin MD5 `e3e0ed6d5da300eda77100a22b084c64`.
The historical read-only release variant has SHA-256
`017b82c404d6c33dee95bb065f71ac15167a658807d7e1c1bc39922a8c1804ea`
and Jellyfin MD5 `9c6de19f08e4c48a0c8cf8014cd2fc7a`.
The build script now applies the MSBuild version override only when the
requested version differs from the plugin project's Release version.
With the correction, a local release-style build explicitly requesting
`0.2.0.2` reproduced the hosted development ZIP, manifest and SBOM byte for byte.
A separate build requesting `0.2.0.99` passed the assembly version check and
package verification. Both local builds passed all 52 tests. Hosted execution
of the corrected release-style build remains untested.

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

### Corrected 0.2.0.2 release validation

At source `d8180c0af73578c9fd74a3c5def8cd3916a9ac37`, the
[read-only release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46964480867)
and [hosted development build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46964438517)
produced identical ZIP, SBOM, candidate manifest and notes. The SHA-256 was
`1433eeaa64a313aeeb5f3f256fbd3f94bcda86e60b2069677cbaf1cfe2caf353`,
and Jellyfin MD5 was `34cf8e9632a33df2258eb06ebbc05a49`. GitHub skipped
the draft job. The repository release list was empty.

The earlier 0.2.0.2 ZIP used for runtime qualification remains identified
by `d0a23db4…a3dd5`. Between the two source revisions, only tooling,
documentation and a unit test changed. All four packaged text files
and both DLL lengths match. A binary comparison isolated 142 changed
bytes per DLL to commit version metadata, PE/PDB IDs and stamps, debug
checksums and module identity. All bytes outside those metadata ranges
match. Keep the exact runtime-tested ZIP for the recorded qualification.

## Exact 0.2.0.4 development package

Source `7362acf412fd7706c2b3f892989f632d734e1b34` built with the pinned
SDK for Jellyfin 12.4.0. The local archive and CycloneDX inventory match
the artifacts from the hosted [push build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976750911),
[manual build](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976751994)
and [read-only release workflow](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976760427).
GitHub skipped draft creation. The [locked dependency advisory scan](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/46976750729)
passed. The exact archive identity and runtime results are in
[0.2.0.4 qualification](qualification-0.2.0.4.md).

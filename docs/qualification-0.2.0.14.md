# Network metadata qualification for 0.2.0.14

- Development branch `feature/release-qualification`
- Exact package source `9e0f584045340bbd7e872872188784f210438ddb`
- Jellyfin 12.4.0, ABI 12.4.0.0, .NET 10
- ZIP SHA-256 `07d761294072a595456e8e3bd868ed40bd7d9a0eefddb43ea1fe3e08ae8ba51d`
- Catalogue MD5 `1e5bc23146dba7811e6c41a0e6eda989`
- CycloneDX SBOM SHA-256 `51feb1db041ac8b148c9046defbc53ffe7319d997b40715a1969df15e457a7a7`

| Verification | Result |
| --- | --- |
| Locked Release build and unit tests | PASS. 164 tests and 97.28% line coverage across the covered core components. |
| Reproducible package | PASS. Two local worktrees and the GitHub-hosted build produced byte-identical ZIPs and SBOMs. |
| Dependency audit | PASS for the hosted candidate workflow. |
| Isolated native network generation | PASS for distinct relationships, corrections, aliases, read-only preview, source restrictions, native guide and preserved channel IDs and numbers. |
| Real provider integration | PASS in isolation. One TVmaze fixture returned two original season outlets and one Wikidata fixture returned distinct streaming and theatrical distributors. Only synthetic fixture IDs were sent. |
| Isolated lifecycle | PASS for newly indexed movie content, bounded new channels, current slot preservation, and native guide refresh. |
| Stock Jellyfin Web | PASS for settings, classification, preview, guide and HLS playback across a programme boundary. |
| Catalogue | PASS for 0.2.0.12 installation, upgrade to 0.2.0.14, preserved settings, removal and rollback to 0.2.0.12. |
| Native streaming and access controls | PASS for isolated concurrent MPEG-TS viewers, revocation, HLS authentication and cleanup, and native programme and channel artwork. |
| Isolated hardware and recovery | PASS for Intel VA-API, decoded software fallback, missing-media recovery and worker failure recovery. FAIL for retaining the software-fallback diagnostic label on the exact 0.2.0.14 build. The scoped 0.2.0.15 follow-up passed this regression in isolation. |
| Historical 24-hour endurance and production DVR | DEFERRED at the owner's direction. |

The first hosted native job halted because its test fixture left the automatic
cap full and expected additional stations. The test was corrected to seed
explicit capacity and enable guide metadata before checking station names.
The executable source is unchanged by test-only commit `4f0a434`. See
[hosted package](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47016116585),
[dependency audit](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47016116720)
and [follow-up CI](https://github.com/travismills82/PseudoTV_Live_Jellyfin/actions/runs/47016502996).

The two source providers do not establish all original releases or historical
rights. Progressive classification will leave some library items unresolved.
See [metadata enrichment](metadata-enrichment.md) and
[network classification](network-classification.md).

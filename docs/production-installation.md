# Production installation

The production checkpoint uses PseudoTV Live for Jellyfin 0.2.0.6 on a
native Ubuntu Jellyfin 12.4.0 service. The package targets ABI 12.4.0.0 and
.NET 10. The isolated qualification and the production deployment each
have their own evidence. [Isolated qualification](qualification-0.2.0.6.md)
· [Production qualification](production-qualification.md)

Verify the exact release artifact before using it.

| Field | Value |
|---|---|
| Source | `47b7aa911403f677c03fa01d7f5b7881d5331836` |
| Verified package | `PseudoTV.Live.Jellyfin-0.2.0.6.zip` |
| SHA-256 | `b5666fad95c05372975aea42d537fcc97b16d65eafd4474e8190700c87e4516b` |
| Catalogue checksum | MD5 `0c63e96dbbc354531240c9ef7aa9bec3` |
| Plugin ID | `d6e690ae-2c3b-44fb-b983-ef57483bfee0` |

1. Establish service health, package ABI, free space, active viewers,
   recording timers and current scheduled tasks. Capture the installed
   plugin list and the existing Live TV settings.
2. Copy the application state to a private backup; take the final
   database and configuration copy with Jellyfin stopped. Include data
   protection keys, library definitions, plugins, systemd overrides
   and settings. Keep original media and recordings outside the backup.
   Regenerable caches, extracted attachments, trickplay and earlier
   backup archives can be regenerated or retained separately.
3. Verify the backup inventory, per-file checksums, modes and ownership.
   Verify SQLite on a working copy of the backup. Keep this inventory and
   any instance-specific paths private.
4. With Jellyfin stopped, stage the verified ZIP in its supported
   versioned plugin directory. Use metadata identifying the exact GUID,
   version and ABI. Place the versioned directory atomically and start
   the existing service.
5. Verify its health endpoint, existing installed plugins, administrator
   session, exact PseudoTV version and disabled initial broadcast. If the
   service or plugin initialization fails, quarantine the new plugin
   folder before starting the original service. [Rollback](production-rollback.md)
6. Select only libraries visible to the intended shared audience. Preview
   Autotune before enabling a limited lineup. Enable schedule updates and
   check native Live TV, guide artwork, playback and cleanup.
7. Keep DVR disabled until the existing access policies permit a dedicated
   administrator-only library. [Native recording policy](security.md#native-recordings)

The production maintenance artifact uses a manual installation. The
candidate catalogue installation and upgrade were exercised on a separate
isolated Jellyfin instance. Stable catalogue publication requires the
owner's approval.

## Follow-up upgrades

The private upgrade transaction stages the exact tested ZIP, checks its
digest and saves the preceding plugin directory, lineup and native Live
TV configuration. It checks health and authenticated lineup read-back
before accepting the upgrade. The initial full backup remains available
through all stages. For a byte-identical local reproduction of a hosted
build, set `CI=true` before compiling to use the same build-path mapping.

## Network candidate deployment

The 0.2.0.14 production development checkpoint was installed from the exact
verified ZIP after an authenticated viewer and recording check. The
private backup holds the old plugin package and lineup files, the exact
candidate archive, native Live TV configuration and an ownership and
checksum receipt. The supervised upgrade performed a single Jellyfin
service restart and checked the original channel inventory before enabling
the new network profile. See [production qualification](production-qualification.md)
and [production rollback](production-rollback.md) for the verification and
recovery scopes.

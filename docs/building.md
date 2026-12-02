# Building

The build uses the exact SDK in `global.json`, locked NuGet dependencies,
nullable analysis and warnings as errors. Compile and validate on the
supported host with the commands below.

```sh
scripts/setup-dev.sh
scripts/build.sh
scripts/test.sh
scripts/package.sh
scripts/package.sh --verify
```

The ZIP contains the plugin and core DLLs, licence, notice and attribution.
Jellyfin assemblies are supplied by the target server. ZIP metadata and file
order are deterministic. The package script generates SHA-256 for download
verification and MD5 for Jellyfin's catalogue format. Override the output
directory using `PSEUDOTV_ARTIFACTS_DIR`.

The default assembly and asset version is 0.1.0.0. When testing an upgrade,
use a matching `PSEUDOTV_PACKAGE_VERSION` at build time and `--version` at
packaging time. The guide for release manifests is in
[release process](release-process.md).

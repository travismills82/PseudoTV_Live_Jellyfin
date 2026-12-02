# PseudoTV Live for Jellyfin

- Work in `develop` or a feature branch. Commit verified checkpoints. Keep `main` for qualified source and require the owner’s approval for merges, stable releases, and catalogue publication. Never rewrite shared history.
- Keep the plugin GUID `d6e690ae-2c3b-44fb-b983-ef57483bfee0` permanent. Select the Jellyfin ABI and .NET SDK from actual target versions. Qualify every advertised ABI.
- Run the C# plugin within Jellyfin. FFmpeg may run as a supervised child on demand. Keep scheduling and rules independent of Jellyfin and test them deterministically.
- Use Jellyfin library item IDs, supported extension points, authorization, and task scheduling. Read media through Jellyfin services. Never write to media libraries, alter Jellyfin core or web files, or edit its database directly.
- Use an isolated Jellyfin instance with independent paths, localhost listener, temporary users, and synthetic media. Production configuration changes, plugin installation, and restarts require explicit approval and a verified backup and rollback plan.
- Require administrator authentication on administrative endpoints. Enforce library access, parental controls, Live TV permissions and closed defaults at all playback and metadata boundaries. Avoid adding public listeners, storing secrets, or exposing private paths. Cross-user leakage blocks releases.
- Keep runtime resources bounded. Start FFmpeg only for viewers or recordings, and qualify cleanup, failure recovery, software fallback, and supported hardware acceleration.
- Maintain `docs/progress.md`, `docs/feature-parity.md`, and validation evidence. Record PASS, FAIL, BLOCKED, or NOT TESTED with the verification scope. Compilation alone establishes only compilation.
- Before release qualification, run the reproducible build, unit tests, integration tests, streaming and security tests, actual catalogue install and upgrade/removal, performance benchmarks, a completed 24-hour playback test, and available client tests. Identify every missed gate.
- Respect GPL-3.0 and preserve attribution. Audit third-party code and assets individually. Keep upstream checkouts outside the repository. Exclude generated media, server databases, credentials, and work products from Git.

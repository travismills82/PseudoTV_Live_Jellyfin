# Installation

The 0.2.0.16 public production preview is available from the Jellyfin catalogue and [GitHub Releases](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases/tag/v0.2.0.16). It targets **Jellyfin 12.4.0**, plugin ABI **12.4.0.0**, and Jellyfin's bundled or installed **.NET 10** runtime. The catalogue and release ZIP provide the compiled plugin. Check your server version in the Dashboard before proceeding. [Compatibility](compatibility.md)

## Install from Jellyfin's plugin catalogue

1. Sign in as a Jellyfin administrator and open **Dashboard → Plugins → Manage Repositories**.
2. Choose **New Repository**. Enter `PseudoTV Live for Jellyfin` for **Repository Name**, paste the following address into **Repository URL**, and select **Add**.

   ```text
   https://raw.githubusercontent.com/travismills82/PseudoTV_Live_Jellyfin/main/manifest.json
   ```

3. Return to **Plugins**, select **Available**, and open **PseudoTV Live for Jellyfin**. Select the compatible version and install it.
4. Restart Jellyfin when prompted. In **Plugins → Installed**, select **PseudoTV Live for Jellyfin → Settings**. Follow [first-run configuration](configuration.md#first-run).
5. Use **Live TV → Channels** or **Live TV → Guide** to tune a station.

The **Plugins** dashboard also shows installed versions and available revisions. Back up PseudoTV state before an upgrade. To check for updates now, open **Dashboard → Scheduled Tasks**, run **Update Plugins**, and restart when prompted. [Jellyfin plugin documentation](https://jellyfin.org/docs/general/server/plugins/)

## Manual installation

Use the catalogue for routine installs. Manual installation uses the same release ZIP and preserves the plugin-owned lineup state separately from the assemblies.

1. Download `PseudoTV.Live.Jellyfin-0.2.0.16.zip` and its matching `.zip.sha256` file from [GitHub Releases](https://github.com/travismills82/PseudoTV_Live_Jellyfin/releases).
2. Verify the SHA-256 checksum from the download directory. On Linux or in a compatible shell, run the following command.

   ```sh
   sha256sum --check PseudoTV.Live.Jellyfin-0.2.0.16.zip.sha256
   ```

   In Windows PowerShell, compare the hash this command prints with the first field in the downloaded checksum file.

   ```powershell
   Get-FileHash -Algorithm SHA256 .\PseudoTV.Live.Jellyfin-0.2.0.16.zip
   ```

3. Identify the plugin directory used by your Jellyfin instance. Preserve a backup of the current plugin and the associated `pseudotv` state in Jellyfin's application data before upgrading.

   | Deployment | Common location and permissions |
   | --- | --- |
   | Native Linux | Debian-style packages typically use `/var/lib/jellyfin/plugins`. Check an existing plugin's directory or the service's configured data path when using a custom installation. The Jellyfin service account needs access to the directory and assemblies. A typical system service uses Jellyfin-owned directories with mode `0755` and assemblies with mode `0644`. |
   | Official Jellyfin container | Use `/config/plugins` inside the container. Install in the corresponding persistent volume or bind mount and match the container's Jellyfin UID and GID. Restart that container after extracting the plugin. |
   | Windows | Typical locations are `%UserProfile%\AppData\Local\jellyfin\plugins` for a direct install and `%ProgramData%\Jellyfin\Server\plugins` for a tray install. Use the path for the account or service actually running Jellyfin. Allow that account to read the assemblies and write Jellyfin’s plugin metadata in the versioned directory. |

   These platform paths describe Jellyfin layouts. Release runtime qualification was performed on native Linux. [Jellyfin directories](https://jellyfin.org/docs/general/administration/configuration/) · [Jellyfin container installation](https://jellyfin.org/docs/general/installation/container/) · [Jellyfin manual plugin installation](https://jellyfin.org/docs/general/server/plugins/#manual)

4. Stop the target Jellyfin instance. Extract the ZIP directly into a versioned subdirectory such as `PseudoTV Live for Jellyfin_0.2.0.16` under the plugin directory. `Jellyfin.Plugin.PseudoTV.dll` and `PseudoTV.Core.dll` should be directly inside that subdirectory. Keep a previous version backup outside the active plugin directory so Jellyfin discovers a single active copy.
5. Start Jellyfin. Verify that the matching version appears under **Plugins → Installed**, then open **Settings** and configure the plugin. Check the Jellyfin log for loader or permission errors if startup succeeds and the plugin is missing. [Troubleshooting](troubleshooting.md)
6. To remove PseudoTV, follow [uninstallation](uninstallation.md). For rollback, stop the server, restore the backed-up plugin and its matching application state, then start Jellyfin and verify the guide and playback. [Production rollback](production-rollback.md)

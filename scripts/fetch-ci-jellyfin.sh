#!/usr/bin/env bash
# Obtain checksum-pinned test executables without installing a system service.
set -Eeuo pipefail
if [[ $# != 1 || -e "$1" || -L "$1" ]]; then
    printf '%s\n' 'Pass a new directory for the isolated CI binaries.' >&2
    exit 2
fi
mkdir -p -- "$1"
cd -- "$1"
packages=https://repo.jellyfin.org/ubuntu/pool/main/j/jellyfin
ffmpeg_assets=https://github.com/jellyfin/jellyfin-ffmpeg/releases/download/v8.1.3-2
ffmpeg_archive=jellyfin-ffmpeg_8.1.3-2_portable_linux64-gpl.tar.xz
server_package=jellyfin-server_12.4+ubu2404_amd64.deb
web_package=jellyfin-web_12.4+ubu2404_all.deb

fetch() {
    curl --fail --location --silent --show-error --retry 3 --proto '=https' --proto-redir '=https' \
        --output "$2" "$1/$2"
    printf '%s  %s\n' "$3" "$2" | sha256sum --check --strict
}

fetch "$packages" "$server_package" 88b9ff091677588686644d8da61c21c2e9fbd9bb99296b380e9c0efa8ec68285
fetch "$packages" "$web_package" 0da66acfc2da32490df576ed5fd9e95634dddfd5f1fd14dd735b31d1dcb7fcf7
fetch "$ffmpeg_assets" "$ffmpeg_archive" 1df84d04c4322902dba81c290508cdf3d89524d210b9fe03154bea6c4e3bfbb6
dpkg-deb --extract "$server_package" jellyfin
dpkg-deb --extract "$web_package" jellyfin
mkdir ffmpeg
tar --extract --file "$ffmpeg_archive" --directory ffmpeg --no-same-owner

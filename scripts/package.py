"""Create or verify the Jellyfin catalogue asset and its checksums."""
import argparse
import datetime
import hashlib
import json
import re
import subprocess
import sys
import zipfile
from pathlib import Path
from urllib.parse import urlparse
from xml.etree import ElementTree

from sbom import build_inventory

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("root", type=Path)
parser.add_argument("artifacts", type=Path)
parser.add_argument("dotnet")
parser.add_argument("--version", help="Version of the previously built assembly")
parser.add_argument("--source-url", help="HTTPS package URL for a catalogue candidate")
parser.add_argument("--timestamp", help="ISO 8601 UTC timestamp for a catalogue candidate")
parser.add_argument("--changelog-file", type=Path, help="Release notes for a catalogue candidate")
parser.add_argument("--verify", action="store_true")
args = parser.parse_args()

project = args.root / "src/Jellyfin.Plugin.PseudoTV/Jellyfin.Plugin.PseudoTV.csproj"
properties = ElementTree.parse(project).getroot()
version = args.version or properties.findtext(".//Version")
target = properties.findtext(".//JellyfinPackageVersion")
if not version or not re.fullmatch(r"(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){3}", version):
    sys.exit("Expected a four-part package version.")
if any(int(part) > 65534 for part in version.split(".")):
    sys.exit("Version components must fit an assembly version.")
if target != "12.4.0":
    sys.exit("The catalogue generator needs evidence for the selected Jellyfin dependency version.")

dlls = project.parent / "bin/Release/net10.0"
inputs = {
    "Jellyfin.Plugin.PseudoTV.dll": dlls / "Jellyfin.Plugin.PseudoTV.dll",
    "PseudoTV.Core.dll": dlls / "PseudoTV.Core.dll",
    **{name: args.root / name for name in ("LICENSE", "NOTICE", "THIRD_PARTY_LICENSES.md", "AUTHORS.md")},
}
archive = args.artifacts / f"PseudoTV.Live.Jellyfin-{version}.zip"
inspector = args.root / "tests/PseudoTV.CompatibilityTests/bin/Release/net10.0/PseudoTV.CompatibilityTests.dll"
if not inspector.is_file() or any(not file.is_file() for file in inputs.values()):
    sys.exit("Run the Release solution build before packaging.")
subprocess.run([args.dotnet, str(inspector), str(inputs["Jellyfin.Plugin.PseudoTV.dll"]), version], check=True)
args.artifacts.mkdir(parents=True, exist_ok=True)
if not args.verify:
    pending = archive.with_suffix(".pending")
    with zipfile.ZipFile(pending, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as bundle:
        for name, file in sorted(inputs.items()):
            entry = zipfile.ZipInfo(name, (2000, 1, 1, 0, 0, 0))
            entry.create_system = 3
            entry.external_attr = 0o100644 << 16
            bundle.writestr(entry, file.read_bytes(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    pending.replace(archive)

with zipfile.ZipFile(archive) as bundle:
    if sorted(bundle.namelist()) != sorted(inputs) or bundle.testzip() is not None:
        sys.exit("The package file list or CRC is invalid.")
    for name, path in inputs.items():
        if bundle.read(name) != path.read_bytes():
            sys.exit(f"Packaged {name} differs from the build input.")

data = archive.read_bytes()
sha256 = hashlib.sha256(data).hexdigest()
md5 = hashlib.md5(data, usedforsecurity=False).hexdigest()
for suffix, digest in (("sha256", sha256), ("md5", md5)):
    checksum = archive.with_suffix(archive.suffix + "." + suffix)
    line = f"{digest}  {archive.name}\n"
    if args.verify:
        if checksum.read_text(encoding="ascii") != line:
            sys.exit(f"The recorded {suffix} checksum is incorrect.")
    else:
        checksum.write_text(line, encoding="ascii")

def verify_or_write(path, content):
    if args.verify:
        if path.read_text(encoding="utf-8") != content:
            sys.exit(f"Generated evidence differs from {path.name}.")
    else:
        path.write_text(content, encoding="utf-8")


commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=args.root, text=True).strip()
inventory = build_inventory(args.root, archive, version, target + ".0", commit)
verify_or_write(archive.with_suffix(".zip.cdx.json"), json.dumps(inventory, indent=2) + "\n")

if args.source_url:
    url = urlparse(args.source_url)
    if url.username or url.password or url.query or url.fragment or url.path.rsplit("/", 1)[-1] != archive.name:
        sys.exit("The package URL must point to the exact ZIP without a query or credentials.")
    if not (url.scheme == "https" and url.hostname or url.scheme == "http" and url.hostname == "127.0.0.1"):
        sys.exit("Use HTTPS for published packages or HTTP localhost for the isolated catalogue.")
    timestamp = args.timestamp or datetime.datetime.fromtimestamp(
        int(subprocess.check_output(["git", "show", "-s", "--format=%ct", commit], cwd=args.root, text=True)),
        datetime.timezone.utc,
    ).isoformat(timespec="seconds")
    if datetime.datetime.fromisoformat(timestamp).utcoffset() != datetime.timedelta(0):
        sys.exit("The manifest timestamp must use UTC.")
    changelog = args.changelog_file.read_text().strip() if args.changelog_file else "Isolated development package."
    manifest = [{
        "guid": "d6e690ae-2c3b-44fb-b983-ef57483bfee0",
        "name": "PseudoTV Live for Jellyfin",
        "description": "A native Jellyfin tuner and programme guide for scheduled library media.",
        "overview": "Scheduled linear television from your Jellyfin libraries",
        "owner": "travismills82",
        "category": "Live TV",
        "versions": [{
            "version": version, "targetAbi": target + ".0",
            "sourceUrl": args.source_url, "checksum": md5,
            "timestamp": timestamp, "changelog": changelog,
        }],
    }]
    verify_or_write(args.artifacts / "manifest.candidate.json", json.dumps(manifest, indent=2) + "\n")
print(f"{archive}\nSHA-256 {sha256}\nJellyfin MD5 {md5}")

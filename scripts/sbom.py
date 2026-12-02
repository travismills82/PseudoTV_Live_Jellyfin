"""Describe the archive contents and the plugin's locked NuGet graph in CycloneDX."""
import base64
import hashlib
import json
import zipfile
from pathlib import Path
from urllib.parse import quote
from xml.etree import ElementTree

FRAMEWORK = "net10.0"
PLUGIN_PROJECT = Path("src/Jellyfin.Plugin.PseudoTV")
CORE_PROJECT = Path("src/PseudoTV.Core")
SCHEMA = "https://cyclonedx.org/schema/bom-1.6.schema.json"


def field(name, value):
    return {"name": name, "value": value}


def package_metadata(package, content_hash):
    # NuGet records the hash of the signed archive separately from the content
    # hash used by locked restore, which excludes package signature metadata.
    restore = json.loads(package.with_name(".nupkg.metadata").read_text())
    if restore["contentHash"] != content_hash:
        raise ValueError(f"Locked package content hash mismatch for {package.name}.")
    expected_hash = base64.b64decode(
        package.with_suffix(".nupkg.sha512").read_text().strip(), validate=True,
    )
    with package.open("rb") as stream:
        raw_hash = hashlib.file_digest(stream, "sha512").digest()
    if raw_hash != expected_hash:
        raise ValueError(f"Restored package archive hash mismatch for {package.name}.")

    with zipfile.ZipFile(package) as archive:
        metadata_files = [name for name in archive.namelist()
                          if "/" not in name and name.endswith(".nuspec")]
        if len(metadata_files) != 1:
            raise ValueError(f"Missing or ambiguous NuGet metadata for {package.name}.")
        metadata = ElementTree.fromstring(archive.read(metadata_files[0]))
    return metadata.find("./{*}metadata/{*}license"), raw_hash.hex()


def build_inventory(root, archive, version, abi, commit):
    sdk = json.loads((root / "global.json").read_text())["sdk"]["version"]
    main_lock = root / PLUGIN_PROJECT / "packages.lock.json"
    core_lock = root / CORE_PROJECT / "packages.lock.json"
    graph = json.loads(main_lock.read_text())["dependencies"][FRAMEWORK]
    core_graph = json.loads(core_lock.read_text())["dependencies"][FRAMEWORK]
    if set(core_graph) - set(graph):
        raise ValueError("The plugin's lock file does not cover the core dependency graph.")

    assets = root / PLUGIN_PROJECT / "obj/project.assets.json"
    caches = [Path(folder) for folder in json.loads(assets.read_text())["packageFolders"]]
    root_ref = f"pkg:generic/pseudotv-live-jellyfin@{version}"
    refs = {name.casefold(): f"pkg:nuget/{quote(name.lower(), safe='')}@"
            f"{quote(record['resolved'], safe='')}" for name, record in graph.items()
            if record["type"] != "Project"}
    components = []
    dependencies = {}
    direct = []
    for name, record in graph.items():
        if record["type"] == "Project":
            continue
        key = name.casefold()
        resolved = record["resolved"]
        ref = refs[key]
        relative = Path(key) / resolved / f"{key}.{resolved}.nupkg"
        package = next((cache / relative for cache in caches if (cache / relative).is_file()), None)
        if package is None:
            raise FileNotFoundError(f"Restore locked NuGet package {name} {resolved} before packaging.")
        content_hash = record["contentHash"]
        metadata, archive_hash = package_metadata(package, content_hash)
        component = {
            "type": "library", "bom-ref": ref, "name": name, "version": resolved, "purl": ref,
            "hashes": [{"alg": "SHA-512", "content": archive_hash}],
            "properties": [
                field("pseudotv:distribution", "external-nuget"),
                field("pseudotv:nuget-content-sha512", content_hash),
            ],
        }
        if metadata is not None and metadata.text:
            value = metadata.text.strip()
            if metadata.get("type") == "expression":
                component["licenses"] = [{"expression": value}]
            elif metadata.get("type") == "file":
                component["properties"].append(field("pseudotv:nuget-license-file", value))
        components.append(component)
        dependencies[ref] = sorted(refs[child.casefold()] for child in record.get("dependencies", {}))
        if record["type"] == "Direct":
            direct.append(ref)

    with zipfile.ZipFile(archive) as bundle:
        for name in sorted(bundle.namelist()):
            content = hashlib.sha256(bundle.read(name)).hexdigest()
            ref = f"file:{name}"
            components.append({
                "type": "file", "bom-ref": ref, "name": name,
                "hashes": [{"alg": "SHA-256", "content": content}],
                "properties": [field("pseudotv:distribution", "bundled")],
            })
            dependencies[ref] = []
            direct.append(ref)

    with archive.open("rb") as stream:
        archive_hash = hashlib.file_digest(stream, "sha256").hexdigest()
    dependencies[root_ref] = sorted(direct)
    return {
        "$schema": SCHEMA,
        "bomFormat": "CycloneDX",
        "specVersion": "1.6",
        "version": 1,
        "metadata": {
            "component": {
                "type": "application", "bom-ref": root_ref, "name": "PseudoTV Live for Jellyfin",
                "version": version, "purl": root_ref,
                "hashes": [{"alg": "SHA-256", "content": archive_hash}],
                "licenses": [{"license": {"id": "GPL-3.0-or-later"}}],
            },
            "properties": [
                field("pseudotv:source-commit", commit),
                field("pseudotv:target-abi", abi),
                field("pseudotv:framework", FRAMEWORK),
                field("pseudotv:dotnet-sdk", sdk),
                field("pseudotv:nuget-lock-sha256", hashlib.sha256(main_lock.read_bytes()).hexdigest()),
                field("pseudotv:core-lock-sha256", hashlib.sha256(core_lock.read_bytes()).hexdigest()),
                field("pseudotv:runtime-environment", "Jellyfin supplies ASP.NET Core and FFmpeg."),
            ],
        },
        "components": sorted(components, key=lambda component: component["bom-ref"]),
        "dependencies": [{"ref": ref, "dependsOn": children} for ref, children in sorted(dependencies.items())],
    }

"""Build and verify the on-disk inheritance layers included in Core."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil


NUMBER = r"(?:0|[1-9][0-9]*)"
PROFILE = re.compile(
    rf"([0-9]{{4}})\.({NUMBER})\.({NUMBER})([abfp])({NUMBER})-URP"
    rf"({NUMBER}\.{NUMBER}\.{NUMBER}(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?"
    r"(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)")
LAYERS = {"Converter": "converter", "Shaders/URP": "shaders"}
MARKER = ".delete"
URP_PACKAGE_FOLDER = "/Packages/com.unity.render-pipelines.universal/"
URP_DISK_FOLDER = "/Urp/"
URP_MATERIALS_PACKAGE_FOLDER = URP_PACKAGE_FOLDER + "Runtime/Materials/"
URP_MATERIALS_DISK_FOLDER = "/UrpMat/"


def disk_path(path):
    """Asset Store のパス長の上限(150 文字未満)に収める、保存先の短い名前。manifest の名前は変えない。"""
    return (("/" + path).replace(URP_MATERIALS_PACKAGE_FOLDER, URP_MATERIALS_DISK_FOLDER)
            .replace(URP_PACKAGE_FOLDER, URP_DISK_FOLDER)[1:])


def manifest_path(path):
    return (("/" + path).replace(URP_MATERIALS_DISK_FOLDER, URP_MATERIALS_PACKAGE_FOLDER)
            .replace(URP_DISK_FOLDER, URP_PACKAGE_FOLDER)[1:])


def digest(data):
    return hashlib.sha256(data).hexdigest()


def resolved_hash(files):
    result = hashlib.sha256()
    for path, data in sorted(files.items(), key=lambda item: item[0].encode("utf-16-be")):
        result.update(path.encode() + b"\0" + hashlib.sha256(data).digest())
    return result.hexdigest()


def read_tree(root):
    files = {}
    for path in root.rglob("*"):
        if path.is_symlink() or path.is_junction():
            raise ValueError(f"URP profile data contains a link: {path}")
        if path.is_file():
            files[path.relative_to(root).as_posix()] = path.read_bytes()
    return files


def deletion_paths(parent, files):
    deleted = set()
    for marker, data in files.items():
        if not marker.lower().endswith(MARKER):
            continue
        target = marker[:-len(MARKER)]
        if data or not marker.endswith(MARKER) or not target or target.endswith("/"):
            raise ValueError(f"Invalid URP deletion marker: {marker}")
        removed = {path for path in parent if path == target or path.startswith(target + "/")}
        if not removed:
            raise ValueError(f"URP deletion marker has no parent target: {marker}")
        removed.update(path + ".meta" for path in tuple(removed) if path + ".meta" in parent)
        if target + ".meta" in parent:
            removed.add(target + ".meta")
        if (deleted.intersection(removed)
                or any(path != marker and (path in removed or path == target
                                           or path.startswith(target + "/"))
                       for path in files)):
            raise ValueError(f"Conflicting URP deletion: {marker}")
        deleted.update(removed)
    return sorted(deleted)


def manifest_for(profile, kind, payload, parent=None, *, parent_id=""):
    validate_tree(payload)
    markers = {path: data for path, data in payload.items() if path.lower().endswith(MARKER)}
    if parent is None and markers:
        raise ValueError(f"URP base contains deletion markers: {profile}")
    deleted = deletion_paths(parent, payload) if parent is not None else []
    overrides = {path: data for path, data in payload.items()
                 if path not in markers and (parent is None or parent.get(path) != data)}
    resolved = dict(parent or {})
    for path in deleted:
        del resolved[path]
    resolved.update(overrides)
    validate_tree(resolved)
    manifest = {
        "schemaVersion": 1, "profileId": profile, "kind": kind,
        "mode": "full" if parent is None else "delta",
        "parent": "" if parent is None else parent_id,
        "parentResolvedHash": "" if parent is None else resolved_hash(parent),
        "overrides": [{"path": path, "hash": digest(data)} for path, data in sorted(overrides.items())],
        "deletes": deleted, "resolvedHash": resolved_hash(resolved),
    }
    return manifest, {**overrides, **markers}


def validate_tree(files):
    nodes = {}
    for path in files:
        parts = path.split("/")
        if any(not part or part.endswith((".", " ")) or re.search(r'[<>:"\\|?*\x00-\x1f]', part)
               or re.fullmatch(r"(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\..*)?", part, re.I)
               for part in parts) or path.lower() == "manifest.json":
            raise ValueError(f"Invalid URP payload path: {path}")
        for count in range(1, len(parts) + 1):
            name = "/".join(parts[:count])
            node = (name, count == len(parts))
            previous = nodes.setdefault(name.lower(), node)
            if previous != node:
                raise ValueError(f"Conflicting URP payload path: {name}")


def json_bytes(value):
    return (json.dumps(value, ensure_ascii=False, indent=4) + "\n").encode()


def profile_key(profile):
    match = PROFILE.fullmatch(profile)
    if not match:
        raise ValueError(f"Invalid URP profile folder: {profile}")
    major, minor, patch, channel, revision, urp = match.groups()
    numbers = (major, minor, patch, revision, *re.split(r"[+-]", urp, maxsplit=1)[0].split("."))
    if any(int(number) > 2147483647 for number in numbers):
        raise ValueError(f"Invalid URP profile version: {profile}")
    return (int(major), int(minor), urp), (int(patch), "abfp".index(channel), int(revision), profile)


def inventories(files):
    result = {prefix: {} for prefix in LAYERS}
    for path, data in files.items():
        for prefix in LAYERS:
            if path.startswith(prefix + "/"):
                profile, separator, relative = path[len(prefix) + 1:].partition("/")
                profile_key(profile)
                if not separator:
                    raise ValueError(f"Expected a URP profile folder: {path}")
                layer = result[prefix].setdefault(profile, {})
                relative = manifest_path(relative)
                if relative in layer:
                    raise ValueError(f"Conflicting URP payload path: {path}")
                layer[relative] = data
                break
    left, right = (set(group) for group in result.values())
    if left != right:
        raise ValueError("Converter and shader folders must be paired: " + ", ".join(sorted(left ^ right)))
    return result


def read_manifest(profile, kind, payload):
    if "manifest.json" not in payload:
        raise ValueError(f"Missing {kind} manifest: {profile}; use a generated complete candidate to add a version")
    manifest = json.loads(payload["manifest.json"])
    required = {"schemaVersion", "profileId", "kind", "mode", "parent", "parentResolvedHash", "deletes", "overrides"}
    if (not isinstance(manifest, dict) or not required <= manifest.keys()
            or manifest["schemaVersion"] != 1 or manifest["profileId"] != profile or manifest["kind"] != kind
            or manifest["mode"] not in {"full", "delta"} or not isinstance(manifest["parent"], str)
            or not isinstance(manifest["overrides"], list) or not isinstance(manifest["deletes"], list)
            or (manifest["mode"] == "full" and (manifest["parent"] or manifest["parentResolvedHash"]
                                                  or manifest["deletes"]))
            or (manifest["mode"] == "delta" and not manifest["parent"])):
        raise ValueError(f"Invalid {kind} manifest: {profile}")
    return manifest


def missing_parents(files):
    missing = set()
    for prefix, payloads in inventories(files).items():
        parents = {profile: read_manifest(profile, LAYERS[prefix], payload)["parent"]
                   for profile, payload in payloads.items()}
        for profile, ancestor in parents.items():
            visited = {profile}
            while ancestor:
                if ancestor in visited:
                    raise ValueError(f"Cyclic URP inheritance: {profile}")
                if ancestor not in parents:
                    missing.add(profile)
                    break
                visited.add(ancestor)
                ancestor = parents[ancestor]
    return sorted(missing, key=profile_key)


def bases_for(profiles):
    bases = {}
    for profile in sorted(profiles, key=profile_key):
        bases.setdefault(profile_key(profile)[0], profile)
    return {profile: bases[profile_key(profile)[0]] for profile in profiles}


def rebase_payload(profile, kind, resolved, previous, parent_id, parent):
    # Carry tombstones whose paths are still present in the new parent.
    payload = dict(resolved)
    for marker, data in previous.items():
        if not marker.endswith(MARKER):
            continue
        target = marker[:-len(MARKER)]
        visible = {path: value for path, value in parent.items()
                   if path == target or path.startswith(target + "/") or path == target + ".meta"}
        if visible and not visible.keys() & resolved.keys():
            payload[marker] = data
    removed = set(deletion_paths(parent, payload))
    missing = parent.keys() - resolved.keys() - removed
    for path in sorted(missing):
        if path not in removed:
            marker = path + MARKER
            payload[marker] = b""
            if path + ".meta" in missing:
                removed.add(path + ".meta")
    manifest, layer = manifest_for(profile, kind, payload, parent, parent_id=parent_id)
    if manifest["resolvedHash"] != resolved_hash(resolved):
        raise ValueError(f"Cannot preserve {kind} payload while changing its parent: {profile}")
    return manifest, layer


def build_layers(files):
    """Rebase from the current physical layers, or fail before publishing an incomplete tree."""
    bundles = inventories(files)
    profiles = set(next(iter(bundles.values())))
    bases = bases_for(profiles)
    output = {path: data for path, data in files.items()
              if not any(path.startswith(prefix + "/") for prefix in LAYERS)}
    hashes = {}
    for prefix, payloads in bundles.items():
        kind = LAYERS[prefix]
        manifests = {profile: read_manifest(profile, kind, payload) for profile, payload in payloads.items()}
        physical = {profile: {key: value for key, value in payload.items() if key != "manifest.json"}
                    for profile, payload in payloads.items()}
        resolved = {}

        def expand(profile, visiting):
            if profile in resolved:
                return resolved[profile]
            if profile in visiting:
                raise ValueError(f"Cyclic URP inheritance: {profile}")
            if profile not in manifests:
                raise ValueError(f"Missing parent {profile}; regenerate the affected profile from Unity")
            old_parent = manifests[profile]["parent"]
            if old_parent and (profile_key(old_parent)[0] != profile_key(profile)[0]
                               or profile_key(old_parent)[1] >= profile_key(profile)[1]):
                raise ValueError(f"Invalid URP parent: {profile}: {old_parent}")
            parent = expand(old_parent, visiting | {profile}) if old_parent else None
            manifest, layer = manifest_for(profile, kind, physical[profile], parent, parent_id=old_parent)
            if parent is None:
                missing = {entry["path"] for entry in manifests[profile]["overrides"]} - layer.keys()
                if missing:
                    raise ValueError(f"Complete {kind} profile {profile} is missing {min(missing)}; regenerate it")
            result = dict(parent or {})
            for path in manifest["deletes"]:
                del result[path]
            result.update({path: data for path, data in layer.items() if not path.endswith(MARKER)})
            resolved[profile] = result
            return result

        for profile in sorted(profiles, key=profile_key):
            complete = expand(profile, set())
            baseline = bases[profile]
            if profile == baseline:
                manifest, layer = manifest_for(profile, kind, complete)
            else:
                parent = expand(baseline, set())
                if manifests[profile]["parent"] == baseline:
                    manifest, layer = manifest_for(profile, kind, physical[profile], parent, parent_id=baseline)
                else:
                    manifest, layer = rebase_payload(profile, kind, complete, physical[profile], baseline, parent)
            location = f"{prefix}/{profile}/manifest.json"
            output[location] = json_bytes(manifest)
            output.update({f"{prefix}/{profile}/{disk_path(path)}": data for path, data in layer.items()})
            hashes[location] = manifest["resolvedHash"]

    described = set()
    for path, data in files.items():
        if not path.startswith("Compatibility/") or not path.endswith(".json"):
            continue
        profile = json.loads(data)
        changed = False
        primary = profile["profileId"].split("@", 1)[0]
        profile_key(primary)
        if path != f'Compatibility/{profile["profileId"]}.json':
            raise ValueError(f"Compatibility profile ID does not match its filename: {path}")
        if primary not in profiles:
            del output[path]
            continue
        described.add(primary)
        for prefix, kind in LAYERS.items():
            location = profile[kind + "Manifest"]
            if location != f"{prefix}/{primary}/manifest.json":
                raise ValueError(f"Unexpected URP manifest reference: {path}: {location}")
            if location not in hashes:
                raise ValueError(f"Missing managed URP layer: {location}")
            if location in hashes and profile[kind + "ResolvedHash"] != hashes[location]:
                profile[kind + "ResolvedHash"] = hashes[location]
                changed = True
        if changed:
            # Verification entries still identify the exact output on which they were recorded.
            output[path] = json_bytes(profile)
    if described != profiles:
        raise ValueError("Missing compatibility records: " + ", ".join(sorted(profiles - described)))
    return output


def validate(files, *, require_profiles=False):
    if require_profiles and not any(path.startswith("Converter/") for path in files):
        raise ValueError("Core distribution has no URP profiles")
    expected = build_layers(files)
    for path in sorted(files.keys() | expected.keys()):
        actual, desired = files.get(path), expected.get(path)
        if actual == desired:
            continue
        if path.endswith("/manifest.json") and actual is not None and desired is not None:
            left, right = json.loads(actual), json.loads(desired)
            for field in ("overrides", "deletes"):
                if field in left:
                    left[field] = sorted(left[field], key=lambda item: item["path"] if isinstance(item, dict) else item)
                    right[field] = sorted(right[field], key=lambda item: item["path"] if isinstance(item, dict) else item)
            if left == right:
                continue
        raise ValueError(f"URP distribution layer is not up to date: {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    files = read_tree(args.source)
    if args.output is None:
        validate(files)
        return
    if args.output.resolve().is_relative_to(args.source.resolve()):
        parser.error("Output must be outside the source tree.")
    output = build_layers(files)
    validate(output)
    args.output.mkdir()
    try:
        for path, data in output.items():
            target = args.output / path
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
    except BaseException:
        shutil.rmtree(args.output)
        raise


if __name__ == "__main__":
    main()

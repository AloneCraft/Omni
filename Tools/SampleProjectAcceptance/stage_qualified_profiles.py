"""Attach exact, independently checked rendering records to a fresh profile payload before signing."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tarfile
import tempfile

import accept
import qualify_record


PACKAGE_PREFIX = "package/VersionedUrp~/"


def payload_from_core(core):
    payload = {}
    with tarfile.open(core, "r:gz") as archive:
        for member in archive:
            if not member.isfile() or not member.name.startswith(PACKAGE_PREFIX):
                continue
            relative = member.name.removeprefix(PACKAGE_PREFIX)
            if relative in payload:
                raise ValueError(f"Duplicate profile entry in qualification Core: {relative}")
            with archive.extractfile(member) as stream:
                payload[relative] = hashlib.file_digest(stream, "sha256").hexdigest()
    if not payload:
        raise ValueError("Qualification Core has no profile payload")
    return payload


def payload_from_tree(root):
    return {path.relative_to(root).as_posix(): accept.harness.sha(path)
            for path in root.rglob("*") if path.is_file()}


def stage(core, staging, destination, runs, definitions):
    core, staging, destination = (accept.filesystem_path(path.resolve()) for path in (core, staging, destination))
    if destination.exists() or destination.is_relative_to(staging):
        raise ValueError("The destination must be a new folder outside the original staging tree")
    profiles = [definitions["OmniRelease"], *definitions["UnityUpgradeEnvironments"].values()]
    configured = {profile["converterProfile"] for profile in profiles}
    if len(configured) != len(profiles) or any(not item or any(separator in item for separator in "/\\:") for item in configured):
        raise ValueError("Configured converter identities must be distinct file names")
    configured.update(accept.original_project_profile(profile)["converterProfile"] for profile in profiles)
    candidate = accept.harness.sha(core)
    payload = payload_from_core(core)
    if payload_from_tree(staging) != payload:
        raise ValueError("Staging does not match the qualification Core profile payload byte for byte")
    groups = {}
    for path in (staging / "Compatibility").glob("*.json"):
        identity = accept.read(path)["profileId"]
        if path.stem != identity or any(separator in identity for separator in "/\\:"):
            raise ValueError(f"Unexpected compatibility identity: {path}")
        groups.setdefault(identity.split("@", 1)[0], set()).add(identity)
    required = set()
    for primary, retained in groups.items():
        required.update(retained & configured or ({primary} if primary in retained else retained))
    if not required or len(runs) != len(required) or len({run.resolve() for run in runs}) != len(required):
        raise ValueError("Supply one distinct qualification Run per required retained converter profile")
    records = {}
    for run in runs:
        result = qualify_record.draft(run)
        profile_id = result["profileId"]
        if result["qualificationPackageSha256"] != candidate or profile_id not in required or profile_id in records:
            raise ValueError(f"Qualification Run refers to a different Core or an unexpected/duplicate profile: {run}")
        records[profile_id] = result["verification"]

    receipt = {"qualificationPackageSha256": candidate, "profiles": {}, "signed": False}
    with tempfile.TemporaryDirectory(prefix="omni-profile-", dir=destination.parent) as scratch:
        bundle = accept.filesystem_path(Path(scratch) / "VersionedUrp~")
        shutil.copytree(staging, bundle)
        if payload_from_tree(bundle) != payload:
            raise ValueError("Staging changed while the signing input was copied")
        for profile_id, record in records.items():
            path = bundle / "Compatibility" / (profile_id + ".json")
            profile = accept.read(path)
            if profile["profileId"] != profile_id or any(
                    item["runId"] == record["runId"] for item in profile["verification"]):
                raise ValueError(f"Unexpected profile identity or duplicate Run: {profile_id}")
            profile["verification"].append(record)
            accept.harness.write(path, profile)
            receipt["profiles"][profile_id] = {"runId": record["runId"], "descriptorSha256": accept.harness.sha(path)}
        bundle.rename(destination)
    return receipt


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("core", type=Path)
    parser.add_argument("staging", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("runs", nargs="+", type=Path)
    options = parser.parse_args()
    try:
        result = stage(options.core, options.staging, options.destination, options.runs,
                       accept.read(accept.HERE / "profiles.json"))
    except (OSError, ValueError, RuntimeError, KeyError) as error:
        parser.exit(2, f"Signing input unavailable: {error}\n")
    print(json.dumps(result, ensure_ascii=False, indent=2))

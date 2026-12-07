"""Validate separately observed Manager UI evidence without treating an API test as user input."""
import hashlib
import json
from pathlib import Path
import re
import shutil
import sys
from uuid import uuid4


CASES = {"zero": (0, "no-match"), "multiple": (2, "multiple-matches"),
         "unsupported": (0, "unsupported-environment")}
ARTIFACTS = {"nativeInput", "screen", "editorLog", "assetSnapshotBefore", "assetSnapshotAfter"}
PROJECT_ROOTS = ("Assets", "Packages", "ProjectSettings")
SHA256 = re.compile(r"[a-f0-9]{64}")


def file_hash(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify_asset_snapshot(path):
    snapshot = json.loads(path.read_text(encoding="utf-8-sig"))
    fingerprint = snapshot.get("treeSha256") if isinstance(snapshot, dict) else None
    if (not isinstance(snapshot, dict) or snapshot.get("roots") != list(PROJECT_ROOTS)
            or not isinstance(snapshot.get("project"), str) or not Path(snapshot["project"]).is_absolute()
            or not isinstance(fingerprint, str) or not SHA256.fullmatch(fingerprint)):
        raise ValueError(f"The snapshot must fingerprint all authored project roots: {path}")


def load(path, profile, package_sha, representative_sha=None):
    if path is None:
        raise ValueError("Manager UI evidence is required for zero, multiple, and unsupported converter cases")
    path = path.resolve()
    payload = path.read_bytes()
    evidence = json.loads(payload.decode("utf-8-sig"))
    expected_editor = {"version": profile["unity"], "revision": profile["revision"]}
    if (not isinstance(evidence, dict) or evidence.get("schemaVersion") != 1 or evidence.get("packageSha256") != package_sha
            or evidence.get("editor") != expected_editor or evidence.get("inputRoute") != "OS"):
        raise ValueError("Manager UI evidence must describe this candidate, Editor and OS input route")
    baseline = evidence.get("representativeSourceSha256")
    if (not isinstance(baseline, str) or not SHA256.fullmatch(baseline)
            or (representative_sha is not None and baseline != representative_sha)):
        raise ValueError("Manager UI evidence does not identify this representative sample source")
    cases = evidence.get("cases")
    if not isinstance(cases, dict) or cases.keys() != CASES.keys():
        raise ValueError("Expected exactly the three Manager UI compatibility cases")
    verified = {}
    for name, (matches, reason) in CASES.items():
        observed = cases[name]
        if not isinstance(observed, dict):
            raise ValueError(f"The Manager UI case must be an object: {name}")
        text = observed.get("displayedReason")
        if (type(observed.get("matchCount")) is not int or observed["matchCount"] != matches
                or observed.get("reason") != reason or observed.get("action") != "switch-to-logarithmic"
                or observed.get("outcome") != "BlockedBeforeAssetWrite" or not isinstance(text, str) or not text.strip()):
            raise ValueError(f"The observed Manager stop, count or visible reason is missing: {name}")
        files = observed.get("artifacts")
        if not isinstance(files, dict) or files.keys() != ARTIFACTS:
            raise ValueError(f"Expected OS input, screen, Editor log and both asset snapshots: {name}")
        verified[name] = {}
        for kind, item in files.items():
            if (not isinstance(item, dict) or not isinstance(item.get("path"), str) or not item["path"].strip()
                    or not isinstance(item.get("sha256"), str) or not SHA256.fullmatch(item["sha256"])):
                raise ValueError(f"Invalid Manager UI artifact identity: {name}/{kind}")
            relative = Path(item["path"])
            artifact = (path.parent / relative).resolve()
            if relative.is_absolute() or not artifact.is_relative_to(path.parent) or artifact == path:
                raise ValueError(f"The Manager UI artifact must be within its evidence folder: {name}/{kind}")
            if not artifact.is_file() or artifact.stat().st_size == 0 or file_hash(artifact) != item["sha256"]:
                raise ValueError(f"The Manager UI artifact is missing or changed: {name}/{kind}")
            verified[name][kind] = artifact
        before = files["assetSnapshotBefore"]["sha256"]
        after = files["assetSnapshotAfter"]["sha256"]
        if before != after or verified[name]["assetSnapshotBefore"] == verified[name]["assetSnapshotAfter"]:
            raise ValueError(f"Separate before and after snapshots must prove identical asset state: {name}")
        verify_asset_snapshot(verified[name]["assetSnapshotBefore"])
        signature = f"Initialize engine version: {profile['unity']} ({profile['revision']})"
        with verified[name]["editorLog"].open(encoding="utf-8-sig", errors="replace") as log:
            if not any(line.rstrip("\r\n") == signature for line in log):
                raise ValueError(f"Manager UI Editor log does not identify the required revision: {name}")
    return evidence, hashlib.sha256(payload).hexdigest(), verified


def archive(path, profile, package_sha, representative_sha, expected_sha, destination):
    evidence, digest, verified = load(path, profile, package_sha, representative_sha)
    original = path.read_bytes()
    if digest != expected_sha or hashlib.sha256(original).hexdigest() != expected_sha:
        raise ValueError("Manager UI evidence changed after the Run input fingerprint was made")
    destination.mkdir()
    (destination / "source-manifest.json").write_bytes(original)
    for name, files in verified.items():
        (destination / name).mkdir()
        for kind, source in files.items():
            item = evidence["cases"][name]["artifacts"][kind]
            target = destination / name / (kind + source.suffix)
            shutil.copyfile(source, target)
            if file_hash(target) != item["sha256"]:
                raise ValueError(f"Manager UI evidence changed during archive: {name}/{kind}")
            item["path"] = target.relative_to(destination).as_posix()
    manifest = destination / "manager-ui.json"
    evidence["sourceManifestSha256"] = expected_sha
    manifest.write_text(json.dumps(evidence, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return manifest


def assemble(capture, output):
    from accept import digest_tree, select_profile, source_project

    capture = capture.resolve()
    output = output.resolve()
    draft = json.loads(capture.read_text(encoding="utf-8-sig"))
    profiles = json.loads(Path(__file__).with_name("profiles.json").read_text(encoding="utf-8"))
    profile = select_profile(profiles, "UnityUpgrade", draft["environment"])
    package = Path(draft["package"])
    representative = source_project({"corpus": Path(draft["corpus"])}, profile, profile["representative"])
    baseline = digest_tree(representative, PROJECT_ROOTS)
    package_sha = file_hash(package)
    if package_sha != draft["packageSha256"]:
        raise ValueError("The selected Omni package changed. Open a new Manager observation for this package.")
    result = {
        "schemaVersion": 1, "packageSha256": package_sha,
        "editor": {"version": profile["unity"], "revision": profile["revision"]},
        "inputRoute": "OS", "representativeSourceSha256": baseline, "cases": {},
    }
    projects = set()
    artifact_root = output.parent / ("artifacts-" + uuid4().hex)
    for name, (count, reason) in CASES.items():
        supplied = draft["cases"][name]
        observed_count = int(supplied["matchCount"])
        if observed_count != count and not (name == "multiple" and observed_count > count):
            raise ValueError(f"Unexpected observed Manager match count: {name}")
        before = Path(supplied["assetSnapshotBefore"])
        verify_asset_snapshot(before)
        project = Path(json.loads(before.read_text(encoding="utf-8-sig"))["project"]).resolve()
        if project in projects:
            raise ValueError("Capture the three Manager cases in separate isolated projects")
        projects.add(project)
        folder = artifact_root / name
        folder.mkdir(parents=True, exist_ok=True)
        artifacts = {}
        for kind in ARTIFACTS:
            source = Path(supplied[kind]).resolve(strict=True)
            target = folder / (kind + source.suffix)
            if source != target:
                shutil.copyfile(source, target)
            artifacts[kind] = {"path": target.relative_to(output.parent).as_posix(), "sha256": file_hash(target)}
        result["cases"][name] = {
            "matchCount": count, "reason": reason, "action": "switch-to-logarithmic",
            "outcome": "BlockedBeforeAssetWrite", "displayedReason": supplied["displayedReason"], "artifacts": artifacts,
        }
    staged = output.with_suffix(".pending.json")
    try:
        staged.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        load(staged, profile, package_sha, baseline)
        staged.replace(output)
    finally:
        staged.unlink(missing_ok=True)


if __name__ == "__main__":
    import argparse
    from accept import digest_tree

    if len(sys.argv) == 4 and sys.argv[1] == "assemble":
        assemble(Path(sys.argv[2]), Path(sys.argv[3]))
        sys.exit(0)

    parser = argparse.ArgumentParser(description="Capture one read-only asset snapshot around a real Manager UI operation")
    parser.add_argument("project", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    project = args.project.resolve()
    output = args.output.resolve()
    if output.is_relative_to(project) or any(not (project / folder).is_dir() for folder in PROJECT_ROOTS):
        parser.error("Supply an isolated Unity project and an output outside that project")
    snapshot = {"project": str(project), "roots": list(PROJECT_ROOTS), "treeSha256": digest_tree(project, PROJECT_ROOTS)}
    with output.open("x", encoding="utf-8") as stream:
        json.dump(snapshot, stream, indent=2)
        stream.write("\n")

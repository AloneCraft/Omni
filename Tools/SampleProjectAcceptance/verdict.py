"""Release verdict R1-R12 for one candidate SHA-256 (reads evidence only; starts no Unity).

The scope file names the receipt, the formal run and the evidence for checks a person performs.
Every Run under the results root with the same candidate SHA is listed, so a later green Run cannot
hide an earlier failure: each failed attempt must be classified, and product failures block release.
"""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import struct
import sys
import zlib

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
sys.path.insert(0, str(HERE))
import accept  # noqa: E402
import provenance  # noqa: E402
import sample_visual  # noqa: E402

HARNESS = ("accept.py", "profiles.json", "run.py", "SampleAcceptance.cs", "SamplePlayerAcceptance.cs",
           "RepresentativeAcceptance.cs", "sample_visual.py", "visual-policy.json")
MANUAL = {"R7": "feature fixture (Terrain/SpeedTree/Grass) passed or agreed limitations",
          "R9": "scope agreement (HDRP/BiRP scenes, conv2d/convdef/ecs, Grass)",
          "R10": "clean import into a new project", "R11": "one Manager UI round trip",
          "R12": "README/CHANGELOG match the tested scope and known limitations"}
FAILURE_KINDS = ("environment", "harness")
EDITOR_SCENE_STEPS = ("baseline", "installed", "convert", "repeat", "restore", "reenter")


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def sha_file(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def candidate_runs(results, package_sha):
    runs = []
    for report in Path(results).glob("*/report.json"):
        try:
            if read(report).get("inputs", {}).get("packageSha256") == package_sha:
                runs.append(report.parent.resolve())
        except (OSError, ValueError):
            continue
    return sorted(runs)


def harness_committed(repo=REPO):
    """The harness that judged the run must be the committed one, unchanged in the checkout."""
    problems = []
    for name in HARNESS:
        relative = (HERE / name).relative_to(repo).as_posix()
        tracked = subprocess.run(["git", "-C", str(repo), "ls-files", "--error-unmatch", relative],
                                 capture_output=True).returncode == 0
        dirty = subprocess.check_output(["git", "-C", str(repo), "status", "--porcelain", "--", relative],
                                        encoding="utf-8").strip()
        if not tracked or dirty:
            problems.append(f"{relative} is {'not committed' if not tracked else 'modified'}")
    return problems


def expected_release_scenes(inventory_pin, roster):
    data = Path(inventory_pin["path"]).read_bytes()
    if hashlib.sha256(data).hexdigest() != inventory_pin["sha256"]:
        raise ValueError("Scene inventory SHA-256 differs from the release scope")

    expected = {}
    for sample in json.loads(data)["samples"]:
        name = sample["name"]
        if name in expected:
            raise ValueError(f"Scene inventory repeats sample {name}")
        paths = set()
        for scene in sample["scenes"]:
            selected = scene["staticHarnessSceneSelected"]
            if type(selected) is not bool:
                raise ValueError(f"{name}: invalid staticHarnessSceneSelected value")
            if selected:
                path = scene["path"]
                if not isinstance(path, str) or not path or path in paths:
                    raise ValueError(f"{name}: invalid or duplicate Scene {path!r}")
                paths.add(path)
        if not paths:
            raise ValueError(f"{name}: no Scenes selected in the inventory")
        expected[name] = paths
    if set(expected) != set(roster):
        raise ValueError("Scene inventory does not match the release roster")
    return expected


def require_scene_paths(scenes, expected, label):
    if not isinstance(scenes, list) or any(not isinstance(scene, str) for scene in scenes):
        raise ValueError(f"{label} Scene list is malformed")
    found = set(scenes)
    if len(found) != len(scenes):
        raise ValueError(f"{label} Scene list contains duplicate paths")
    if found != expected:
        raise ValueError(f"{label} Scene scope differs: missing={sorted(expected - found)}, extra={sorted(found - expected)}")


def evidence_mapping(evidence, roster):
    manifest = evidence / "sample-evidence.json"
    if not manifest.is_file():
        return None
    mapping = read(manifest)
    if not isinstance(mapping, dict) or set(mapping) != set(roster):
        raise ValueError("sample-evidence.json does not match the release roster")
    return mapping


def sample_proof(run, evidence, name, mapping):
    fresh = (evidence / "results" / name).resolve()
    proof = accept.inside(Path(mapping[name]).resolve() if mapping is not None else fresh, run)
    if proof != fresh:
        reuse = read(evidence / "reused" / (name + ".json"))
        if (not isinstance(reuse, dict) or reuse.get("status") != "Passed"
                or Path(reuse["evidence"]).resolve() != proof or not proof.is_dir()
                or accept.digest_tree(proof) != reuse.get("sha256")):
            raise ValueError("Reused evidence does not match its checkpoint")
    return proof


def editor_evidence_problems(run, evidence, roster, expected_scenes):
    try:
        mapping = evidence_mapping(evidence, roster)
    except (OSError, ValueError) as error:
        problem = f"Editor evidence manifest is invalid: {error}"
        return [problem], [problem]

    scene_problems, visual_problems = [], []
    for name in roster:
        try:
            proof = sample_proof(run, evidence, name, mapping)
        except (OSError, ValueError, RuntimeError, TypeError, KeyError) as error:
            scene_problems.append(f"{name}: {error}")
            visual_problems.append(f"{name}: {error}")
            continue
        if expected_scenes is not None:
            for step in EDITOR_SCENE_STEPS:
                try:
                    scenes = read(proof / (step + ".json"))["scenes"]
                    if not isinstance(scenes, list) or any(not isinstance(scene, dict) for scene in scenes):
                        raise ValueError("Scene list is malformed")
                    require_scene_paths([scene["path"] for scene in scenes if not scene.get("exclusion")],
                                        expected_scenes[name], "Editor")
                except (OSError, ValueError, TypeError, KeyError) as error:
                    scene_problems.append(f"{name}/{step}: {error}")
        try:
            parity = read(proof / "visual-parity.json")
            if not isinstance(parity, dict) or parity.get("outcome") != "Passed":
                raise ValueError("Standard parity is not Passed")
        except (OSError, ValueError) as error:
            visual_problems.append(f"{name}: {error}")
    return scene_problems, visual_problems


def verify_representative_images(proof):
    report = read(proof / "render.json")
    if not isinstance(report, dict) or report.get("passed") is not True or report.get("errors") != []:
        raise ValueError("Representative render report is not a clean pass")

    def capture(name):
        image = sample_visual.decode_png(proof / (name + ".png"))
        if image[:2] != (256, 256):
            raise ValueError(f"{name} has unexpected dimensions: {image[:2]}")
        return image

    standard_near, standard_far = "01-standard-near", "reference-standard-100m"
    omni_near, omni_far, omni_huge = "02-omni-near", "03-omni-100m", "04-omni-1e21"
    images = {name: capture(name) for name in (standard_near, standard_far, omni_near, omni_far, omni_huge)}
    controls = [(name, name + "-target-off") for name in images]
    controls.extend((name, name + "-shadow-off") for name in (standard_near, omni_near))
    controls.extend((name, name + "-fog-off") for name in (standard_far, omni_far))
    for name, control in controls:
        if sample_visual.differing_fraction(images[name], capture(control), 16) <= 16 / (256 * 256):
            raise ValueError(f"{control} did not prove a visible contribution")
    for first, second in ((standard_near, omni_near), (standard_far, omni_far), (omni_near, omni_huge)):
        if sample_visual.differing_fraction(images[first], images[second], 16) != 0:
            raise ValueError(f"{first} / {second} differs beyond the representative render threshold")


def verify_player_execution(proof, expected, without_camera, step="build", grass_mode=None):
    require_scene_paths(read(proof / (step + ".json"))["scenes"], expected, "Build")
    filename = "player-check.json" if step == "build" else "standard-player-check.json"
    check = read(proof / filename)
    if not isinstance(check, dict) or check.get("outcome") != "Passed":
        raise ValueError(f"{filename} is not Passed")
    if check.get("expectedWithoutCamera") != without_camera:
        raise ValueError(f"{filename} camera exceptions differ from the Editor observations")
    outcome, reason = accept.inspect_player(proof, step, without_camera, require_grass=grass_mode is not None,
                                            grass_mode=grass_mode)
    if outcome != "Passed":
        raise ValueError(f"{step} Player execution is {outcome}: {reason}")


def player_evidence_problems(run, evidence, editor_evidence, roster, expected_scenes):
    try:
        mapping = evidence_mapping(evidence, roster)
        editor_mapping = evidence_mapping(editor_evidence, roster)
    except (OSError, ValueError) as error:
        return [f"Player evidence manifest is invalid: {error}"]
    problems = []
    for name in roster:
        try:
            proof = sample_proof(run, evidence, name, mapping)
            editor = sample_proof(run, editor_evidence, name, editor_mapping)
            without_camera = accept.expected_without_camera(editor)
            verify_player_execution(proof, expected_scenes[name], without_camera,
                                    grass_mode="radial" if name == "grass" else None)
            if name == "grass":
                verify_player_execution(proof, expected_scenes[name], without_camera, "build-standard", "standard")
                pair = read(proof / "grass-player-pair.json")
                if not isinstance(pair, dict) or pair.get("outcome") != "Passed":
                    raise ValueError("Grass Player pair is not Passed")
                comparison = accept.compare_grass_player_pair(proof)
                if comparison["outcome"] != "Passed":
                    raise ValueError(comparison["reason"])
        except (OSError, ValueError, RuntimeError, TypeError, KeyError) as error:
            problems.append(f"{name}: {error}")
    return problems


def evaluate(scope, results, catalog, repo=REPO):
    rows = {}

    def row(key, ok, detail):
        rows[key] = {"outcome": "Passed" if ok else "Failed", "detail": detail}

    receipt = read(scope["receipt"])
    archive = Path(scope["archive"])
    problems = provenance.verify(receipt, archive, release=True)
    package_sha = receipt.get("packageSha256")
    run = Path(scope["formalRun"]).resolve()
    report = read(run / "report.json")
    inputs = report.get("inputs", {})
    if inputs.get("packageSha256") != package_sha:
        problems.append("Formal run used a different candidate")
    if sha_file(run / "Omni.tgz") != package_sha:
        problems.append("Formal run's frozen archive differs")
    row("R1", not problems, problems or "receipt, archive and formal run agree")

    stages, stage_problems = report.get("stages", {}), []
    for stage in accept.STAGES:
        entry = stages.get(stage, {})
        if entry.get("status") != "Passed":
            stage_problems.append(f"{stage} is {entry.get('status')}")
            continue
        proof = accept.inside(Path(entry["evidence"]).resolve(), run)
        if not proof.is_dir() or accept.digest_tree(proof) != entry.get("sha256"):
            stage_problems.append(f"{stage} evidence changed since it passed")
    current = {name: sha_file(HERE / name) for name in HARNESS}
    harness_problems = harness_committed(repo)
    if inputs.get("harness") != current:
        harness_problems.append("Formal run was judged by a different harness than the committed one")
    if not inputs.get("full"):
        stage_problems.append("Formal run is not a full run")
    prefs = inputs.get("editorPrefs")
    if prefs is None:
        stage_problems.append("Formal run did not record EditorPrefs")
    for key, stage in (("R2", "environment"), ("R3", "shaders"), ("R4", "render")):
        found = [p for p in stage_problems if p.startswith(stage)]
        if stage == "render" and not found and not harness_problems:
            try:
                profile = read(HERE / "profiles.json")["OmniRelease"]
                evidence = Path(stages[stage]["evidence"]) / "results" / profile["representative"]
                verify_representative_images(accept.inside(evidence.resolve(), run))
            except (OSError, ValueError, RuntimeError, TypeError, KeyError, struct.error, zlib.error) as error:
                found.append(f"Representative image evidence is invalid: {error}")
        row(key, not found and not harness_problems, found + harness_problems or f"{stage} passed")

    roster = sorted(item["name"] for item in read(catalog)["samples"] if item["role"] == "convert")
    requested = sorted(inputs.get("requested", []))
    sample_problems = [p for p in stage_problems if p.startswith("samples") or "full run" in p or "EditorPrefs" in p]
    if requested != roster:
        sample_problems.append(f"Run scope differs from the catalog: missing={sorted(set(roster) - set(requested))}")
    if inputs.get("catalogSha256") != sha_file(catalog):
        sample_problems.append("Catalog changed since the formal run")
    attempts, unexplained = [], []
    classified = {(item["run"], item["sample"], item["stage"]): item for item in scope.get("classifiedFailures", [])}
    listed = {Path(path).resolve() for path in scope.get("runs", [])} | {run}
    for other in candidate_runs(results, package_sha):
        if other not in listed:
            unexplained.append(f"Run {other.name} used this candidate but is not listed in the scope")
        history = other / "sample-attempts.json"
        for attempt in (read(history) if history.is_file() else []):
            if attempt["outcome"] == "Passed":
                continue
            attempts.append(dict(attempt, run=other.name))
            item = classified.get((other.name, attempt["sample"], attempt["stage"]))
            if item is None or item.get("kind") not in FAILURE_KINDS or not item.get("reason"):
                unexplained.append(f"{other.name}/{attempt['stage']}/{attempt['sample']} {attempt['outcome']} is unclassified or product")
    expected_scenes, inventory_problem = None, None
    try:
        expected_scenes = expected_release_scenes(scope["sceneInventory"], roster)
    except (OSError, ValueError, KeyError, TypeError) as error:
        inventory_problem = f"Scene inventory is unavailable or invalid: {error}"
    samples_entry = stages.get("samples", {})
    if samples_entry.get("status") == "Passed":
        if inventory_problem:
            sample_problems.append(inventory_problem)
        editor_problems, visual_problems = editor_evidence_problems(
            run, Path(samples_entry["evidence"]), roster, expected_scenes)
        sample_problems.extend(editor_problems)
    else:
        visual_problems = ["samples stage did not pass"]
    row("R5", not sample_problems and not unexplained,
        sample_problems + unexplained or f"{len(roster)} samples matched the inventory in every Editor phase")
    row("R6", not visual_problems, visual_problems or "every sample matches Standard (or agreed Unavailable)")

    player_problems = [p for p in stage_problems if p.startswith("player")]
    player_entry = stages.get("player", {})
    if player_entry.get("status") == "Passed":
        if inventory_problem:
            player_problems.append(inventory_problem)
        elif samples_entry.get("status") != "Passed":
            player_problems.append("Editor observations for Player camera exceptions are unavailable")
        else:
            player_problems.extend(player_evidence_problems(
                run, Path(player_entry["evidence"]), Path(samples_entry["evidence"]), roster, expected_scenes))
    row("R8", not player_problems, player_problems or f"{len(roster)} Players passed")

    for key, label in MANUAL.items():
        item = scope.get("manual", {}).get(key)
        missing = []
        if not item:
            missing.append(f"no evidence recorded for {label}")
        else:
            for field in ("evidence", "sha256", "recordedBy", "recordedAt"):
                if not item.get(field):
                    missing.append(f"{field} is missing")
            if item.get("evidence") and item.get("sha256"):
                path = Path(item["evidence"])
                if not path.is_file() or sha_file(path) != item["sha256"]:
                    missing.append("evidence file is missing or changed")
        row(key, not missing, missing or item.get("summary", label))

    ordered = {key: rows[key] for key in sorted(rows, key=lambda k: int(k[1:]))}
    releasable = all(value["outcome"] == "Passed" for value in ordered.values()) and len(ordered) == 12
    return {"candidateSha256": package_sha, "formalRun": str(run), "releasable": releasable,
            "requirements": ordered, "failedAttempts": attempts}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--scope", type=Path, required=True)
    parser.add_argument("--results", type=Path, required=True, help="results root holding every Run ID")
    parser.add_argument("--catalog", type=Path, required=True, help="corpus _maintenance/samples.json")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    verdict = evaluate(read(args.scope), args.results, args.catalog)
    text = json.dumps(verdict, ensure_ascii=False, indent=2)
    if args.output:
        args.output.write_text(text, encoding="utf-8")
    print(text)
    return 0 if verdict["releasable"] else 1


if __name__ == "__main__":
    raise SystemExit(main())

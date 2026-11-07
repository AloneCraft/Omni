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
import sys

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
sys.path.insert(0, str(HERE))
import accept  # noqa: E402
import provenance  # noqa: E402

HARNESS = ("accept.py", "profiles.json", "run.py", "SampleAcceptance.cs", "SamplePlayerAcceptance.cs",
           "RepresentativeAcceptance.cs", "sample_visual.py", "visual-policy.json")
MANUAL = {"R7": "feature fixture (Terrain/SpeedTree/Grass) passed or agreed limitations",
          "R9": "scope agreement (HDRP/BiRP scenes, conv2d/convdef/ecs, Grass)",
          "R10": "clean import into a new project", "R11": "one Manager UI round trip",
          "R12": "README/CHANGELOG match the tested scope and known limitations"}
FAILURE_KINDS = ("environment", "harness")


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
    visual_problems = []
    samples_entry = stages.get("samples", {})
    if samples_entry.get("status") == "Passed":
        evidence = Path(samples_entry["evidence"])
        mapping = read(evidence / "sample-evidence.json") if (evidence / "sample-evidence.json").is_file() else {}
        for name in roster:
            folder = Path(mapping.get(name, evidence / "results" / name))
            parity = folder / "visual-parity.json"
            if not parity.is_file() or read(parity).get("outcome") != "Passed":
                visual_problems.append(f"{name}: Standard parity is not Passed")
    else:
        visual_problems.append("samples stage did not pass")
    row("R5", not sample_problems and not unexplained, sample_problems + unexplained or f"{len(roster)} samples passed")
    row("R6", not visual_problems, visual_problems or "every sample matches Standard (or agreed Unavailable)")

    player_problems = [p for p in stage_problems if p.startswith("player")]
    player_entry = stages.get("player", {})
    if player_entry.get("status") == "Passed":
        evidence = Path(player_entry["evidence"])
        for name in roster:
            check = evidence / "results" / name / "player-check.json"
            if not check.is_file() or read(check).get("outcome") != "Passed":
                player_problems.append(f"{name}: Player check is not Passed")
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

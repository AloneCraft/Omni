"""Read acceptance evidence and plan the next verification without launching Unity."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def timestamp(value):
    result = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if result.tzinfo is None:
        raise ValueError("Timestamp requires a timezone")
    return result


def seconds_between(start, end):
    seconds = (timestamp(end) - timestamp(start)).total_seconds()
    if seconds < 0:
        raise ValueError("End precedes start")
    return seconds


def union_seconds(intervals):
    total = 0.0
    end = None
    for start, stop in sorted(intervals):
        if stop < start:
            raise ValueError("Invalid interval")
        if end is None or start > end:
            total += (stop - start).total_seconds()
        elif stop > end:
            total += (stop - end).total_seconds()
        end = max(end, stop) if end is not None else stop
    return total


def evidence(path):
    path = Path(path)
    if not path.is_file():
        return {"path": str(path), "status": "Unavailable", "reason": "Missing evidence"}
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    result = {"path": str(path), "sha256": digest, "status": "Unavailable"}
    try:
        if path.suffix == ".xml":
            data = ET.parse(path).getroot()
            count = int(data.get("total", data.get("testcasecount", "0")))
            passed, failed = int(data.get("passed", "0")), int(data.get("failed", "0"))
            result["count"] = count
            # A run with no executed test (empty, all skipped or inconclusive) is not a verdict either way.
            if count <= 0 or passed + failed == 0:
                result["reason"] = "No test passed or failed"
            elif failed > 0:
                result["status"] = "Failed"
            elif data.get("result") == "Passed":
                result["status"] = "Passed"
            else:
                result["reason"] = "Result is not Passed although no test failed"
        elif path.suffix == ".json":
            data = read(path)
            status = data.get("outcome", data.get("status"))
            # Arbitrary successful experiment JSON is not a formal package acceptance.
            result["status"] = status if status in ("Passed", "Failed", "NotRun", "Unavailable") else "Unavailable"
            if isinstance(data.get("passed"), bool):
                result["status"] = "Passed" if data["passed"] and not data.get("failure") and not data.get("errors") else "Failed"
            # A process receipt (run.py *.process.json) carries no product verdict; an abnormal exit
            # or compile error only means the observation's premise broke, never a reproduced failure.
            if "exitCode" in data and (data["exitCode"] != 0 or data.get("compileErrors")):
                if result["status"] != "Failed":
                    result.update(status="Unavailable", reason="Process ended abnormally without a product failure verdict")
            restore_keys = ("sourceRestored", "sampleRestored", "packageRestored", "generatedAbsent", "candidateFilesRemoved")
            if path.name == "restoration.json":
                checks = [data[key] for key in restore_keys if key in data]
                before, after = data.get("before"), data.get("after")
                if isinstance(before, dict) and isinstance(after, dict):
                    checks.append(before == after)
                if "changed" in data:
                    checks.append(data["changed"] == [])
                result["status"] = "Passed" if checks and all(check is True for check in checks) else "Failed" if checks else "Unavailable"
            if isinstance(data.get("stages"), dict):
                result["stages"] = {key: row.get("status", row.get("outcome", "Unavailable"))
                                    if isinstance(row, dict) else row for key, row in data["stages"].items()}
            if isinstance(data.get("samples"), list):
                result["samples"] = {row["name"]: {key: row.get(key, "Unavailable")
                                      for key in ("outcome", "player", "visualReview")} for row in data["samples"]}
    except (ValueError, ET.ParseError, TypeError, KeyError) as error:
        result.update(status="Unavailable", reason=str(error))
    return result


def resolve(base, value):
    path = Path(value)
    return (base / path).resolve() if not path.is_absolute() else path.resolve()


def inspect_run(path):
    """Collect observations, not a new verdict for legacy experiments."""
    path = Path(path)
    result = {"path": str(path), "receipts": [], "evidence": [], "errors": []}
    if not path.is_dir():
        result["errors"].append("Run directory is missing")
        return result
    candidates = [path / name for name in ("report.json", "result.json", "workflow-result.json", "restoration.json")]
    result_roots = [path / "results"]
    result_roots += [child / "results" for child in path.iterdir() if child.is_dir()
                     and child.name.startswith(("environment-", "shaders-", "render-", "samples-", "player-"))]
    candidates += sorted(p for root in result_roots for p in root.glob("*/*.xml"))
    result["evidence"] = [evidence(p) for p in candidates if p.is_file()]
    for p in sorted(p for root in result_roots for p in root.glob("*/*.process.json")):
        try:
            data = read(p)
            row = {"path": str(p), "stage": p.name.removesuffix(".process.json"),
                   "sample": p.parent.name, "status": "Failed" if data.get("exitCode") != 0 or data.get("compileErrors") else "ProcessCompleted",
                   "started": data.get("started"), "ended": data.get("ended"), "seconds": None}
            if row["started"] and row["ended"]:
                row["seconds"] = seconds_between(row["started"], row["ended"])
            row["failureHints"] = []
            if row["status"] == "Failed":
                if data.get("compileErrors"):
                    row["failureHints"].append("Compile")
                log = Path(data["log"]) if data.get("log") else None
                if log and log.is_file():
                    with log.open("rb") as stream:
                        head = stream.read(65536)
                        stream.seek(max(0, log.stat().st_size - 131072))
                        text = (head + stream.read(131072)).decode("utf-8", errors="replace")
                    for marker, category in (("Shader error in", "Shader"), ("unresolved", "Reference"),
                                             ("RestoreRequested", "Recovery"), ("License", "Environment")):
                        if marker in text:
                            row["failureHints"].append(category)
                row["classificationNote"] = "Hints only; confirm cause from the recorded experiment"
            result["receipts"].append(row)
        except (ValueError, OSError, TypeError) as error:
            result["errors"].append(str(p) + ": " + str(error))
    return result


def plan_issue(issue, base):
    """Each step must cite concrete evidence; descriptions never confer a pass."""
    order = ("reproduction", "regression", "product", "package", "ordinary", "restoration", "render", "player")
    steps = {}
    next_step = None
    for key in order:
        refs = issue.get("evidence", {}).get(key, [])
        rows = []
        for ref in refs:
            row = evidence(resolve(base, ref["path"]))
            if not ref.get("sha256") or row.get("sha256") != ref["sha256"]:
                row.update(status="Unavailable", reason="Evidence fingerprint missing or changed")
            row["expected"] = ref.get("expected", "Passed") if key == "reproduction" else "Passed"
            rows.append(row)
        # Product/package integration needs an explicit verified artifact, not a test pass.
        valid = bool(rows) and all(row["status"] == row["expected"] and row["status"] in ("Passed", "Failed") for row in rows)
        if key in ("product", "package"):
            valid = valid and bool(issue.get(key + "Sha256"))
        steps[key] = {"status": "Passed" if valid else "Failed" if any(row["status"] == "Failed" for row in rows) else "Unavailable", "evidence": rows}
        if not valid and next_step is None:
            next_step = key
    experiments = issue.get("experiments", [])
    signatures = Counter((x.get("hypothesis"), x.get("inputSha256"), x.get("action")) for x in experiments)
    return {"id": issue["id"], "symptom": issue.get("symptom"), "steps": steps,
            "next": next_step, "nextAction": issue.get("actions", {}).get(next_step),
            "duplicateExperiments": sum(count - 1 for count in signatures.values()),
            "investigation": experiments, "formalAcceptance": "Unavailable"}


def report_case(case, base, now=None):
    now = now or datetime.now(timezone.utc).isoformat()
    start = timestamp(case["acceptanceStarted"])
    stop = timestamp(case.get("completedAt") or now)
    if stop < start:
        raise ValueError("Case ends before acceptance starts")
    preparation = seconds_between(case["chatStarted"], case["acceptanceStarted"])
    rows, intervals, seen = [], [], set()
    for entry in case.get("runs", []):
        path = resolve(base, entry["path"])
        if path in seen:
            raise ValueError("Duplicate Run membership: " + str(path))
        seen.add(path)
        row = inspect_run(path)
        row.update(kind=entry["kind"], scope=entry.get("scope"), issue=entry.get("issue"),
                   membership=entry.get("membership", "Unverified"),
                   candidate=entry.get("candidateSha256"), cache=entry.get("cache", "Unknown"))
        rows.append(row)
        for receipt in row["receipts"]:
            if receipt["seconds"] is not None:
                left, right = max(start, timestamp(receipt["started"])), min(stop, timestamp(receipt["ended"]))
                if left < right:
                    if row["membership"] == "Confirmed":
                        intervals.append((left, right))
    process_sum = sum((b - a).total_seconds() for a, b in intervals)
    union = union_seconds(intervals)
    elapsed = (stop - start).total_seconds()
    formal = []
    for row in rows:
        if row["kind"] == "formal":
            times = [(timestamp(p["started"]), timestamp(p["ended"])) for p in row["receipts"] if p["seconds"] is not None]
            observations = [e for e in row["evidence"] if Path(e["path"]).name == "report.json"]
            stages = observations[0].get("stages", {}) if observations else {}
            complete = all(stages.get(s) == "Passed" for s in ("environment", "shaders", "render", "samples", "player"))
            formal.append({"path": row["path"], "complete": complete,
                           "observedSpanSeconds": (max(b for a, b in times) - min(a for a, b in times)).total_seconds() if times else None,
                           "scope": row["scope"], "candidate": row["candidate"], "cache": row["cache"]})
    cycles = []
    for cycle in case.get("cycles", []):
        cycles.append({**cycle, "seconds": seconds_between(cycle["changeReady"], cycle["verifiedAt"]) if cycle.get("verifiedAt") else None})
    activities = {}
    for activity in case.get("activities", []):
        left, right = max(start, timestamp(activity["started"])), min(stop, timestamp(activity["ended"]))
        if left < right:
            activities.setdefault(activity["kind"], []).append((left, right))
    result = {"schemaVersion": 1, "caseId": case["id"], "observedAt": now, "scope": case["scope"],
              "toolSha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
              "timing": {"preparationSeconds": preparation, "A": formal, "B": cycles,
                         "C": {"elapsedSeconds": elapsed, "complete": bool(case.get("completedAt")),
                               "processSumSeconds": process_sum, "processUnionSeconds": union,
                               "unclassifiedSeconds": elapsed - union,
                               "note": "Only Confirmed run membership contributes to attributed process time. Unclassified includes unassigned runs, missing records, investigation, edits, recovery and waiting."}},
              "runs": rows, "issues": [plan_issue(issue, base) for issue in case.get("issues", [])],
              "recordedActivitySeconds": {key: union_seconds(value) for key, value in activities.items()},
              "tenfold": {"status": "Unmeasured", "requiredRatio": 0.1}}
    result["iteration"] = {"runCount": len(rows), "processCount": sum(len(row["receipts"]) for row in rows),
                           "stageCounts": dict(Counter(receipt["stage"] for row in rows for receipt in row["receipts"])),
                           "candidateCount": len({row["candidate"] for row in rows if row["candidate"]}),
                           "unknownCandidateRuns": sum(not row["candidate"] for row in rows)}
    baseline = case.get("baseline")
    if baseline:
        baseline_case = read(resolve(base, baseline))
        if baseline_case["scope"] != case["scope"]:
            result["tenfold"]["reason"] = "Scope mismatch"
        elif not baseline_case.get("completedAt") or not case.get("completedAt"):
            result["tenfold"]["reason"] = "Both cases require a completed interval"
        else:
            previous = seconds_between(baseline_case["acceptanceStarted"], baseline_case["completedAt"])
            ratio = elapsed / previous if previous > 0 else None
            result["tenfold"].update(status="RequiresAcceptanceEvidence", ratio=ratio,
                                     withinTimeBudget=ratio is not None and ratio <= 0.1)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--case", type=Path, required=True)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--discover", type=Path, nargs="+")
    parser.add_argument("--output-case", type=Path)
    args = parser.parse_args()
    case = read(args.case)
    base = args.case.resolve().parent
    if args.discover:
        if not args.output_case or args.output_case.exists():
            parser.error("Discovery requires a new output-case path")
        start = timestamp(case["acceptanceStarted"])
        found = {resolve(base, row["path"]) for row in case.get("runs", [])}
        # Resolve before moving the case file so existing relative references remain valid.
        for row in case.get("runs", []):
            row["path"] = str(resolve(base, row["path"]))
        for root in args.discover:
            for directory in sorted(root.iterdir()):
                if not directory.is_dir() or directory.resolve() in found:
                    continue
                receipts = list((directory / "results").glob("*/*.process.json"))
                receipts += list(directory.glob("*-*/results/*/*.process.json"))
                qualifies = False
                for receipt in receipts:
                    try:
                        value = read(receipt).get("started")
                        if value and timestamp(value) >= start:
                            qualifies = True
                            break
                    except (OSError, ValueError):
                        continue
                if qualifies:
                    case.setdefault("runs", []).append({"path": str(directory.resolve()), "kind": "historical", "membership": "Unverified", "cache": "Unknown"})
                    found.add(directory.resolve())
        # Existing issue paths stay relative to their original case directory.
        for issue in case.get("issues", []):
            for refs in issue.get("evidence", {}).values():
                for ref in refs:
                    ref["path"] = str(resolve(base, ref["path"]))
        if case.get("baseline"):
            case["baseline"] = str(resolve(base, case["baseline"]))
        with args.output_case.open("x", encoding="utf-8") as stream:
            json.dump(case, stream, ensure_ascii=False, indent=2)
        base = args.output_case.resolve().parent
    result = report_case(case, base)
    text = json.dumps(result, ensure_ascii=False, indent=2)
    if args.output:
        if args.output.exists():
            parser.error("Output exists; choose a new report path")
        with args.output.open("x", encoding="utf-8") as stream:
            stream.write(text + "\n")
    print(text)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

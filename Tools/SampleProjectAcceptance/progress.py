"""Progress of one acceptance Run, computed from its receipts (read-only, no BGO query).

The rough remaining time is this Run's median recorded Editor process time per sample × unfinished
samples. It includes converter preparation and counts shared processes once. Player is reported as
unmeasured until a Player step of this Run has finished.
"""
import argparse
from collections import defaultdict
from datetime import datetime, timezone
import json
from pathlib import Path
import statistics

import run_measurements

STEPS = ("baseline", "import", "installed", "convert", "repeat", "restore", "reenter")
EARLY_STAGES = ("environment", "shaders", "render")


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def seconds(receipt):
    start, end = (datetime.fromisoformat(receipt[key]) for key in ("started", "ended"))
    return (end - start).total_seconds()


def latest(run, prefix):
    folders = sorted((path for path in run.glob(prefix + "-*") if path.is_dir()), key=lambda p: p.stat().st_mtime)
    return folders[-1] if folders else None


def early_stage_interruption(run, stages, tasks):
    attempts = [task for task in tasks if task.get("submittedAt") or task.get("startedAt")]
    if not attempts:
        return None
    task = max(attempts, key=lambda row: datetime.fromisoformat(row.get("submittedAt") or row["startedAt"]))
    if (task.get("status") not in ("Cancelled", "Abandoned", "Failed", "TimedOut")
            or not task.get("startedAt") or not task.get("endedAt")):
        return None
    start = datetime.fromisoformat(task["startedAt"])
    end = datetime.fromisoformat(task["endedAt"])
    observed = []
    for stage in EARLY_STAGES:
        if stages.get(stage) != "NotRun":
            continue
        for marker in run.glob(f"{stage}-*/results/*/active-process.json"):
            record = read(marker)
            started = record.get("started")
            if started and start <= datetime.fromisoformat(started) <= end:
                observed.append((datetime.fromisoformat(started), stage, marker))
    if not observed:
        return None
    _, stage, marker = max(observed)
    return {"stage": stage, "sample": marker.parent.name, "evidence": str(marker.relative_to(run)),
            "taskId": task.get("id"), "status": task["status"], "reason": task.get("reason")}


def active_sample(samples, names, attempts, stage="samples", tasks=()):
    if samples is None or not (samples / "corpus-execution.json").is_file():
        return None, None
    marker = samples / "corpus-execution.json"
    record = read(marker)
    name = record.get("activeSample")
    if record.get("stage") != stage or name not in names:
        return None, None
    observed = marker.stat().st_mtime
    # If the worker recorded an outcome after the marker, the sample had finished
    # before the worker updated the marker for the next sample.
    if any(row.get("at") and datetime.fromisoformat(row["at"]).timestamp() >= observed
           for row in attempts if row["stage"] == stage and row["sample"] == name):
        return None, None
    for task in tasks:
        start, end = task.get("startedAt"), task.get("endedAt")
        if (task.get("status") in ("Cancelled", "Abandoned", "Failed", "TimedOut")
                and start and end
                and datetime.fromisoformat(start).timestamp() <= observed <= datetime.fromisoformat(end).timestamp()):
            return name, task
    running = [task for task in tasks if task.get("status") == "Running" and task.get("startedAt")]
    if running and all(datetime.fromisoformat(task["startedAt"]).timestamp() > observed for task in running):
        return None, None
    return name, None


def stage_rows(names, attempts, metrics, active, interrupted):
    recent = {(row["stage"], row["sample"]): row for row in attempts}
    nonpasses = defaultdict(list)
    for row in attempts:
        if row["outcome"] in ("Failed", "Unavailable"):
            nonpasses[(row["stage"], row["sample"])].append(row)
    reused = {(row["stage"], row["sample"]): row for row in metrics["checkpointReuses"]}
    scene_counts = {}
    process_counts = {}
    for scene in metrics["scenes"]:
        stage = "samples" if scene["platform"] == "Editor" else "player"
        key = stage, scene["sample"]
        scene_counts[key] = scene_counts.get(key, 0) + 1
    for process in metrics["processes"]:
        stage = "samples" if process["category"] == "editorProcess" else "player"
        key = stage, process["sample"]
        process_counts[key] = process_counts.get(key, 0) + 1
    result = []
    for stage in ("samples", "player"):
        for name in names:
            key = stage, name
            attempt = recent.get(key, {})
            reuse = reused.get(key, {})
            state = attempt.get("outcome", "NotRun")
            if name == active[stage]:
                state = "Interrupted" if interrupted[stage] else "Running"
            result.append({"stage": stage, "sample": name, "status": state,
                           "latestEvidence": attempt.get("evidence"), "latestReason": attempt.get("reason"),
                           "nonPassingAttempts": nonpasses[key],
                           "checkpointEvidence": reuse.get("evidence"), "processReceipts": process_counts.get(key, 0),
                           "sceneReceipts": scene_counts.get(key, 0)})
    return result


def summarize(run, plan=None, broker_status=None, broker_tasks=()):
    run = Path(run)
    report = read(run / "report.json")
    broker = run / "broker-result.json"
    tasks = broker_tasks or ((read(broker).get("task") or {},) if broker.is_file() else ())
    names = report["inputs"].get("requested", [])
    attempts = read(run / "sample-attempts.json") if (run / "sample-attempts.json").is_file() else []
    outcome = {row["sample"]: row["outcome"] for row in attempts if row["stage"] == "samples"}
    recorded = {row["sample"]: row for row in attempts if row["stage"] == "samples"}
    samples = latest(run, "samples")
    active, interruption = active_sample(samples, names, attempts, tasks=tasks)
    if active is not None:
        outcome.pop(active, None)
    outcome = {name: value for name, value in outcome.items() if value != "NotRun"}
    totals, running, visual = [], active, {"scenes": 0, "passed": 0, "failed": 0, "unavailable": 0}
    finished_samples = set()
    for name in names:
        folder = samples / "results" / name if samples else None
        previous = recorded.get(name, {}).get("evidence")
        if name != active and previous and (folder is None or not folder.is_dir()):
            proof = Path(previous).resolve()
            if proof.is_relative_to(run.resolve()) and proof.name == name and proof.is_dir():
                folder = proof
        receipts = [folder / (step + ".process.json") for step in STEPS] if folder else []
        present = [path for path in receipts if path.is_file()]
        if name != active and (len(present) == len(STEPS) or name in outcome):
            finished_samples.add(name)
            if len(present) == len(STEPS):
                durations = {}
                converter = folder / "prepare-converter.process.json"
                measured = [*present, converter] if converter.is_file() else present
                for path in measured:
                    receipt = read(path)
                    durations[receipt.get("processReceipt", path.name)] = seconds(receipt)
                totals.append(sum(durations.values()))
        elif present and running is None and not broker_tasks:
            running = name
        parity = folder / "visual-parity.json" if folder else None
        if parity and parity.is_file():
            for row in read(parity).get("rows", []):
                visual["scenes"] += 1
                visual[row["outcome"].lower()] = visual.get(row["outcome"].lower(), 0) + 1
    counts = {state: sum(value == state for value in outcome.values()) for state in ("Passed", "Failed", "Unavailable")}
    not_run = len(names) - len(finished_samples) - (running is not None)
    median = statistics.median(totals) if totals else None
    left = len(names) - len(finished_samples)
    player = latest(run, "player")
    active_player, player_interruption = active_sample(player, names, attempts, "player", tasks)
    unmeasured = [] if player and any(player.glob("results/*/build-player/process.json")) else ["player"]
    stages = {stage: entry.get("status") for stage, entry in report["stages"].items()}
    early_interruption = early_stage_interruption(run, stages, tasks)
    if early_interruption is not None:
        stages[early_interruption["stage"]] = "Interrupted"
    if interruption is not None:
        stages["samples"] = "Interrupted"
    if player_interruption is not None:
        stages["player"] = "Interrupted"
    metrics = run_measurements.observe(run, names)
    detail = None
    if plan is not None:
        planned_sources = {name: row.get("sourceTreeSha256") for name, row in plan["samples"].items()}
        inputs = report["inputs"]
        sources = {name: inputs.get("sources", {}).get(name, {}).get("sha256") for name in names}
        if (plan["candidateSha256"] != inputs.get("packageSha256") or planned_sources != sources
                or plan["environment"] != inputs.get("environment")):
            raise ValueError("Work plan candidate, sample inputs or environment differ from the Run")
        players = {row["sample"]: row["outcome"] for row in attempts if row["stage"] == "player"}
        idle = broker_status not in ("Running", "Waiting", "Reserved")
        unresolved_stage = any(stages.get(stage) in ("Failed", "Unavailable")
                               for stage in ("environment", "shaders", "render", "samples"))
        blocked = bool(early_interruption or interruption or player_interruption) or (idle and unresolved_stage)
        detail = run_measurements.remaining(plan, metrics, {name for name in outcome if outcome[name] == "Passed"},
                                            {name for name in players if players[name] == "Passed"}, broker_status, blocked)
    return {
        "at": datetime.now(timezone.utc).isoformat(), "runId": run.name,
        "candidateSha256": report["inputs"].get("packageSha256"),
        "stages": stages,
        "progress": {"passed": counts["Passed"], "failed": counts["Failed"], "unavailable": counts["Unavailable"],
                     "finishedWithoutVerdict": len(finished_samples) - len(outcome),
                     "running": running if interruption is None else None,
                     "interrupted": active if interruption is not None else None, "notRun": not_run},
        "interruption": interruption,
        "playerInterruption": player_interruption,
        "stageInterruption": early_interruption,
        "visual": visual,
        "sampleStages": stage_rows(names, attempts, metrics, {"samples": running, "player": active_player},
                                   {"samples": interruption, "player": player_interruption}),
        "executionMeasurements": metrics,
        "remaining": {"execution": None if median is None or interruption or early_interruption else round(median * left / 60),
                      "unit": "minutes", "basis": "this Run's median recorded Editor process time per sample x samples left",
                      "medianSampleSeconds": median, "unmeasured": unmeasured, "detail": detail},
        "failures": {name: row.get("reason", "")[:200] for name, row in recorded.items()
                     if row["outcome"] not in ("Passed", "NotRun")},
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--work-plan", type=Path)
    parser.add_argument("--broker-status")
    parser.add_argument("--broker-snapshot", type=Path)
    args = parser.parse_args()
    plan = read(args.work_plan)["workPlan"] if args.work_plan else None
    tasks = [task for task in read(args.broker_snapshot).get("tasks", ())
             if task.get("operation") == f"omni-accept-{args.run.name}"] if args.broker_snapshot else ()
    print(json.dumps(summarize(args.run, plan, args.broker_status, tasks), ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

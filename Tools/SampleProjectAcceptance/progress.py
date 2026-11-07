"""Hourly progress of one acceptance Run, computed from its receipts (read-only, no BGO query).

The remaining time is this Run's median per-sample time × samples not yet finished; Player is reported
as unmeasured until a Player step of this Run has finished.
"""
import argparse
from datetime import datetime, timezone
import json
from pathlib import Path
import statistics

STEPS = ("baseline", "import", "installed", "convert", "repeat", "restore", "reenter")


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def seconds(receipt):
    start, end = (datetime.fromisoformat(receipt[key]) for key in ("started", "ended"))
    return (end - start).total_seconds()


def latest(run, prefix):
    folders = sorted((path for path in run.glob(prefix + "-*") if path.is_dir()), key=lambda p: p.stat().st_mtime)
    return folders[-1] if folders else None


def summarize(run):
    run = Path(run)
    report = read(run / "report.json")
    names = report["inputs"].get("requested", [])
    attempts = read(run / "sample-attempts.json") if (run / "sample-attempts.json").is_file() else []
    outcome = {row["sample"]: row["outcome"] for row in attempts if row["stage"] == "samples"}
    samples = latest(run, "samples")
    totals, running, visual = [], None, {"scenes": 0, "passed": 0, "failed": 0, "unavailable": 0}
    finished_samples = set()
    for name in names:
        folder = samples / "results" / name if samples else None
        receipts = [folder / (step + ".process.json") for step in STEPS] if folder else []
        present = [path for path in receipts if path.is_file()]
        if len(present) == len(STEPS) or name in outcome:
            finished_samples.add(name)
            if len(present) == len(STEPS):
                totals.append(sum(seconds(read(path)) for path in present))
        elif present and running is None:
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
    unmeasured = [] if player and any(player.glob("results/*/build-player/process.json")) else ["player"]
    return {
        "at": datetime.now(timezone.utc).isoformat(), "runId": run.name,
        "candidateSha256": report["inputs"].get("packageSha256"),
        "stages": {stage: entry.get("status") for stage, entry in report["stages"].items()},
        "progress": {"passed": counts["Passed"], "failed": counts["Failed"], "unavailable": counts["Unavailable"],
                     "finishedWithoutVerdict": len(finished_samples) - len(outcome),
                     "running": running, "notRun": not_run},
        "visual": visual,
        "remaining": {"execution": None if median is None else round(median * left / 60),
                      "unit": "minutes", "basis": "this Run's median per-sample time x samples left",
                      "medianSampleSeconds": median, "unmeasured": unmeasured},
        "failures": {row["sample"]: row["reason"][:200] for row in attempts
                     if row["stage"] == "samples" and row["outcome"] != "Passed"},
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    args = parser.parse_args()
    print(json.dumps(summarize(args.run), ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

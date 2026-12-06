"""Process and scene measurements across attempts of one acceptance Run."""
from collections import Counter, defaultdict
from datetime import datetime
import json
import math
from pathlib import Path
import re
import statistics

from work_plan import EDITOR_SCENE_STEPS


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig")) if path.is_file() else {}


def duration(receipt):
    if not receipt.get("started") or not receipt.get("ended"):
        return None
    started, ended = (datetime.fromisoformat(receipt[key]) for key in ("started", "ended"))
    seconds = (ended - started).total_seconds()
    return seconds if seconds >= 0 else None


def usable_seconds(value):
    return type(value) in (int, float) and math.isfinite(value) and value >= 0


def process_item(folder, path, category, phase):
    raw = read(path)
    name = raw.get("processReceipt", path.name)
    if Path(name).name != name:
        raise ValueError(f"Unexpected process receipt reference: {name}")
    evidence = path.with_name(name)
    key = (raw.get("processId"), raw.get("processStartFileTimeUtc"))
    if not all(key):
        key = (str(evidence),)
    return key, {"sample": folder.name, "attempt": folder.parents[1].name, "category": category,
                 "phase": phase, "evidence": str(path), "exitCode": raw.get("exitCode"), "seconds": duration(raw),
                 "processId": raw.get("processId"), "log": raw.get("log")}


def editor_records(folder):
    for step in ("baseline", "import", "installed", "prepare-converter", "grass-lifecycle", *EDITOR_SCENE_STEPS[2:]):
        path = folder / f"{step}.process.json"
        if path.is_file():
            yield process_item(folder, path, "editorProcess", step)


def editor_scenes(folder):
    for step in EDITOR_SCENE_STEPS:
        path = folder / f"{step}.json"
        for scene in read(path).get("scenes", ()):
            if scene.get("exclusion") or not scene.get("timing"):
                continue
            yield {"sample": folder.name, "attempt": folder.parents[1].name, "platform": "Editor",
                   "phase": step, "scene": scene["path"], "timing": scene["timing"], "evidence": str(path)}


def player_records(folder):
    for step, mode in (("build", "omni"), ("build-standard", "standard")):
        path = folder / f"{step}.process.json"
        if path.is_file():
            yield process_item(folder, path, "playerBuildEditorProcess", mode)
        path = folder / f"{step}-player/process.json"
        if path.is_file():
            yield process_item(folder, path, "playerProcess", mode)


def player_scenes(folder):
    for step, mode in (("build", "omni"), ("build-standard", "standard")):
        for path in sorted((folder / f"{step}-player").glob("scene-*.timing.json")):
            timing = read(path)
            yield {"sample": folder.name, "attempt": folder.parents[1].name, "platform": "Windows x64 / Mono / D3D12",
                   "phase": mode, "scene": timing["scene"], "timing": timing, "evidence": str(path)}


def add_observation(series, observations, row, phase, seconds):
    series[phase].append(seconds)
    observation = {"phase": phase, "seconds": seconds, "sample": row["sample"],
                   "attempt": row["attempt"], "evidence": row["evidence"], "scene": row.get("scene")}
    if "buildPipelineResult" in row:
        observation["buildPipelineResult"] = row["buildPipelineResult"]
    observations.append(observation)


def add_scene_times(series, observations, scenes, prefix):
    for scene in scenes:
        timing = scene["timing"]
        if timing.get("status") != "Completed":
            continue
        for field, seconds in timing.items():
            if field.endswith("Seconds") and usable_seconds(seconds):
                add_observation(series, observations, scene, f"{prefix}.{field}.{scene['phase']}", seconds)


def add_editor_overhead(series, observations, processes, scenes):
    by_project = defaultdict(list)
    for scene in scenes:
        by_project[(scene["attempt"], scene["sample"])].append(scene)
    for process in processes:
        phase, length = process["phase"], process["seconds"]
        if process["category"] != "editorProcess" or process["exitCode"] not in (0, None) or length is None:
            continue
        matching_phases = EDITOR_SCENE_STEPS[2:] if phase == "grass-lifecycle" else (phase,)
        matching = [row["timing"].get("totalSeconds") for row in by_project[process["attempt"], process["sample"]]
                    if row["phase"] in matching_phases]
        if matching and all(usable_seconds(item) for item in matching) and sum(matching) <= length:
            add_observation(series, observations, process, f"editorProcessOutsideScenes.{phase}", length - sum(matching))


def editor_startup(row, run):
    log = row["log"]
    if not log:
        return {}
    path = Path(log).resolve()
    if not path.is_relative_to(run) or not path.is_file():
        return {}
    values = {}
    with path.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            if line.startswith("##utp:") and '"ProjectInfo"' in line:
                try:
                    timing = json.loads(line[len("##utp:"):])
                except json.JSONDecodeError:
                    continue
                if timing.get("processId") == row["processId"]:
                    for key in ("projectLoad", "projectInit", "assetDatabaseRefresh", "sceneOpening"):
                        if usable_seconds(timing.get(key)):
                            values[key] = timing[key]
            elif "Initiated by InitialRefreshV2" in line and "initialRefresh" not in values:
                match = re.search(r"Asset Pipeline Refresh .*?: Total: (\d+(?:\.\d+)?) seconds", line)
                if match:
                    values["initialRefresh"] = float(match[1])
    return values


def player_build_log_seconds(log, process_id, build_succeeded):
    """Read Unity's BuildPlayerInfo duration in seconds for one completed build."""
    if not process_id or not log.is_file():
        return None
    matches = []
    with log.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            if not line.startswith("##utp:") or '"PlayerBuildInfo"' not in line:
                continue
            try:
                event = json.loads(line[len("##utp:"):])
            except json.JSONDecodeError:
                continue
            if (event.get("type") == "PlayerBuildInfo" and event.get("version") == 2
                    and event.get("phase") == "Immediate" and event.get("processId") == process_id
                    and event.get("success") is build_succeeded):
                measured = event.get("duration")
                if usable_seconds(measured):
                    matches.append(measured / 1000)
    return matches[0] if len(matches) == 1 else None


def observe(run, names):
    run = Path(run).resolve()
    processes, scene_records, reuse_events, observations = {}, [], [], []
    nonpassing_processes = []
    series = defaultdict(list)
    for stage, process_records, scene_source in (("samples", editor_records, editor_scenes),
                                                  ("player", player_records, player_scenes)):
        for attempt in sorted(run.glob(stage + "-*")):
            for path in sorted((attempt / "reused").glob("*.json")):
                checkpoint = read(path)
                if path.stem in names and checkpoint.get("status") == "Passed":
                    reuse_events.append({"sample": path.stem, "stage": stage, "attempt": attempt.name,
                                         "evidence": checkpoint.get("evidence")})
            for folder in sorted((attempt / "results").glob("*")):
                if not folder.is_dir() or folder.name not in names:
                    continue
                for key, observation in process_records(folder):
                    processes.setdefault(key, observation)
                scene_records.extend(scene_source(folder))
                if stage == "player":
                    for step, mode in (("build", "omni"), ("build-standard", "standard")):
                        build = read(folder / f"{step}.json")
                        if build.get("result") not in ("Succeeded", "Failed"):
                            continue
                        elapsed = build.get("buildPipelineSeconds")
                        row = {"sample": folder.name, "attempt": attempt.name, "evidence": str(folder / f"{step}.json"),
                               "buildPipelineResult": build["result"]}
                        if usable_seconds(elapsed):
                            add_observation(series, observations, row, f"playerBuild.{mode}", elapsed)
                        log = folder / f"{step}.log"
                        process = read(folder / f"{step}.process.json")
                        log_seconds = player_build_log_seconds(log, process.get("processId"), build["result"] == "Succeeded")
                        process_seconds = duration(process)
                        if log_seconds is not None and process_seconds is not None and log_seconds <= process_seconds:
                            add_observation(series, observations, dict(row, evidence=str(log)), f"playerBuildLog.{mode}", log_seconds)
    for row in processes.values():
        if row["seconds"] is None:
            continue
        if row["exitCode"] not in (0, None):
            observed = dict(row, termination="TimedOut" if row["exitCode"] == -1 else "NonzeroExit")
            if row["category"] == "playerBuildEditorProcess":
                build_step = "build-standard" if row["phase"] == "standard" else "build"
                build_report = Path(row["evidence"]).with_name(build_step + ".json")
                observed["buildPipelineReceipt"] = str(build_report) if build_report.is_file() else None
            nonpassing_processes.append(observed)
            continue
        add_observation(series, observations, row, f"{row['category']}.{row['phase']}", row["seconds"])
        if row["category"] in ("editorProcess", "playerBuildEditorProcess"):
            for key, elapsed in editor_startup(row, run).items():
                log_row = dict(row, evidence=row["log"])
                add_observation(series, observations, log_row, f"editorStartup.{key}.{row['phase']}", elapsed)
    editor = [row for row in scene_records if row["platform"] == "Editor"]
    player = [row for row in scene_records if row["platform"] != "Editor"]
    add_scene_times(series, observations, editor, "editorScene")
    add_scene_times(series, observations, player, "playerScene")
    add_editor_overhead(series, observations, processes.values(), editor)
    process_counts = Counter(row["category"] for row in processes.values())
    return {"counts": {"editorLaunchReceipts": process_counts["editorProcess"], "editorSceneReceipts": len(editor),
                       "playerBuildProcessReceipts": process_counts["playerBuildEditorProcess"],
                       "playerLaunchReceipts": process_counts["playerProcess"], "playerSceneReceipts": len(player),
                       "checkpointReuseEvents": len(reuse_events)},
            "timing": {key: {"observations": len(samples), "medianSeconds": statistics.median(samples)}
                       for key, samples in sorted(series.items())},
            "scope": "Receipts across all attempts. Processes terminated before a receipt may be absent.",
            "processes": list(processes.values()), "scenes": scene_records, "checkpointReuses": reuse_events,
            "observations": observations, "nonpassingProcessMeasurements": nonpassing_processes}


def remaining(plan, metrics, finished_editor, finished_player, broker_status, gate_blocked=False):
    outstanding = Counter()
    for name, entry in plan["samples"].items():
        editor, player = entry["editor"], entry["player"]
        if name not in finished_editor and editor["action"] == "Execute":
            outstanding.update(f"editorProcess.{phase}" for phase in editor["launches"])
        if name not in finished_player and player["action"] == "Execute":
            for build in player["builds"]:
                mode = build["mode"]
                outstanding.update((f"playerBuildEditorProcess.{mode}", f"playerProcess.{mode}"))
    known, unknown = {}, {}
    for phase, units in sorted(outstanding.items()):
        median = metrics["timing"].get(phase, {}).get("medianSeconds")
        if median is None:
            unknown[phase] = units
        else:
            known[phase] = {"remaining": units, "medianSeconds": median, "estimateSeconds": units * median}
    wait = "SharedResources" if broker_status in ("Waiting", "Reserved") else "UnresolvedGate" if gate_blocked else None
    return {"execution": known, "unmeasured": unknown, "fullyMeasured": not unknown,
            "knownExecutionSeconds": sum(row["estimateSeconds"] for row in known.values()),
            "externalWait": wait, "externalWaitSeconds": None,
            "basis": "Current Run median per process phase. Includes active sample work at project granularity."}

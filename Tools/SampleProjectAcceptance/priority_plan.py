"""Order independent formal project groups using measured marginal execution costs."""
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import statistics
import subprocess

import run_measurements


PLAN_FILE = "priority-plan.json"
BASELINE_UNITY = "6000.6.8f1"
WEIGHTS = {"change": 5, "incident": 4, "impact": 3, "unverified": 2}
GATES = ("signature/preflight", "environment", "shaders", "render", "samples", "player")
RISK_CASES = {
    "LargeWorld": ("reenter", "restore", "large-world"),
    "TrailEffect": ("stock-render", "trail"),
    "KeepFrame": ("stock-render", "renderer-feature"),
    "GlitchEffect": ("stock-render", "renderer-feature"),
    "DistortTunnel": ("stock-render", "renderer-feature"),
}
LARGE_WORLD_REPRODUCTIONS = {"convsss", "convsssfwd"}


def change_features(path):
    pieces = path.lower().replace("\\", "/").split("/")
    filename = pieces[-1]
    if "tests" in pieces or not filename.endswith((".cs", ".shader", ".hlsl", ".asmdef")):
        return []
    features = set()
    if "grass" in filename or any("grass" in part for part in pieces[:-1]):
        features.update(("grass", "shadow", "reenter", "player"))
    if "converter" in pieces or "urpactivate" in filename or "urpprofile" in filename:
        features.update(("convert", "repeat", "restore", "reenter"))
    if any(key in filename for key in ("omnimanager", "renderingmode", "omniswitch", "materialstate")):
        features.update(("convert", "restore", "reenter"))
    if any(key in filename for key in ("player", "buildvalidator", "buildprocessor")):
        features.update(("player", "startup"))
    if any(key in filename for key in ("rendererfeature", "decal", "keepframe", "glitch", "distort")):
        features.update(("stock-render", "renderer-feature"))
    if any(key in filename for key in ("depth", "floatingorigin", "projection")):
        features.add("large-world")
    if "trail" in filename:
        features.update(("stock-render", "trail"))
    return sorted(features)


def from_diff(repo, bounds):
    def git(*arguments):
        return subprocess.run(["git", "-C", str(repo), *arguments], check=True, capture_output=True).stdout

    def commit(revision):
        return git("rev-parse", "--verify", "--end-of-options", revision + "^{commit}").decode("ascii").strip()

    base = commit(bounds["base"])
    target = commit(bounds["target"]) if bounds.get("target") else None
    changed = git("diff", "--name-only", "-z", base, *([target] if target else []), "--").decode("utf-8").split("\0")
    return {"base": base, "target": target, "paths": sorted(path for path in changed if path)}


def history(paths):
    measurements = []
    for path in paths:
        run = Path(path).resolve(strict=True)
        report = run_measurements.read(run / "report.json")
        inputs = report["inputs"]
        metrics = run_measurements.observe(run, inputs.get("requested", inputs.get("sources", {})))
        for item in metrics["observations"]:
            source = inputs.get("sources", {}).get(item["sample"], {})
            measurements.append(dict(item, runId=run.name, unity=inputs["environment"]["unity"],
                                     sourceSha256=source.get("sha256"), core=inputs.get("packageSha256")))
    return measurements


def estimate(key, observations):
    phase, sample, digest, unity, core = key
    tiers = defaultdict(list)
    for row in observations:
        if row["phase"] != phase or not run_measurements.usable_seconds(row["seconds"]):
            continue
        if row["unity"] == unity:
            if row.get("sample") == sample:
                exact = digest and digest == row.get("sourceSha256") and core and core == row.get("core")
                tier = 0 if exact else 1
            else:
                tier = 2
        elif row["unity"] == BASELINE_UNITY:
            tier = 3 if row.get("sample") == sample else 4
        else:
            continue
        tiers[tier].append(row)
    if not tiers:
        return {"phase": phase, "basis": "Unmeasured", "seconds": None, "observations": 0, "sources": []}
    tier = min(tiers)
    rows = tiers[tier]
    origins = defaultdict(list)
    for row in rows:
        origins[(row.get("runId"), row["unity"], row.get("sample"))].append(row["seconds"])
    sources = [{"runId": run, "unity": editor, "sample": name, "observations": len(values),
                "medianSeconds": statistics.median(values)}
               for (run, editor, name), values in sorted(origins.items(), key=lambda item: repr(item[0]))]
    return {"phase": phase, "basis": ("MatchingProjectAndCore", "SameEnvironmentSampleEstimate",
            "SimilarSampleEstimate", "Unity668InitialEstimate", "Unity668InitialEstimate")[tier],
            "seconds": statistics.median(row["seconds"] for row in rows), "observations": len(rows), "sources": sources}


def metadata(stage, name, project, changes):
    scenes = sorted({Path(row["path"]).stem for row in project["scenes"]} & RISK_CASES.keys())
    features = {"player", "startup"} if stage == "player" else set(project["editor"]["sceneSteps"])
    if stage == "samples":
        for scene in scenes:
            features.update(RISK_CASES[scene])
        if name == "grass":
            features.update(("grass", "shadow"))
    relevant = [row for row in changes if features.intersection(row["features"])]
    direct = [row for row in relevant if stage == "player" or name in row.get("samples", ()) or
              any(set(row["features"]).intersection(RISK_CASES[scene]) for scene in scenes) or
              (name == "grass" and set(row["features"]).intersection(("grass", "shadow")))]
    incident = 2 if stage == "samples" and "LargeWorld" in scenes and name in LARGE_WORLD_REPRODUCTIONS else (
        1 if stage == "samples" and scenes else 0)
    impact = 2 if stage == "player" or incident == 2 or name == "grass" else 1
    return {"points": {"change": 2 if direct else 1 if relevant else 0, "incident": incident,
                       "impact": impact, "unverified": 2},
            "incidentScenes": scenes if stage == "samples" else [],
            "changeFiles": sorted({row["path"] for row in relevant}),
            "impactReason": ("Conversion, restoration or startup is affected" if impact == 2
                             else "A rendering or feature failure affects this case")}


def costs(stage, entry, calculator):
    if stage == "samples":
        return [calculator("editorProcess." + phase) for phase in entry["launches"]]
    return [calculator(phase + "." + build["mode"]) for build in entry["builds"] for phase in
            ("playerBuildEditorProcess", "playerProcess")]


def timing_detail(stage, entry, calculator):
    if stage == "samples":
        phases = [f"editorScene.totalSeconds.{phase}" for phase in entry["sceneSteps"]]
        phases += [f"editorProcessOutsideScenes.{phase}" for phase in entry["launches"]]
        phases += [f"editorStartup.{metric}.{phase}" for phase in entry["launches"]
                   for metric in ("projectLoad", "initialRefresh")]
    else:
        phases = [f"{phase}.{build['mode']}" for build in entry["builds"] for phase in
                  ("playerBuild", "playerScene.loadSeconds", "playerScene.captureSeconds")]
    return [calculator(phase) for phase in phases]


def coverage_score(policy, stage, name):
    # Coverage observations affect scheduling only. The checkpoint verifier owns all reuse decisions.
    entry = policy.get("coverage", {}).get(stage, {}).get(name)
    if entry is None:
        return 2
    if entry.get("status") not in ("Partial", "ObservedSameConditions") or not entry.get("evidence"):
        raise ValueError(f"Coverage for {stage}/{name} needs a recognized status and evidence")
    return 1 if entry["status"] == "Partial" else 0


def case_impact(policy, stage, name, details):
    entry = policy.get("caseMetadata", {}).get(stage, {}).get(name)
    if entry is None:
        return
    impact, reason = entry.get("impact"), entry.get("reason")
    if type(impact) is not int or impact not in (0, 1, 2) or not reason:
        raise ValueError(f"Impact for {stage}/{name} needs 0–2 and a reason")
    details["points"]["impact"] = impact
    details["impactReason"] = reason


def apply_recorded_incident(policy, stage, name, details):
    entry = policy.get("incidents", {}).get(stage, {}).get(name)
    if entry is None:
        return
    score, evidence = entry.get("score"), entry.get("evidence")
    if type(score) is not int or score not in (1, 2) or not isinstance(evidence, str) or not evidence:
        raise ValueError(f"An incident for {stage}/{name} needs a score of 1–2 and evidence")
    details["points"]["incident"] = max(details["points"]["incident"], score)
    details["incidentEvidence"] = evidence


def build(work, policy, observations, first):
    changes = policy.get("changes", [])
    if not isinstance(changes, list) or any(not isinstance(change, dict) or not isinstance(change.get("path"), str) or
            not isinstance(change.get("features"), list) or
            not all(isinstance(feature, str) for feature in change["features"]) for change in changes):
        raise ValueError("Priority change inputs need a file path and its affected feature list")
    unity = work["environment"]["unity"]
    core = work["candidateSha256"]
    execution, reuse, excluded = [], [], []
    pinned = {name: index for index, name in enumerate(first)}
    for stage, kind, dependency in (("samples", "editor", "render"), ("player", "player", "samples")):
        groups = []
        for name, project in work["samples"].items():
            entry = project[kind]
            row = {"stage": stage, "sample": name, "action": entry["action"],
                   "reason": entry.get("reason"), "evidence": entry.get("evidence")}
            if entry["action"] != "Execute":
                (reuse if entry["action"] == "Reuse" else excluded).append(row)
                continue
            row.update(metadata(stage, name, project, changes))
            row["points"]["unverified"] = coverage_score(policy, stage, name)
            case_impact(policy, stage, name, row)
            apply_recorded_incident(policy, stage, name, row)

            def measure(phase):
                return estimate((phase, name, project["sourceTreeSha256"], unity, core), observations)

            components = costs(stage, entry, measure)
            minutes = sum(item["seconds"] for item in components) / 60 if all(
                item["seconds"] is not None for item in components) else None
            numerator = sum(WEIGHTS[key] * value for key, value in row["points"].items())
            row.update(numerator=numerator, additionalMinutes=minutes, timeBasis=components,
                       supplementalTiming=timing_detail(stage, entry, measure),
                       priority=numerator / (1 + minutes) if minutes is not None else None,
                       requiredBefore=[dependency], requiredFirstSample=name in pinned,
                       group="Formal project lifecycle" if kind == "editor" else "Formal project Player configurations")
            groups.append(row)
        groups.sort(key=lambda row: (pinned.get(row["sample"], len(pinned)), row["priority"] is None,
                                    -(row["priority"] or 0), -row["numerator"], row["sample"]))
        execution.extend(groups)
    for index, row in enumerate(execution, start=1):
        row["position"] = index
    return {"schema": 1, "candidateSha256": core, "unity": unity, "weights": WEIGHTS, "requiredStages": list(GATES),
            "changeDiff": policy.get("resolvedDiff"),
            "changes": changes, "coverage": policy.get("coverage", {}),
            "caseMetadata": policy.get("caseMetadata", {}), "incidents": policy.get("incidents", {}),
            "firstSamples": first,
            "execution": execution, "reuse": reuse, "excluded": excluded,
            "unmeasuredOrdering": "After measured cases in the same dependency group; then numerator and sample name",
            "grouping": "One project per stage; preparation and builds are charged once per applicable configuration",
            "baselineUnity": BASELINE_UNITY, "measurementRuns": sorted({str(item.get("runId")) for item in observations
                                                                       if item.get("runId")})}


def order(plan, stage, names):
    ranked = [row["sample"] for row in plan["execution"] if row["stage"] == stage]
    saved = {row["sample"] for row in plan["reuse"] if row["stage"] == stage}
    if len(set(ranked)) != len(ranked) or set(ranked) | saved != set(names) or set(ranked) & saved:
        raise ValueError(f"Frozen priority plan scope differs for {stage}")
    first = set(plan["firstSamples"])
    prefix = [name for name in plan["firstSamples"] if name in names]
    return prefix + [name for name in ranked if name not in first] + [
        name for name in names if name in saved and name not in first]


def markdown(plan):
    def cell(value):
        return str(value).replace("|", "&#124;").replace("\n", " ")

    def decimal(value):
        return "未計測" if value is None else f"{value:.2f}"

    lines = ["# Omni 受入の実行順", "", f"Unity `{plan['unity']}` / Core `{plan['candidateSha256']}`",
             "", "必須工程 " + " → ".join(plan["requiredStages"]),
             "", "係数は変更 5、既知不具合 4、影響 3、未確認 2。"
             "同じ工程の所要時間を計測できない項目は、計測済みの項目に続けて分子とサンプル名で並べます。",
             "", "| 順序 | 工程 | サンプル | 変更 / 既知不具合 / 影響 / 未確認 | 分子 | 追加分 | 優先度 | 前提 |",
             "| ---: | --- | --- | --- | ---: | ---: | ---: | --- |"]
    for row in plan["execution"]:
        points = " / ".join(str(row["points"][key]) for key in WEIGHTS)
        required = ", ".join(row["requiredBefore"]) + ("、指定した先行サンプル" if row["requiredFirstSample"] else "")
        fields = (row["position"], row["stage"], row["sample"], points, row["numerator"],
                  decimal(row["additionalMinutes"]), decimal(row["priority"]), required)
        lines.append("| " + " | ".join(cell(item) for item in fields) + " |")
    lines.extend(("", "## 所要時間の根拠", "",
                  "| 工程 | サンプル | 計測の対象 | 秒 | 区分 | 元 Run / Unity / サンプル / 件数 |",
                  "| --- | --- | --- | ---: | --- | --- |"))
    for row in plan["execution"]:
        for item in row["timeBasis"]:
            origins = ", ".join(f"{source['runId']} / {source['unity']} / {source['sample']} / {source['observations']}"
                                for source in item["sources"])
            fields = (row["stage"], row["sample"], item["phase"], decimal(item["seconds"]), item["basis"], origins)
            lines.append("| " + " | ".join(cell(value) for value in fields) + " |")
    lines.extend(("", "## 再利用と対象外", "",
                  "| 工程 | サンプル | 判定 | 理由 | 証跡 |", "| --- | --- | --- | --- | --- |"))
    for row in (*plan["reuse"], *plan["excluded"]):
        fields = (row["stage"], row["sample"], row["action"], row["reason"], row["evidence"] or "")
        lines.append("| " + " | ".join(cell(value) for value in fields) + " |")
    return "\n".join(lines) + "\n"


def freeze(run, plan):
    path = run / PLAN_FILE
    with path.open("x", encoding="utf-8") as stream:
        json.dump(plan, stream, ensure_ascii=False, indent=2)
    return hashlib.sha256(path.read_bytes()).hexdigest()


def load(run, digest):
    path = run / PLAN_FILE
    if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != digest:
        raise ValueError("Frozen priority plan changed or is missing")
    return run_measurements.read(path)

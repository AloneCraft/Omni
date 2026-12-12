"""Static scene and process plan. Only existing verified checkpoints authorize reuse."""
from collections import defaultdict
import hashlib
import json
import os
from pathlib import Path


EDITOR_SCENE_STEPS = ("baseline", "installed", "convert", "repeat", "restore", "reenter")
BASELINE_PREPARATION = {
    "water": ("prepare-water-baseline", "PrepareWaterBaseline"),
    "fantasy": ("prepare-loader-pipeline", "PrepareFantasyLoaderPipeline"),
}
EXCLUDED_SCENE_PREFIXES = ("Assets/OmniAcceptance/", "Assets/BuildTools/", "Assets/Radial/")
UNSUPPORTED_SAMPLE_SCENES = {
    "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/BiRPFeatureExamplesScene.unity": "Built-in Render Pipeline sample outside URP support",
    "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/HDRPFeatureExampleScene.unity": "HDRP sample outside URP support",
    "Assets/Samples/Shader Graph/17.6.0/ParticleShaders/HDRP_Particles_Shaders.unity": "HDRP sample outside URP support",
    "Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/HDRPProductionReadyShaders.unity": "HDRP sample outside URP support",
    "Assets/Samples/Shader Graph/17.6.0/Terrain/Scenes/TerrainHDRP.unity": "HDRP sample outside URP support",
    "Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/HDRP_VFX_Learning_Templates.unity": "HDRP sample outside URP support",
}
RUNTIME_PROOF = (
    "effective Unity revision and resolved package contents",
    "complete scene dependencies and pre/post-conversion assets",
    "URP asset, Renderer Features, Quality, camera and graphics API",
    "converter, capture conditions, harness and verdict rules",
)


def native_path(path):
    path = Path(path).resolve()
    if os.name != "nt" or str(path).startswith("\\\\?\\"):
        return path
    native = str(path)
    return Path("\\\\?\\UNC\\" + native[2:] if native.startswith("\\\\") else "\\\\?\\" + native)


def file_digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def inventory(source):
    root = native_path(source)
    result = []
    for path in sorted((root / "Assets").rglob("*.unity")):
        relative = path.relative_to(root).as_posix()
        if path.is_file() and not relative.startswith(EXCLUDED_SCENE_PREFIXES):
            scene = {"path": relative, "sha256": file_digest(path)}
            if relative in UNSUPPORTED_SAMPLE_SCENES:
                scene["exclusion"] = UNSUPPORTED_SAMPLE_SCENES[relative]
            result.append(scene)
    settings = root / "ProjectSettings/EditorBuildSettings.asset"
    return result, file_digest(settings) if settings.is_file() else None


def stage_decision(stage, name):
    if stage is None:
        return {"action": "NotScheduled", "reason": "OutsideSelectedStages"}
    action = stage.get("samples", {}).get(name, stage["action"])
    checkpoint = stage.get("sampleEvidence", {}).get(name)
    if action == "Reuse":
        reason = "VerifiedSameRunCheckpoint" if checkpoint else "VerifiedStageEvidence"
    elif action == "NewRunRequired":
        reason = "RunInputsChanged"
    else:
        reason = "NoVerifiedSameRunEvidence"
    return {
        "action": action,
        "reason": reason,
        "evidence": (checkpoint or stage.get("evidence")) if action == "Reuse" else None,
    }


def add_saved_run_inventory(plan, run):
    """Describe a legacy preview using only the frozen runner's verified reuse decisions."""
    if "workPlan" in plan or not plan.get("matchingIdentity"):
        return
    inputs = json.loads((run / "report.json").read_text(encoding="utf-8-sig"))["inputs"]
    source_paths = {name: Path(inputs["sources"][name]["path"]) for name in inputs["requested"]}
    progress = run / "sample-progress.json"
    checkpoints = json.loads(progress.read_text(encoding="utf-8-sig")) if progress.is_file() else {}
    for stage in plan["stages"]:
        if stage["action"] == "Reuse" or "samples" not in stage or "sampleEvidence" in stage:
            continue
        proofs = checkpoints.get(stage["stage"], {})
        stage["sampleEvidence"] = {name: proofs[name]["evidence"]
                                   for name, action in stage.get("samples", {}).items() if action == "Reuse"}
    plan["workPlan"] = build(inputs, source_paths, plan["stages"])


def candidate_groups(scene_groups, input_digests):
    candidates = []
    for scene_sha, cases in sorted(scene_groups.items()):
        projects = {row["sample"] for row in cases}
        if len(projects) < 2:
            continue
        fingerprints = {input_digests[name] for name in projects}
        reason = "RuntimeIdentityUnverified"
        if None not in fingerprints and len(fingerprints) > 1:
            reason = "ProjectInputsDiffer"
        candidates.append({"sceneSha256": scene_sha, "cases": cases, "decision": "IndependentExecution",
                           "reason": reason, "requiredRuntimeEvidence": list(RUNTIME_PROOF)})
    return candidates


def build(inputs, sources, stages):
    by_stage = {row["stage"]: row for row in stages}
    scene_groups = defaultdict(list)
    counts = dict.fromkeys(("originalSamples", "sceneSlots", "outOfScopeSceneSlots", "distinctSceneContents", "editorSceneOperations",
                            "editorSceneOperationsToExecute", "editorLaunches", "editorLaunchesToExecute",
                            "playerBuilds", "playerBuildsToExecute",
                            "playerLaunches", "playerLaunchesToExecute", "playerSceneOperations",
                            "playerSceneOperationsToExecute"), 0)
    projects = {}
    input_digests = {}
    needs_converter = bool(inputs.get("environment", {}).get("converterProfile"))
    for name, source in sources.items():
        scenes, authored_settings = inventory(source)
        input_digests[name] = inputs["sources"].get(name, {}).get("sha256")
        counts["originalSamples"] += 1
        counts["sceneSlots"] += len(scenes)
        eligible_count = sum(not scene.get("exclusion") for scene in scenes)
        counts["outOfScopeSceneSlots"] += len(scenes) - eligible_count
        for scene in scenes:
            scene_groups[scene["sha256"]].append({"sample": name, "scene": scene["path"]})
        editor = stage_decision(by_stage.get("samples"), name)
        player = stage_decision(by_stage.get("player"), name)
        if editor["action"] != "NotScheduled":
            editor["sceneSteps"] = list(EDITOR_SCENE_STEPS)
            launches = ["baseline", "import", "installed"]
            if preparation := BASELINE_PREPARATION.get(name):
                launches.insert(0, preparation[0])
            if needs_converter:
                launches.append("prepare-converter")
            launches.extend(("grass-lifecycle",) if name == "grass" else EDITOR_SCENE_STEPS[2:])
            if name == "grass" and inputs.get("grassNearView"):
                grass_editor_steps = ("grass-editor-standard", "grass-editor-radial")
                launches.extend(grass_editor_steps)
                editor["sceneSteps"].extend(grass_editor_steps)
                editor["grassEditorViews"] = ["authored", "near"]
            editor["launches"] = launches
            scene_count = eligible_count * len(editor["sceneSteps"])
            counts["editorSceneOperations"] += scene_count
            counts["editorLaunches"] += len(launches)
            if editor["action"] == "Execute":
                counts["editorSceneOperationsToExecute"] += scene_count
                counts["editorLaunchesToExecute"] += len(launches)
        if player["action"] != "NotScheduled":
            builds = [{"mode": "standard", "buildStep": "build-standard"}] if name in ("grass", "water", "urpfog") else []
            builds.append({"mode": "omni", "buildStep": "build"})
            player.update(platform="Windows x64 / Mono / D3D12", builds=builds)
            for build in builds:
                build["playerLaunches"] = 1
                build["plannedScenes"] = eligible_count
            counts["playerBuilds"] += len(builds)
            counts["playerLaunches"] += len(builds)
            counts["playerSceneOperations"] += len(builds) * eligible_count
            if player["action"] == "Execute":
                counts["playerBuildsToExecute"] += len(builds)
                counts["playerLaunchesToExecute"] += len(builds)
                counts["playerSceneOperationsToExecute"] += len(builds) * eligible_count
        projects[name] = {"source": str(source), "sourceTreeSha256": input_digests[name],
                          "authoredBuildSettingsSha256": authored_settings, "scenes": scenes,
                          "editor": editor, "player": player}
    counts["distinctSceneContents"] = len(scene_groups)
    return {"sceneScope": "Source assets, subject to AssetDatabase and actual Player build receipts",
            "candidateSha256": inputs.get("packageSha256"), "environment": inputs.get("environment"), "platforms": {"Editor": "Unity",
            "WindowsPlayer": "Windows x64 / Mono / D3D12", "WebGPU": "OutOfScope"},
            "counts": counts, "samples": projects, "crossProjectCandidates": candidate_groups(scene_groups, input_digests)}

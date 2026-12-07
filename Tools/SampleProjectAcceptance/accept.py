"""Run versioned Core acceptance without opening the checkout in Unity."""
import argparse
import contextlib
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tarfile
import threading
import time
from datetime import datetime, timezone

import run as harness
import zlib

import sample_visual
import sample_dependencies
import issue_cases
import native_isolation
import provenance
import ui_compatibility
import priority_plan
import work_plan


HERE = Path(__file__).resolve().parent
STAGES = ("environment", "shaders", "render", "samples", "player")
PROFILE_NAMES = ("OmniRelease", "UnityUpgrade")


def selected_stages(full, has_samples, stop_after=None, with_player=False):
    """Select a prefix of the existing profile; stopping does not change input identity.

    with_player runs Player for a sample subset as an early check; only a full run is release evidence."""
    if with_player and not (full or has_samples):
        raise ValueError("With-player requires samples")
    selected = STAGES if full or with_player else STAGES[:4] if has_samples else STAGES[:3]
    if stop_after is None:
        return selected
    if stop_after not in selected:
        raise ValueError(f"Stage {stop_after} is not in the selected acceptance scope")
    return selected[:selected.index(stop_after) + 1]


def worker_arguments(args):
    arguments = ["-B", str(Path(__file__).resolve()), args.profile, "--config", str(args.config),
                 "--run-id", args.run_id, "--sha256", args.sha256, "--worker"]
    if getattr(args, "direct", False):
        arguments += ["--direct"]
    if getattr(args, "environment", None):
        arguments += ["--environment", args.environment]
    if args.samples:
        arguments += ["--samples", *args.samples]
    if args.full:
        arguments += ["--full"]
    if getattr(args, "qualify_converter", False):
        arguments += ["--qualify-converter"]
    if getattr(args, "standard_urp_config", False):
        arguments += ["--standard-urp-config"]
    if args.resume:
        arguments += ["--resume"]
    if args.stop_after:
        arguments += ["--stop-after", args.stop_after]
    if getattr(args, "with_player", False):
        arguments += ["--with-player"]
    if getattr(args, "first_samples", None):
        arguments += ["--first-samples", *args.first_samples]
    if getattr(args, "priority_input", None):
        arguments += ["--priority-input", str(args.priority_input)]
    return arguments
INPUT_DIRS = ("Assets", "Packages", "ProjectSettings")
CONFIG_PATHS = ("corpus", "package", "editor", "licenseEvidence",
                "memoryGuard", "temp", "results", "urpContents")
BROKER_PATHS = ("bgo", "bgoState", "mailbox")
HARNESS_FILES = ("accept.py", "profiles.json", "run.py", "SampleAcceptance.cs",
                 "SamplePlayerAcceptance.cs", "RepresentativeAcceptance.cs",
                 "sample_visual.py", "visual-policy.json", "issue_cases.py", "ui_compatibility.py", "work_plan.py",
                 "priority_plan.py", "run_measurements.py")


def harness_files(direct):
    return HARNESS_FILES + (("native_isolation.py",) if direct else ())


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def select_profile(profiles, name, environment=None):
    profile = profiles[name]
    if environment is None or environment == profile["environment"]:
        return profile
    if name == "UnityUpgrade":
        alternative = profiles.get("UnityUpgradeEnvironments", {}).get(environment)
        if alternative is not None and alternative.get("environment") == environment:
            return alternative
    raise ValueError(f"No registered {name} environment: {environment}")


URP_CONFIG_PACKAGE = "com.unity.render-pipelines.universal-config"
LEGACY_URP_CONFIG_SHA = "54fef06be9ecbaf94e0e9f12d0f75bc25dc367003610fcf1966d0a1da7dd8db2"
STANDARD_URP_CONFIG = {
    "version": "17.6.0",
    "sha256": "be4fc72198e7883db3ad68b0680b64e01f3abcb4dcb50a3ba62378bdda640a96",
}


def standard_urp_profile(profile):
    dependencies = profile.get("renderDependencies", {})
    expected = dependencies.get(URP_CONFIG_PACKAGE, {})
    base, separator, alias = profile.get("converterProfile", "").partition("@")
    if not separator or alias != LEGACY_URP_CONFIG_SHA or expected.get("sha256") != alias:
        raise ValueError("Standard URP Config migration is registered for the Unity 6.6.8–6.6.12 corpus")
    return {**profile, "converterProfile": base,
            "renderDependencies": {**dependencies, URP_CONFIG_PACKAGE: STANDARD_URP_CONFIG},
            "replaceLegacyUrpConfig": True}


def use_standard_urp_config(project):
    packages = project / "Packages"
    embedded = packages / URP_CONFIG_PACKAGE
    if embedded.exists():
        if embedded.is_symlink() or not embedded.is_dir() or digest_tree(embedded) != LEGACY_URP_CONFIG_SHA:
            raise ValueError(f"Unknown embedded URP Config in the sample copy: {embedded}")
        embedded.rename(project / "LegacyUrpConfig~")
    manifest_path = packages / "manifest.json"
    manifest = read(manifest_path)
    manifest["dependencies"][URP_CONFIG_PACKAGE] = STANDARD_URP_CONFIG["version"]
    harness.write(manifest_path, manifest)
    lock_path = packages / "packages-lock.json"
    if lock_path.is_file():
        lock = read(lock_path)
        if lock["dependencies"].pop(URP_CONFIG_PACKAGE, None) is not None:
            harness.write(lock_path, lock)


def inspect_visual_safely(runner, directory, check):
    """Report a missing image dependency without converting it into a pass."""
    try:
        return runner.inspect_visual(directory, check)
    except ModuleNotFoundError as error:
        if error.name != "PIL" and not (error.name or "").startswith("PIL."):
            raise
        return {"outcome": "Unavailable", "reason": "Image dependency unavailable: " + str(error)}


NO_CAMERA_VARIABLE = "OMNI_ACCEPT_NO_CAMERA_SCENES"
GRASS_PLAYER_VARIABLE = "OMNI_ACCEPT_GRASS_PLAYER"
GRASS_NEAR_VIEW_VARIABLE = "OMNI_ACCEPT_GRASS_NEAR_VIEW"
BUILD_SETTINGS = "ProjectSettings/EditorBuildSettings.asset"
NO_CAMERA_NOTE = "Unavailable: no active Game camera"
# ウィンドウ配置、ローカルの描画報告を再開する照合キー、Manager のプロジェクト別承認。
# 正式 Run は切替 API を直接呼び、外部で採取した Manager 操作は別途照合する。
NON_BEHAVIOR_EDITOR_PREF = re.compile(
    r"Omni\.Editor\.Manager\.OmniManagerWindow[xywhz]_h[0-9]+"
    r"|Omni\.Development\.MenuInventory\.OmniMenuInventoryWindow[xywhz]_h[0-9]+"
    r"|Omni\.Editor\.Manager\.Issues\.OmniIssueReportWindow[xywhz]_h[0-9]+"
    r"|Omni\.Editor\.Manager\.Tests\.OmniInputDeliveryLogTests\+DeliveryTestWindow[xywhz]_h[0-9]+"
    r"|Omni\.Editor\.BatchRendering\.OmniLightProbeSpaceValidationWindow[xywhz]_h[0-9]+"
    r"|Omni\.Issue\.[0-9a-f]{32}_h[0-9]+"
    r"|Omni\.RenderingProfile\.Approved\.[0-9a-f]{64}_h[0-9]+")
# GrassEnvironmentProfileCatalog's 10,000-item quota allows 1,428 flat v1 rows on Unity Mono.
GRASS_CATALOG_MAX_PROFILES = 1428


def is_acceptance_editor_pref(name):
    return name.startswith("Omni") and NON_BEHAVIOR_EDITOR_PREF.fullmatch(name) is None


def omni_editor_prefs():
    """Omni's EditorPrefs are per Windows user, so a clean project copy does not reset them."""
    if os.name != "nt":
        return {}
    import winreg
    result = {}
    try:
        key = winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Unity Technologies\Unity Editor 5.x")
    except OSError:
        return result
    with key:
        index = 0
        while True:
            try:
                name, value, _ = winreg.EnumValue(key, index)
            except OSError:
                break
            index += 1
            if is_acceptance_editor_pref(name):
                result[name] = (value.rstrip(b"\0").decode("utf-8", "replace")
                                if isinstance(value, bytes) else value)
    return result


def require_default_editor_prefs(prefs):
    """Allow explicitly saved values when they match the product defaults."""
    changed = {name: value for name, value in prefs.items()
               if not (name.startswith("Omni.L10n.Locale_") and value == "")
               and not (re.fullmatch(r"Omni\.Manager\.ExperimentalDeferredConversion_h[0-9]+", name) and value == 0)}
    if changed:
        raise ValueError("Non-default Omni EditorPrefs for this Windows user: " + json.dumps(changed, ensure_ascii=False))


def snapshot_build_settings(project, directory):
    source = Path(project) / BUILD_SETTINGS
    if not source.is_file():
        return None
    Path(directory).mkdir(parents=True, exist_ok=True)
    target = Path(directory) / "authored-EditorBuildSettings.asset"
    shutil.copyfile(source, target)
    return {"file": target.name, "sha256": harness.sha(target)}


def restore_build_settings(saved, proof, project):
    if "buildSettings" not in saved:
        raise RuntimeError("Player input has no authored build settings snapshot; rerun the samples stage")
    entry = saved["buildSettings"]
    if entry is None:
        return
    snapshot = inside((Path(proof) / entry["file"]).resolve(), Path(proof).resolve())
    if not snapshot.is_file() or harness.sha(snapshot) != entry["sha256"]:
        raise RuntimeError(f"Authored build settings snapshot changed: {snapshot}")
    shutil.copyfile(snapshot, Path(project) / BUILD_SETTINGS)


class SamplePrerequisiteMissing(ValueError):
    """A sample could not start because its release candidate lacks a prerequisite."""


def require_grass_environment_profile(package, profile, urp_sha256):
    """Reject a known unqualified Core before launching the Grass sample; Unity still checks the live identity."""
    def unique_catalog_properties(pairs):
        properties = {}
        for key, value in pairs:
            if key in properties:
                raise ValueError("Grass environment profile catalog contains a duplicate property")
            properties[key] = value
        return properties

    name = "package/Editor/Manager/NativeDraw/Grass/Data~/environment-profiles.json"
    with tarfile.open(package, "r:gz") as archive:
        members = [member for member in archive if member.name == name]
        if len(members) != 1 or not members[0].isfile() or members[0].size > 1024 * 1024:
            raise ValueError("Core must contain one regular Grass environment profile catalog")
        with archive.extractfile(members[0]) as stream:
            catalog = json.load(stream, object_pairs_hook=unique_catalog_properties)
    if (not isinstance(catalog, dict) or catalog.get("schema") != "grass-environment-v1"
            or not isinstance(catalog.get("profiles"), list)):
        raise ValueError("Core Grass environment profile catalog is invalid")
    if len(catalog["profiles"]) > GRASS_CATALOG_MAX_PROFILES:
        raise ValueError(f"Grass environment profile catalog exceeds {GRASS_CATALOG_MAX_PROFILES} rows")
    # Manager validates every catalog row before selecting the current environment.
    ids = set()
    for entry in catalog["profiles"]:
        fields = ("id", "editorVersion", "editorFullVersion", "urpVersion", "urpContentSha256")
        if (not isinstance(entry, dict)
                or any(not isinstance(entry.get(key), str) or not entry[key].strip() for key in fields)
                or entry["id"] in ids
                or not re.fullmatch(r"[0-9a-f]{64}", entry["urpContentSha256"])
                or type(entry.get("qualified", False)) is not bool):
            raise ValueError("Grass environment profile is incomplete or duplicated")
        ids.add(entry["id"])
        full_version = entry["editorFullVersion"]
        if entry.get("qualified") and (
                entry["editorVersion"] not in full_version
                or not re.search(r"(?<![0-9a-fA-F])[0-9a-fA-F]{12}(?![0-9a-fA-F])", full_version)):
            raise ValueError("Grass environment profile is missing a valid full Editor version")
    unity = f"{profile['unity']} ({profile['revision']})"
    matches = [entry for entry in catalog["profiles"] if entry.get("qualified") is True
               and entry["editorVersion"] == profile["unity"]
               and entry.get("editorFullVersion") == unity and entry.get("urpVersion") == profile["urp"]
               and entry.get("urpContentSha256") == urp_sha256]
    if len(matches) != 1:
        error = ValueError if matches else SamplePrerequisiteMissing
        raise error(f"Core has {len(matches)} qualified Grass profiles for Unity {unity}, "
                    f"URP {profile['urp']} SHA-256 {urp_sha256}; exactly one is required")


def grass_standard_player_input(project):
    project = Path(project).resolve()
    standard = project.with_name(project.name + "-standard")
    if standard.resolve() != standard or not all((standard / folder).is_dir() for folder in INPUT_DIRS):
        raise RuntimeError(f"Grass standard Player input is missing: {standard}")
    return {"path": str(standard), "phase": "restore", "sha256": digest_tree(standard, INPUT_DIRS)}


def verify_grass_standard_player_input(saved, project):
    standard = saved.get("standard")
    if not isinstance(standard, dict):
        raise RuntimeError("Grass standard Player input is missing; rerun the samples stage")
    if standard != grass_standard_player_input(project):
        raise RuntimeError(f"Grass standard Player input changed: {standard.get('path')}")


def expected_without_camera(proof):
    """Scenes whose Standard Editor capture found no active Game camera (for example loaders)."""
    return sorted(scene["path"] for scene in read(Path(proof) / "installed.json")["scenes"]
                  if not scene.get("captures") and any(note.startswith(NO_CAMERA_NOTE)
                                                       for note in scene.get("captureNotes", [])))


def inspect_grass_player(output, scenes, grass_mode=None, *, near_view=False):
    observed = False
    for index, scene in enumerate(scenes):
        prefix = f"scene-{index}.grass-near-" if near_view else f"scene-{index}.grass-"
        path = output / (prefix + "controls.json")
        if not path.is_file():
            continue
        observed = True
        try:
            receipt = read(path)
            camera = read(output / f"scene-{index}.camera.json")
            if not isinstance(receipt, dict) or receipt.get("scene") != scene or receipt.get("camera") != camera["camera"]:
                return "Unavailable", f"Grass control identity is unavailable: {scene}"
            if receipt.get("restored") is not True:
                return "Failed", f"Grass settings were not restored: {scene}"
            radial = grass_mode != "standard"
            if grass_mode and (receipt.get("radialCamera") is not radial or not receipt.get("captureState")):
                return "Unavailable", f"Grass Player camera mode or capture state is unproven: {scene}"
            if (receipt.get("captured") is not True or type(receipt.get("readyDraws")) is not int
                    or receipt["readyDraws"] <= 0 or type(receipt.get("depthWidth")) is not int
                    or receipt["depthWidth"] <= 4 or type(receipt.get("generatedBindings")) is not int
                    or (receipt["generatedBindings"] <= 0 if radial else receipt["generatedBindings"] != 0)):
                return "Unavailable", f"Grass readiness is unproven: {scene}: {receipt.get('reason', '')}"
            on, repeat, shadow_off, grass_off, returned = (
                sample_visual.decode_png(output / (prefix + phase + ".png"))
                for phase in ("on", "repeat", "shadow-off", "grass-off", "return")
            )
            difference = sample_visual.differing_fraction
            if difference(on, repeat, 16) or difference(on, returned, 16):
                return "Unavailable", f"Grass captures did not stabilize or recover: {scene}"
            if not difference(shadow_off, grass_off, 16) or not difference(on, shadow_off, 16):
                return "Unavailable", f"Grass body or shadow has no proven contribution: {scene}"
        except (OSError, ValueError, KeyError, TypeError, zlib.error) as error:
            return "Unavailable", f"Grass capture evidence is incomplete: {scene}: {error}"
    if not observed:
        return "Unavailable", "No Grass Player control evidence was captured"
    return "Passed", "Grass body, shadow, stability and restoration verified"


def inspect_player(result, step, without_camera, *, expected_unity, require_grass=False, grass_mode=None):
    """Corpus Player rules, except that a scene the Editor saw without a camera must load with no errors."""
    result = Path(result)
    build_process, build_report, output = (result / (step + ".process.json"), result / (step + ".json"),
                                           result / (step + "-player"))
    if not build_process.is_file():
        return "Unavailable", "Build process receipt is missing"
    build = read(build_process)
    if build["exitCode"] != 0 or build["compileErrors"]:
        return "Failed", "Player build failed"
    if not build_report.is_file() or not (output / "process.json").is_file():
        return "Unavailable", "Build report or Player process receipt is missing"
    record = read(build_report)
    scenes = record["scenes"]
    if record["result"] != "Succeeded" or record["errors"] or not scenes:
        return "Failed", "Build result is not a clean success"
    if grass_mode and record.get("radialPreparation") is not (grass_mode == "radial"):
        return "Failed", f"Grass {grass_mode} build selected the wrong preparation mode"
    if read(output / "process.json")["exitCode"] != 0:
        return "Failed", "Player exited with a non-zero code"
    if not (output / "completed.json").is_file():
        return "Unavailable", "Player did not report completion"
    completed = read(output / "completed.json")
    if completed["sceneCount"] != len(scenes) or completed["failedScenes"]:
        return "Failed", "Player scene count differs or scenes failed"
    environment = completed.get("environment")
    expected_environment = {"platform": "WindowsPlayer", "architecture": "X64", "scriptingBackend": "Mono",
                            "graphicsApi": "Direct3D12", "unity": expected_unity}
    if (not record.get("target") or not record.get("unity") or not isinstance(environment, dict)
            or any(not environment.get(field) for field in expected_environment)):
        return "Unavailable", "Build target or observed Player environment is missing"
    if record["target"] != "StandaloneWindows64":
        return "Failed", f"Unexpected Player build target: {record['target']}"
    if record["unity"] != expected_unity:
        return "Failed", f"Player build used Unity {record['unity']!r}, expected {expected_unity!r}"
    for field, expected in expected_environment.items():
        if environment[field] != expected:
            return "Failed", f"Player {field} is {environment[field]!r}, expected {expected!r}"
    unknown = set(without_camera) - set(scenes)
    if unknown:
        return "Failed", "Expected camera-less scenes are not in the build: " + ", ".join(sorted(unknown))
    for index, scene in enumerate(scenes):
        capture, camera, errors = (output / f"scene-{index}.png", output / f"scene-{index}.camera.json",
                                   output / f"scene-{index}.errors.txt")
        if not camera.is_file() or not errors.is_file():
            return "Unavailable", f"Scene {index} receipts are missing"
        observation = read(camera)
        if observation["scene"] != scene:
            return "Failed", f"Scene {index} is {observation['scene']}, expected {scene}"
        if errors.read_text(encoding="utf-8-sig").strip():
            return "Failed", f"Scene {scene} logged errors"
        if not observation["camera"]:
            if scene in without_camera and observation.get("expectedNoCamera") is True:
                continue
            return "Failed", f"Scene {scene} has no capture camera"
        if not capture.is_file() or not capture.stat().st_size:
            return "Unavailable", f"Scene {scene} capture is missing"
    if require_grass:
        return inspect_grass_player(output, scenes, grass_mode)
    return "Passed", f"{len(scenes)} scene(s) loaded; {len(without_camera)} without a camera by design"


def compare_grass_player_pair(directory, *, near_view=False):
    try:
        standard, radial = (read(directory / (step + ".json")) for step in ("build-standard", "build"))
        if (standard["scenes"] != radial["scenes"] or standard.get("radialPreparation") is not False
                or radial.get("radialPreparation") is not True):
            return {"outcome": "Failed", "reason": "Grass build scenes or rendering modes do not match the intended pair"}
        outputs = (directory / "build-standard-player", directory / "build-player")
        pattern = "scene-*.grass-near-controls.json" if near_view else "scene-*.grass-controls.json"
        controls = [sorted(output.glob(pattern)) for output in outputs]
        if not all(len(files) == 1 for files in controls) or controls[0][0].name != controls[1][0].name:
            return {"outcome": "Unavailable", "reason": "The paired Grass Scene could not be identified"}
        native, converted = (read(files[0]) for files in controls)
        if (not native.get("captureState") or any(native.get(field) != converted.get(field)
                                                for field in ("scene", "camera", "captureState"))):
            return {"outcome": "Unavailable", "reason": "Grass scene, camera or capture state differs"}
        policy = sample_visual.load_policy()
        prefix = controls[0][0].name.removesuffix("controls.json")
        fractions = {}
        for phase in ("on", "shadow-off", "grass-off"):
            images = (sample_visual.decode_png(output / (prefix + phase + ".png")) for output in outputs)
            fractions[phase] = sample_visual.differing_fraction(*images, policy["channelThreshold"])
        passed = max(fractions.values()) <= policy["maxDifferentFraction"]
        return {"outcome": "Passed" if passed else "Failed", "differentFractions": fractions,
                "reason": "Grass Player images match" if passed else "Grass Player images differ beyond visual policy",
                "scene": native["scene"], "channelThreshold": policy["channelThreshold"],
                "maxDifferentFraction": policy["maxDifferentFraction"]}
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zlib.error) as error:
        return {"outcome": "Unavailable", "reason": f"Grass Player pair evidence is incomplete: {error}"}


def combine_visual(fixture, parity):
    """Every sample needs Standard parity; a registered fixture check must also pass."""
    checks = {"standardParity": parity}
    if fixture is not None:
        checks["fixture"] = fixture
    outcomes = [check["outcome"] for check in checks.values()]
    outcome = "Failed" if "Failed" in outcomes else "Unavailable" if "Unavailable" in outcomes else "Passed"
    return {"outcome": outcome,
            "reason": "; ".join(f"{key}: {check.get('reason', '')}" for key, check in checks.items()),
            "checks": {key: {"outcome": check["outcome"], "reason": check.get("reason", "")}
                       for key, check in checks.items()}}


def verify_restored_materials(installed, restored, *, require_bindings=False):
    """Require the same scene material observations after an untouched round trip."""
    from collections import Counter
    def scenes(report):
        result = {}
        for scene in report["scenes"]:
            path = scene["path"]
            if path in result:
                raise ValueError(f"Duplicate scene observation: {path}")
            bindings = scene.get("materialBindings")
            if bindings is None and require_bindings and not scene.get("exclusion"):
                raise ValueError(f"Missing material bindings for {path}")
            if bindings is not None and (not isinstance(bindings, list)
                                         or any(not isinstance(item, str) for item in bindings)):
                raise ValueError(f"Malformed material bindings for {path}")
            result[path] = (Counter(scene["materials"]), None if bindings is None else Counter(bindings),
                            scene.get("materialBindingsWithoutPersistentId", 0))
        return result
    before, after = scenes(installed), scenes(restored)
    if before.keys() != after.keys():
        raise RuntimeError("Restored scene set differs from installed observations")
    for path in before:
        installed_materials, installed_bindings, installed_unidentified = before[path]
        restored_materials, restored_bindings, restored_unidentified = after[path]
        missing = installed_materials - restored_materials
        extra = restored_materials - installed_materials
        if missing or extra:
            raise RuntimeError(f"Restored materials differ in {path}: missing={list(missing.elements())[:3]}, extra={list(extra.elements())[:3]}")
        if (installed_bindings, installed_unidentified) != (restored_bindings, restored_unidentified):
            raise RuntimeError(f"Restored material bindings differ in {path}")


def paths(config_path, direct=False):
    config = read(config_path)
    result = {}
    for key in CONFIG_PATHS + (() if direct else BROKER_PATHS):
        if not isinstance(config.get(key), str) or not config[key].strip():
            raise ValueError(f"Missing external setting: {key}")
        path = Path(config[key])
        if not path.is_absolute():
            raise ValueError(f"Expected an absolute path for {key}: {path}")
        result[key] = path.resolve()
    if "compatibilityUiEvidence" in config:
        value = config["compatibilityUiEvidence"]
        if not isinstance(value, str) or not Path(value).is_absolute():
            raise ValueError("compatibilityUiEvidence must be an absolute path")
        result["compatibilityUiEvidence"] = Path(value).resolve()
    result["transport"] = config.get("transport", "file")
    if result["transport"] not in ("file", "pipe"):
        raise ValueError("Transport must be explicitly file or pipe")
    return result


def inside(path, root):
    if not path.is_relative_to(root) or path == root:
        raise ValueError(f"Path is outside its owned root: {path}")
    return path


def source_project(config, profile, name):
    source = inside((config["corpus"] / "source" / profile["environment"] / name).resolve(),
                    config["corpus"] / "source")
    for folder in INPUT_DIRS:
        if not (source / folder).is_dir():
            raise ValueError(f"Missing sample input: {source / folder}")
    manifest = read(source / "Packages/manifest.json")["dependencies"]
    if "com.omni.rendering" in manifest or (source / "Packages/com.omni.rendering").exists():
        raise ValueError(f"Sample must start without Omni: {source}")
    if manifest.get("com.unity.render-pipelines.universal") != profile["urp"]:
        raise ValueError(f"Unexpected URP declaration: {source}")
    version = (source / "ProjectSettings/ProjectVersion.txt").read_text(encoding="utf-8-sig")
    if not re.search(r"(?m)^m_EditorVersion:\s*" + re.escape(profile["unity"]) + r"\s*$", version):
        raise ValueError(f"Unexpected source Editor version: {source}")
    return source


def broker_env(config):
    env = os.environ.copy()
    env.pop("BGO_MAILBOX", None)
    env.update(TEMP=str(config["temp"]), TMP=str(config["temp"]))
    if "bgoState" in config:
        env.update(BGO_STATE=str(config["bgoState"]), BGO_TRANSPORT=config["transport"])
    return env


def broker_status(config):
    status = json.loads(subprocess.check_output(
        broker_command(config, "status"),
        env=broker_env(config), encoding="utf-8"))
    if not status.get("ok") or not status.get("registryHealthy"):
        raise RuntimeError("Shared BGO mailbox or registry is unavailable")
    return status


def require_isolated_broker(status):
    if status.get("isolatedRenderProtocol") != 1:
        raise RuntimeError("Shared BGO isolated render protocol is unavailable; Unity was not started")


def require_isolated_worker(status, run_id, pid):
    require_isolated_broker(status)
    matches = [task for task in status.get("tasks", [])
               if task.get("operation") == "omni-accept-" + run_id
               and task.get("status") == "Running" and task.get("childPid") == pid]
    if len(matches) != 1:
        raise RuntimeError("Worker has no unique matching BGO task")
    task = matches[0]
    gpu = [resource for resource in task.get("resources", [])
           if resource.get("id", "").upper().endswith("/GPU:PRIMARY")
           and resource.get("mode", "").upper() == "X"]
    if task.get("method") != "isolated-desktop" or not task.get("isolationGuardHeld") or len(gpu) != 1:
        raise RuntimeError("Worker does not own the required isolated desktop and exclusive GPU lease")
    if not re.fullmatch(r"Global\\BgoJob-[0-9a-fA-F]{32}", task.get("jobName", "")):
        raise RuntimeError("Worker's BGO job identity is unavailable")
    return task


class SharedInfrastructureError(RuntimeError):
    """An acceptance prerequisite failed outside the sample's product checks."""


def require_process_isolation(path, process):
    try:
        receipt = read(path)
        if not isinstance(receipt, dict):
            raise ValueError("Expected an isolation receipt object")
        if not isinstance(process, dict):
            raise ValueError("Expected a process receipt object")
        direct_job = os.environ.get(native_isolation.JOB_ENV)
        verify_unity_isolation(receipt, process.get("processId"),
                               direct_job or os.environ.get("OMNI_ACCEPT_BGO_JOB"),
                               process.get("processStartFileTimeUtc"),
                               os.environ.get(native_isolation.DESKTOP_ENV) if direct_job else None)
    except (OSError, ValueError, RuntimeError) as error:
        raise SharedInfrastructureError(f"Cannot establish process isolation: {path}: {error}") from error


def check_process_isolation(path, error_path, process, failed):
    if error_path.is_file():
        raise SharedInfrastructureError(f"Process isolation check failed: {error_path}")
    # An ordinary failure can occur before the probe runs. An existing receipt
    # still needs to match the process, even if the process subsequently failed.
    if not failed or path.is_file():
        require_process_isolation(path, process)


def verify_unity_isolation(receipt, process_id, expected_job, process_start, expected_desktop=None):
    desktop = receipt.get("threadDesktop")
    desktop_matches = (
        isinstance(desktop, str)
        and (desktop == expected_desktop if expected_desktop else desktop.startswith("BgoRender_"))
    )
    if (not isinstance(process_id, int) or process_id <= 0 or receipt.get("pid") != process_id or
            not isinstance(process_start, int) or isinstance(process_start, bool) or process_start <= 0 or
            receipt.get("processStartFileTimeUtc") != process_start or
            not isinstance(receipt.get("threadId"), int) or receipt["threadId"] <= 0 or
            not expected_job or receipt.get("jobName") != expected_job or receipt.get("inExpectedJob") is not True or
            not desktop_matches or
            not receipt.get("inputDesktop") or receipt["threadDesktop"] == receipt["inputDesktop"]):
        raise RuntimeError("Unity isolation receipt does not match the launched process and owned BGO job")


def acceptance_spec(config, run_id, run, arguments):
    return {
        "policyVersion": "1", "agent": "omni-acceptance", "application": "python",
        "operation": "omni-accept-" + run_id, "classification": "C", "method": "isolated-desktop",
        "requiresUserInput": False, "mayActivateWindow": True, "memoryPressureCancel": True,
        "executable": sys.executable, "arguments": arguments, "workingDirectory": str(HERE),
        "resources": [
            {"id": "workspace:" + str(harness.REPO), "mode": "S"},
            {"id": "workspace:" + str(config["corpus"]), "mode": "S"},
            {"id": "build-dir:" + str(run), "mode": "X"},
            {"id": "build-dir:" + str(config["temp"] / ("omni-accept-" + run_id)), "mode": "X"},
            {"id": "cpu:heavy", "mode": "X"}, {"id": "gpu:primary", "mode": "X"}],
        "waitTimeoutSeconds": 43200, "runTimeoutSeconds": 43200,
    }


def broker_command(config, *args):
    command = [str(config["bgo"]), *args]
    if config["transport"] == "file":
        command += ["--mailbox", str(config["mailbox"])]
    return command


def require_candidate_converter_profile(archive, profile, require_rendered=True):
    expected = profile.get("converterProfile")
    if expected is None:
        return
    name = f"package/VersionedUrp~/Compatibility/{expected}.json"
    matches = [member for member in archive if member.name == name]
    if len(matches) != 1 or not matches[0].isfile() or matches[0].size > 1024 * 1024:
        raise ValueError(f"Core must contain exactly one regular converter profile {expected}")
    with archive.extractfile(matches[0]) as stream:
        descriptor = json.load(stream)
    if (not isinstance(descriptor, dict) or descriptor.get("profileId") != expected
            or descriptor.get("unityVersion") != profile["unity"]):
        raise ValueError(f"Core converter profile identity does not match {expected}")
    if not require_rendered:
        return
    records = descriptor.get("verification")
    if not isinstance(records, list) or not any(
            isinstance(record, dict) and record.get("status") == "rendered"
            and record.get("unityVersion") == profile["unity"] and record.get("unityRevision") == profile["revision"]
            and isinstance(record.get("runId"), str) and record["runId"].strip()
            and isinstance(record.get("testedCases"), list)
            and any(isinstance(case, str) and case.strip() for case in record["testedCases"])
            for record in records):
        raise ValueError(f"Core converter profile {expected} has no rendering verification for the expected Editor revision")


def preflight(config, profile, args):
    require_default_editor_prefs(omni_editor_prefs())
    direct = getattr(args, "direct", False)
    for key in ("package", "editor", "licenseEvidence", "memoryGuard") + (() if direct else ("bgo",)):
        if not config[key].is_file():
            raise ValueError(f"Missing {key}: {config[key]}")
    for key in ("corpus", "temp", "results", "urpContents") + (() if direct else ("bgoState", "mailbox")):
        if not config[key].is_dir():
            raise ValueError(f"Missing {key}: {config[key]}")
    if config["package"].suffix != ".tgz" or harness.sha(config["package"]) != args.sha256:
        raise ValueError("Core .tgz SHA-256 mismatch")
    if getattr(args, "qualify_converter", False):
        if not profile.get("converterProfile"):
            raise ValueError("Converter qualification requires a pinned converterProfile")
        with tarfile.open(config["package"], "r:gz") as archive:
            require_candidate_converter_profile(archive, profile, require_rendered=False)
    if args.full:
        with tarfile.open(config["package"], "r:gz") as archive:
            if problem := provenance.attestation_problem(archive):
                raise ValueError(f"Full acceptance requires a signed Core candidate: {problem}")
            require_candidate_converter_profile(archive, profile)
    if profile.get("compatibility") and not getattr(args, "qualify_converter", False):
        evidence = config.get("compatibilityUiEvidence")
        if evidence is not None or not getattr(args, "plan_only", False):
            ui_compatibility.load(evidence, profile, args.sha256)
    if read(config["urpContents"] / "package.json")["version"] != profile["urp"]:
        raise ValueError("Configured URP contents do not match the profile")
    maintenance = config["corpus"] / "_maintenance"
    for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py"):
        if not (maintenance / name).is_file():
            raise ValueError(f"Missing SampleProjects runner dependency: {maintenance / name}")
    catalog = read(maintenance / "samples.json")
    corpus_profile = read(maintenance / "profiles.json")["profiles"][profile["environment"]]
    if any(corpus_profile.get(key) != profile[key] for key in ("unity", "revision", "urp")):
        raise ValueError("The corpus profile and acceptance profile disagree")
    available = [item["name"] for item in catalog["samples"] if item["role"] == "convert"]
    requested = available if args.full else args.samples or []
    first = getattr(args, "first_samples", []) or []
    if len(set(first)) != len(first) or any(name not in requested for name in first):
        raise ValueError("First samples must be unique members of the requested scope")
    requested = [*first, *(name for name in requested if name not in first)]
    names = sorted(set([profile["representative"], *requested]))
    if any(not re.fullmatch(r"[a-zA-Z0-9_-]+", name) or name not in available for name in names):
        raise ValueError("Unknown or excluded sample")
    sources = {name: source_project(config, profile, name) for name in names}
    return sources, requested


def filesystem_path(path):
    # Python's normal Windows directory walk can silently omit paths beyond MAX_PATH.
    # The extended namespace works without changing the host's LongPathsEnabled policy.
    path = Path(path)
    if os.name != "nt" or not path.is_absolute():
        return path
    native = str(path)
    if native.startswith("\\\\?\\"):
        return path
    return Path("\\\\?\\UNC\\" + native[2:] if native.startswith("\\\\") else "\\\\?\\" + native)


def inspect_sample_dependencies(sources, names, profile):
    return sample_dependencies.inspect({name: filesystem_path(sources[name]) for name in names}, profile["urp"])


def digest_tree(root, folders=None):
    root = filesystem_path(root)
    result = hashlib.sha256()
    files = root.rglob("*") if folders is None else (
        path for folder in folders for path in (root / folder).rglob("*"))
    for path in sorted(files):
        if path.is_file():
            inside(filesystem_path(path.resolve()), root)
            result.update(path.relative_to(root).as_posix().encode() + b"\0")
            result.update(bytes.fromhex(harness.sha(path)))
    return result.hexdigest()


def verify_render_dependencies(expected, observed):
    verified = {}
    for name, identity in expected.items():
        matches = [package for package in observed if package.get("name") == name]
        if len(matches) != 1 or matches[0].get("version") != identity["version"]:
            raise RuntimeError(f"Expected exactly one resolved {name} {identity['version']}")
        path = Path(matches[0]["path"])
        if not path.is_absolute() or not filesystem_path(path).is_dir():
            raise RuntimeError(f"Resolved package path is unavailable for {name}: {path}")
        actual = digest_tree(path.resolve())
        if actual != identity["sha256"]:
            raise RuntimeError(f"Resolved {name} contents differ from the expected package: {path}")
        verified[name] = {"version": identity["version"], "sha256": actual, "path": str(path)}
    return verified


def verify_converter_deployment(expected_profile, observed):
    if observed.get("isolatedConverter") is not True:
        raise ValueError("Converter compile isolation is absent")
    mvid = observed.get("activeConverterMvid")
    if (observed.get("converterDeploymentCommitted") is not True
            or observed.get("activeConverterProfile") != expected_profile
            or not isinstance(mvid, str) or not re.fullmatch(r"[a-f0-9]{32}", mvid)):
        raise ValueError(f"Expected a committed, loaded converter for {expected_profile}")


def image_dependency_identity():
    """Bind image checks and resume to the Pillow code actually imported by this worker."""
    try:
        import PIL
        from PIL import Image  # Import the extension as well as the package metadata.
    except ModuleNotFoundError as error:
        if error.name != "PIL" and not (error.name or "").startswith("PIL."):
            raise
        return {"status": "Unavailable"}
    root = filesystem_path(Path(PIL.__file__).resolve().parent)
    fingerprint = hashlib.sha256()
    for path in sorted(root.rglob("*")):
        if not path.is_file() or "__pycache__" in path.parts or path.suffix in (".pyc", ".pyo"):
            continue
        inside(filesystem_path(path.resolve()), root)
        fingerprint.update(path.relative_to(root).as_posix().encode() + b"\0")
        fingerprint.update(bytes.fromhex(harness.sha(path)))
    return {"status": "Available", "version": PIL.__version__, "sha256": fingerprint.hexdigest()}


PHASE_TIMINGS = "phase-timings.json"
TREE_IDENTITY_ARGUMENT = "--tree-identity"


@contextlib.contextmanager
def timed(run, phase, **detail):
    """Record where non-Unity time goes. The file sits beside report.json, outside every evidence fingerprint."""
    started, clock = datetime.now(timezone.utc).isoformat(), time.monotonic()
    try:
        yield
    finally:
        if run is not None:
            path = Path(run) / PHASE_TIMINGS
            history = read(path) if path.is_file() else []
            history.append({"phase": phase, **detail, "started": started,
                            "seconds": round(time.monotonic() - clock, 3)})
            harness.write(path, history)


def tree_identity(config, sources):
    """The two expensive fingerprints. Each is checked again where it is used: project copies and the resolved URP."""
    return {"urpSha256": digest_tree(config["urpContents"]),
            "sources": {name: {"path": str(path), "sha256": digest_tree(path, INPUT_DIRS)}
                        for name, path in sources.items()}}


def save_tree_identity(run, trees):
    path = Path(run) / ("tree-identity-" + os.urandom(5).hex() + ".json")
    harness.write(path, trees)
    return [TREE_IDENTITY_ARGUMENT, str(path), harness.sha(path)]


def load_tree_identity(run, entry, sources):
    """Accept fingerprints computed before the GPU lease only for exactly this worker's sources."""
    file, digest = entry
    path = inside(Path(file).resolve(), Path(run).resolve())
    if not path.is_file() or harness.sha(path) != digest:
        raise RuntimeError(f"Tree identity changed after it was computed: {path}")
    trees = read(path)
    hexadecimal = re.compile(r"[0-9a-f]{64}")
    if (not isinstance(trees, dict) or set(trees) != {"urpSha256", "sources"}
            or not isinstance(trees["urpSha256"], str) or not hexadecimal.fullmatch(trees["urpSha256"])
            or not isinstance(trees["sources"], dict) or set(trees["sources"]) != set(sources)
            or any(not isinstance(source, dict) or set(source) != {"path", "sha256"}
                   or source["path"] != str(sources[name]) or not isinstance(source["sha256"], str)
                   or not hexadecimal.fullmatch(source["sha256"])
                   for name, source in trees["sources"].items())):
        raise RuntimeError(f"Tree identity does not describe this worker's inputs: {path}")
    return trees


def require_same_trees(trees, report):
    """Stop a resume before the GPU lease when the expensive inputs already differ."""
    saved = report["inputs"]
    if trees["urpSha256"] != saved.get("urpSha256") or trees["sources"] != saved.get("sources"):
        raise RuntimeError("Inputs changed. Use a new Run ID.")


def require_profile_urp_contents(profile, urp_sha):
    expected_urp = profile.get("urpContentSha256")
    if expected_urp and urp_sha != expected_urp:
        raise ValueError(f"URP contents differ from the release profile: expected {expected_urp}, observed {urp_sha}")


def identity(config, profile, args, sources, requested, trees=None):
    trees = tree_identity(config, sources) if trees is None else trees
    require_profile_urp_contents(profile, trees["urpSha256"])
    compatibility = {}
    if (profile.get("compatibility") and not getattr(args, "qualify_converter", False)
            and config.get("compatibilityUiEvidence") is not None):
        _, digest, _ = ui_compatibility.load(config["compatibilityUiEvidence"], profile, args.sha256,
                                             trees["sources"][profile["representative"]]["sha256"])
        compatibility = {"compatibilityUiEvidenceSha256": digest}
    return {
        **compatibility,
        **({"runPurpose": "qualify-converter"} if getattr(args, "qualify_converter", False) else {}),
        "profile": args.profile, "environment": profile,
        "packageSha256": args.sha256, "unityExeSha256": harness.sha(config["editor"]),
        "urpSha256": trees["urpSha256"],
        "harness": {name: harness.sha(HERE / name)
                    for name in harness_files(getattr(args, "direct", False))},
        **({"executionMode": "direct"} if getattr(args, "direct", False) else {}),
        "issueCases": {p.relative_to(HERE).as_posix(): harness.sha(p) for p in issue_cases.files()},
        "catalogSha256": harness.sha(config["corpus"] / "_maintenance/samples.json"),
        "corpusProfilesSha256": harness.sha(config["corpus"] / "_maintenance/profiles.json"),
        "sampleRunner": {name: harness.sha(maintenance_path(config) / name)
                         for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py")},
        "sources": trees["sources"],
        "requested": requested, "full": args.full, "withPlayer": getattr(args, "with_player", False),
        "editorPrefs": omni_editor_prefs(), "python": sys.version,
        "imageDependency": image_dependency_identity(),
        "firstSamples": getattr(args, "first_samples", []) or [],
    }


def evaluate(report, requested, run_stage, save, record=None):
    for stage in STAGES:
        if stage not in requested:
            continue
        if report["stages"][stage]["status"] == "Passed":
            continue
        try:
            started = datetime.now(timezone.utc).isoformat()
            report["stages"][stage] = run_stage(stage)
        except Exception as error:
            report["stages"][stage] = {"status": "Failed", "reason": f"{type(error).__name__}: {error}"}
        report["stages"][stage].update(started=started, ended=datetime.now(timezone.utc).isoformat())
        if record is not None:
            # report.json のこの段は再開で上書きされる。上書きの前の結果を、追記だけの履歴へ先に残す。
            record(stage, report["stages"][stage])
        save()
        status = report["stages"][stage]["status"]
        if status != "Passed":
            # DevelopmentDocs/Verification.md: Failed=1, Unavailable=2. Later stages stay NotRun either way.
            return 2 if status == "Unavailable" else 1
    return 0


def guard_call(config, *args):
    result = subprocess.check_output([sys.executable, "-B", str(config["memoryGuard"]), *args],
                                     encoding="utf-8", env=broker_env(config))
    return json.loads(result)


def memory_ready(config):
    try:
        status = guard_call(config, "--status")
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        raise SharedInfrastructureError(f"Cannot read MemoryGuard status: {error}") from error
    if not isinstance(status, dict) or not isinstance(status.get("lastStatus"), dict):
        raise SharedInfrastructureError("MemoryGuard returned a malformed status object")
    used_percent = status.get("currentUsedPercent")
    if type(used_percent) not in (int, float) or not 0 <= used_percent <= 100:
        raise SharedInfrastructureError("MemoryGuard returned an invalid memory percentage")
    if (status.get("healthy") is not True or status["lastStatus"].get("codingActive") is not True
            or used_percent >= 80):
        raise SharedInfrastructureError("MemoryGuard must be healthy and codingActive with memory below 80%")


class ActivityLease:
    """Set by the refresh thread when MemoryGuard stops accepting the activity token."""

    def __init__(self):
        self.lost = None

    def check(self):
        if self.lost:
            raise SharedInfrastructureError(
                f"MemoryGuard activity protection was lost ({self.lost}); later work is not protected")


def leased(lease, run_stage):
    """A stage may neither start nor be accepted unless protection held throughout it."""
    def guarded(stage):
        lease.check()
        result = run_stage(stage)
        lease.check()
        return result
    return guarded


@contextlib.contextmanager
def activity(config):
    token = guard_call(config, "--activity-start")["token"]
    stopped = threading.Event()
    lease = ActivityLease()

    def refresh():
        while not stopped.wait(20):
            try:
                guard_call(config, "--activity-refresh", token)
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                lease.lost = type(error).__name__
                print(f"MemoryGuard refresh failed: {lease.lost}", file=sys.stderr)
                return

    thread = threading.Thread(target=refresh, daemon=True)
    thread.start()
    try:
        for _ in range(15):
            try:
                memory_ready(config)
                break
            except RuntimeError:
                stopped.wait(1)
        else:
            memory_ready(config)
        yield lease
    finally:
        stopped.set()
        thread.join()
        guard_call(config, "--activity-end", token)


def create_project(source, project, expected_sha, harness_dir):
    project.mkdir(parents=True)
    for folder in INPUT_DIRS:
        shutil.copytree(filesystem_path(source / folder), filesystem_path(project / folder))
    if digest_tree(project, INPUT_DIRS) != expected_sha:
        raise RuntimeError(f"Sample inputs changed while copying: {source}")
    scripts = project / "Assets/OmniAcceptance"
    # Prepared corpora may already have the old harness. Overwrite only its known scripts
    # in the disposable project so the checkout supplies the code that actually runs.
    (scripts / "Editor").mkdir(parents=True, exist_ok=True)
    shutil.copyfile(harness_dir / "SampleAcceptance.cs", scripts / "Editor/SampleAcceptance.cs")
    shutil.copyfile(harness_dir / "SamplePlayerAcceptance.cs", scripts / "SamplePlayerAcceptance.cs")
    return project


class Execution:
    # Set by worker() to the activity lease; every Unity launch and Player build checks it.
    lease = None

    def __init__(self, config, profile, args, sources, names, run, package, inputs):
        self.config, self.profile, self.args = config, profile, args
        self.sources, self.names, self.run, self.package = sources, names, run, package
        self.inputs = inputs
        self.temp = config["temp"] / ("omni-accept-" + args.run_id)
        self.temp.mkdir(exist_ok=True)
        maintenance = maintenance_path(config)
        sys.path.insert(0, str(maintenance))
        try:
            module = importlib.util.spec_from_file_location("versioned_acceptance", maintenance / "run_conversion.py")
            self.sample_runner = importlib.util.module_from_spec(module)
            module.loader.exec_module(self.sample_runner)
        finally:
            sys.path.pop(0)

    def timed(self, phase, name):
        return timed(getattr(self, "run", None), phase, sample=name)

    def new_project(self, run, name):
        frozen = run / "harness"
        with self.timed("project-copy", name):
            project = create_project(self.sources[name], self.temp / run.name / name,
                                     self.inputs["sources"][name]["sha256"], frozen if frozen.is_dir() else HERE)
        harness.normalize_owned_sample(project, run, name, source=self.sources[name])
        if self.profile.get("replaceLegacyUrpConfig"):
            use_standard_urp_config(project)
        if name in self.names:
            dependencies = inspect_sample_dependencies({name: project}, [name], self.profile)
            report = run / "results" / name / "sample-dependencies.json"
            report.parent.mkdir(parents=True, exist_ok=True)
            harness.write(report, dependencies)
            if dependencies["failedReferences"]:
                raise SharedInfrastructureError(f"Sample copy is missing authored dependencies: {report}")
        return project

    def unity(self, run, name, project, step, method=None, extra=()):
        if self.lease is not None:
            self.lease.check()
        memory_ready(self.config)
        try:
            result = harness.unity(run, name, project, step, method, extra,
                                   temp_root=self.temp, editor=self.config["editor"])
        except harness.MemoryPrerequisiteError as error:
            raise SharedInfrastructureError(str(error)) from error
        log = Path(result["log"]).read_text(encoding="utf-8", errors="replace")
        failed = (result["exitCode"] != 0 or result["compileErrors"]
                  or result["lastCompileError"] >= 0
                  or (step == "import" and result["lastTundraSuccess"] < 0))
        if method:
            directory = run / "results" / name
            check_process_isolation(directory / (step + "-isolation.json"),
                                    directory / (step + "-isolation-error.txt"), result, failed)
        if failed:
            raise RuntimeError(f"{name}/{step} failed: {result['log']}")
        signature = self.profile["unity"] + " (" + self.profile["revision"] + ")"
        if signature not in log:
            raise RuntimeError(f"Expected Editor {signature}: {result['log']}")
        return result

    def install(self, run, name, project, representative=False):
        harness.install_core(project, self.package)
        if representative or self.profile.get("converterProfile") is not None:
            shutil.copyfile(HERE / "RepresentativeAcceptance.cs",
                            project / "Assets/OmniAcceptance/Editor/RepresentativeAcceptance.cs")
        self.unity(run, name, project, "import")

    def prepare_converter(self, run, name, project, expected_profile):
        args = ("-acceptanceConverterProfile", expected_profile)
        if getattr(getattr(self, "args", None), "qualify_converter", False):
            args += ("-acceptanceQualification",)
        step = "prepare-converter"
        self.unity(run, name, project, step, "RepresentativeAcceptance.PrepareConverter", args)
        directory = run / "results" / name
        prepared = self.inspect_identity(directory, step)
        if not prepared.get("passed"):
            raise RuntimeError(f"Converter preparation failed: {directory}")
        verify_converter_deployment(expected_profile, prepared)
        return args

    def inspect_identity(self, directory, step):
        observed = read(directory / (step + ".json"))
        if observed["unity"] != self.profile["unity"] or observed["urp"] != self.profile["urp"]:
            raise RuntimeError(f"Unexpected resolved environment: {directory / (step + '.json')}")
        actual = Path(observed["urpPath"]).resolve()
        if digest_tree(actual) != self.inputs["urpSha256"]:
            raise RuntimeError(f"Resolved URP contents differ from the expected package: {actual}")
        return observed

    def sample(self, run, name):
        if name == "grass":
            require_grass_environment_profile(self.package, self.profile, self.inputs["urpSha256"])
        project = self.new_project(run, name)
        steps = (("baseline", "Baseline"), ("installed", "Installed"), ("convert", "Convert"),
                 ("repeat", "Convert"), ("restore", "Restore"), ("reenter", "Convert"))
        directory = run / "results" / name
        # The baseline step rewrites the scene list; keep the verified authored copy for the Player build.
        build_settings = snapshot_build_settings(project, directory)
        grass_process = None
        expected_profile = self.profile.get("converterProfile")
        converter_args = ()
        for step, method in steps:
            if step == "installed":
                self.install(run, name, project)
            if step == "convert" and expected_profile is not None:
                converter_args = self.prepare_converter(run, name, project, expected_profile)
            if name == "grass" and step == "convert":
                grass_process = self.unity(run, name, project, "grass-lifecycle", "GrassLifecycle",
                                           (*converter_args, "-acceptanceGrassStandardSnapshot", "1"))
            elif name != "grass" or step in ("baseline", "installed"):
                self.unity(run, name, project, step, method, converter_args)
            if name == "grass" and step in ("baseline", "installed"):
                self.sample_runner.record_grass_material(project, directory, step)
            stage_profile = self.profile
            if grass_process is not None:
                # Grass records the resolved package directly; the corpus adapter injects
                # its urpVersion field only into the ordinary single-stage entry point.
                report = self.inspect_identity(directory, step)
                if report.get("step") != step:
                    raise RuntimeError(f"Grass lifecycle report does not match {step}: {directory}")
                stage_profile = None
                # The corpus inspector expects a per-stage receipt. Every Grass phase
                # points to the same already-verified Editor process and isolation proof.
                harness.write(directory / (step + ".process.json"),
                              {**grass_process, "processReceipt": "grass-lifecycle.process.json"})
            if self.sample_runner.inspect_stage(directory, step, stage_profile) != "Passed":
                raise RuntimeError(f"Failed acceptance observations: {directory / (step + '.json')}")
            if converter_args:
                verify_converter_deployment(expected_profile, read(directory / (step + ".json")))
            if step == "restore":
                verify_restored_materials(read(directory / "installed.json"), read(directory / "restore.json"),
                                          require_bindings=True)
            if step in ("baseline", "installed"):
                self.inspect_identity(directory, step)
        if name == "grass":
            grass_outcome = self.sample_runner.inspect_grass_material(directory)
            if grass_outcome != "Passed":
                raise RuntimeError(f"Grass material lifecycle is {grass_outcome}: {directory}")
        sample = next(item for item in read(self.config["corpus"] / "_maintenance/samples.json")["samples"]
                      if item["name"] == name)
        fixture = None
        if sample.get("visualCheck") == "cyan-outline-presence":
            # Same rule as the corpus check, without depending on Pillow being installed.
            fixture = sample_visual.cyan_outline_presence(directory)
        elif sample.get("visualCheck"):
            fixture = inspect_visual_safely(self.sample_runner, directory, sample["visualCheck"])
            if not isinstance(fixture, dict) or fixture.get("outcome") not in ("Passed", "Failed", "Unavailable"):
                fixture = {"outcome": "Unavailable", "reason": "Visual receipt missing or malformed"}
        with self.timed("visual-parity", name):
            parity = sample_visual.inspect(directory, name, sample_visual.load_policy())
        harness.write(directory / "visual-parity.json", parity)
        visual = combine_visual(fixture, parity)
        harness.write(directory / "visual-check.json", visual)
        if visual["outcome"] != "Passed":
            return visual
        with self.timed("player-input-fingerprint", name):
            saved = {"path": str(project), "sha256": digest_tree(project, INPUT_DIRS), "buildSettings": build_settings}
            if name == "grass":
                saved["standard"] = grass_standard_player_input(project)
        harness.write(directory / "player-input.json", saved)
        return visual

    def build_player(self, run, name, project, without_camera=(), step="build"):
        self.unity(run, name, project, step, "Build", ("-acceptanceBuildOrder", "authored"))
        if self.lease is not None:
            self.lease.check()
        memory_ready(self.config)
        grass_mode = ("standard" if step == "build-standard" else "radial") if name == "grass" else None
        # The Player inherits this environment; only scenes the Editor saw without a Game camera are listed.
        overrides = {NO_CAMERA_VARIABLE: ";".join(sorted(without_camera)),
                     GRASS_PLAYER_VARIABLE: "standard" if grass_mode == "standard" else "1" if grass_mode else "0"}
        previous = {key: os.environ.get(key) for key in overrides}
        os.environ.update(overrides)
        try:
            harness.player(run, name, project, step, temp_root=self.temp)
        finally:
            for key, value in previous.items():
                if value is None:
                    os.environ.pop(key, None)
                else:
                    os.environ[key] = value
        directory = run / "results" / name
        player = directory / (step + "-player")
        process = read(player / "process.json")
        check_process_isolation(player / "player-isolation.json", player / "isolation-error.txt",
                                process, process["exitCode"] != 0)
        outcome, reason = inspect_player(directory, step, set(without_camera), expected_unity=self.profile["unity"],
                                         require_grass=name == "grass", grass_mode=grass_mode)
        check = "player-check.json" if step == "build" else "standard-player-check.json"
        harness.write(directory / check, {"outcome": outcome, "reason": reason,
                                                        "expectedWithoutCamera": sorted(without_camera)})
        if grass_mode and os.environ.get(GRASS_NEAR_VIEW_VARIABLE) == "1" and outcome == "Passed":
            scenes = read(directory / (step + ".json"))["scenes"]
            near_outcome, near_reason = inspect_grass_player(player, scenes, grass_mode, near_view=True)
            harness.write(directory / f"{step}-grass-near-check.json", {"outcome": near_outcome, "reason": near_reason})
        return outcome, reason

    def player_sample(self, run, name, sample_proof):
        saved = read(sample_proof / "player-input.json")
        source = inside(Path(saved["path"]).resolve(), self.temp)
        if digest_tree(source, INPUT_DIRS) != saved["sha256"]:
            raise RuntimeError(f"Player input changed after the sample gate: {source}")
        inputs = [("build", name, saved)]
        if name == "grass":
            verify_grass_standard_player_input(saved, source)
            inputs.insert(0, ("build-standard", name + "-standard", saved["standard"]))
        outcomes = []
        without_camera = expected_without_camera(sample_proof)
        for step, folder_name, entry in inputs:
            project = self.temp / run.name / folder_name
            origin = Path(entry["path"])
            with self.timed("player-copy", folder_name):
                for folder in INPUT_DIRS:
                    shutil.copytree(filesystem_path(origin / folder), filesystem_path(project / folder))
                if digest_tree(project, INPUT_DIRS) != entry["sha256"]:
                    raise RuntimeError(f"Player input changed while copying: {origin}")
            restore_build_settings(saved, sample_proof, project)
            outcome, reason = self.build_player(run, name, project, without_camera, step)
            outcomes.append((outcome, reason))
        for blocked in ("Failed", "Unavailable"):
            for outcome, reason in outcomes:
                if outcome == blocked:
                    return outcome, reason
        if name == "grass":
            directory = run / "results" / name
            comparison = compare_grass_player_pair(directory)
            harness.write(directory / "grass-player-pair.json", comparison)
            if os.environ.get(GRASS_NEAR_VIEW_VARIABLE) == "1":
                near = [read(directory / f"{step}-grass-near-check.json") for step in ("build-standard", "build")]
                near_pair = (compare_grass_player_pair(directory, near_view=True)
                             if all(check["outcome"] == "Passed" for check in near) else
                             {"outcome": "Unavailable", "reason": "Near-view Grass body or shadow controls did not pass",
                              "controls": near})
                harness.write(directory / "grass-near-player-pair.json", near_pair)
            return comparison["outcome"], comparison["reason"]
        return outcomes[0]

    def stage(self, stage):
        if stage in ("samples", "player"):
            return self.sample_stage(stage)
        name = self.profile["representative"]
        run = self.run / (stage + "-" + os.urandom(5).hex())
        project = self.new_project(run, name)
        try:
            self.install(run, name, project, representative=True)
            directory = run / "results" / name
            method = {"environment": "EnvironmentProbe", "shaders": "Shaders", "render": "Render"}[stage]
            expected_profile = self.profile.get("converterProfile")
            if expected_profile is None and self.profile["compatibility"]:
                expected_profile = self.profile["unity"] + "-URP" + self.profile["urp"]
            converter_args = self.prepare_converter(run, name, project, expected_profile) if expected_profile is not None else ()
            self.unity(run, name, project, stage, "RepresentativeAcceptance." + method, converter_args)
            observed = self.inspect_identity(directory, stage)
            if not observed["passed"]:
                raise RuntimeError(f"Representative {stage} failed: {directory}")
            if expected_profile is not None:
                verify_converter_deployment(expected_profile, observed)
            identities = verify_render_dependencies(self.profile.get("renderDependencies", {}),
                                                   observed.get("resolvedRenderDependencies") or [])
            if identities:
                harness.write(directory / "render-dependency-identity.json", identities)
            if stage == "render":
                for entry in issue_cases.entries():
                    issue_cases.replay(entry, project,
                        lambda step, extra: self.unity(run, name, project, step,
                            "RepresentativeAcceptance.ValidateReportedIssue", extra), directory)
            if stage == "environment":
                if getattr(getattr(self, "args", None), "qualify_converter", False):
                    harness.write(directory / "qualification-mode.json", {"converterProfile": expected_profile,
                                                                          "formalAcceptance": False})
                elif self.profile["compatibility"]:
                    expected_evidence = self.inputs.get("compatibilityUiEvidenceSha256")
                    if not expected_evidence:
                        raise RuntimeError("Manager UI evidence is required for zero, multiple, and unsupported converter cases")
                    ui_compatibility.archive(self.config["compatibilityUiEvidence"], self.profile,
                                             self.inputs["packageSha256"], self.inputs["sources"][name]["sha256"],
                                             expected_evidence, directory / "manager-compatibility")
                else:
                    rule, match = observed.get("selectedUrpRule"), observed.get("selectedUrpMatch")
                    expected = self.profile["urpRule"]
                    if (rule, match) != (expected, "InRange"):
                        raise RuntimeError(f"Expected URP rule {expected} (InRange), observed {rule!r} ({match!r})")
                # inspect_identity has just verified the resolved package bytes against this fingerprint.
                harness.write(directory / "environment-identity.json", {"urpSha256": self.inputs["urpSha256"]})
        except (OSError, ValueError, RuntimeError, KeyError) as error:
            return {"status": "Failed", "reason": str(error), "evidence": str(run)}
        return self.passed(run)

    def sample_stage(self, stage):
        run = self.run / (stage + "-" + os.urandom(5).hex())
        if stage == "samples":
            run.mkdir()
            self.sample_runner.OMNI = harness.REPO
            self.sample_runner.load_harness(run)
        failures = {}
        unavailable_visual = {}
        evidence_by_sample = {}
        not_run = []
        not_run_reasons = {}
        infrastructure_failure = None
        progress_path = run / "corpus-execution.json"
        first = getattr(getattr(self, "args", None), "first_samples", []) or []
        priority = getattr(self, "priority", None)
        names = priority_plan.order(priority, stage, self.names) if priority is not None else self.names
        for index, name in enumerate(names):
            if name not in first and any(key in first for key in (*failures, *unavailable_visual, *not_run_reasons)):
                not_run.append(name)
                continue
            remaining = names[index + 1:]
            # A broker cancellation may terminate this worker before the stage report is written.
            harness.write(progress_path, {"stage": stage, "activeSample": name,
                                          "notRun": not_run + remaining})
            try:
                saved_checkpoint = load_sample_checkpoint(self.run, stage, name, self.temp)
                if saved_checkpoint:
                    evidence_by_sample[name] = saved_checkpoint["evidence"]
                    harness.write(run / "reused" / (name + ".json"), saved_checkpoint)
                    continue
                if stage == "samples":
                    visual = self.sample(run, name)
                    if isinstance(visual, dict) and visual.get("outcome") == "Failed":
                        failures[name] = "Sample visual gate failed: " + str(visual.get("reason", ""))
                    elif not isinstance(visual, dict) or visual.get("outcome") != "Passed":
                        unavailable_visual[name] = visual if isinstance(visual, dict) else {"outcome": "Unavailable", "reason": "Visual receipt missing or malformed"}
                    else:
                        saved = read(run / "results" / name / "player-input.json")
                        with self.timed("sample-checkpoint", name):
                            save_sample_checkpoint(self.run, stage, name, run / "results" / name, Path(saved["path"]))
                        evidence_by_sample[name] = str(run / "results" / name)
                else:
                    proof = Path(read(self.run / "report.json")["stages"]["samples"]["evidence"])
                    manifest = proof / "sample-evidence.json"
                    sample_proof = Path(read(manifest)[name]) if manifest.is_file() else proof / "results" / name
                    outcome, reason = self.player_sample(run, name, sample_proof)
                    if outcome == "Unavailable":
                        # Missing receipts or captures are not a product failure; keep the reason.
                        unavailable_visual[name] = {"outcome": outcome, "reason": reason}
                    elif outcome != "Passed":
                        raise RuntimeError(f"Player evidence is {outcome} ({reason}): {run / 'results' / name}")
                    else:
                        save_sample_checkpoint(self.run, stage, name, run / "results" / name)
                        evidence_by_sample[name] = str(run / "results" / name)
            except SamplePrerequisiteMissing as error:
                not_run.append(name)
                not_run_reasons[name] = str(error)
            except SharedInfrastructureError as error:
                infrastructure_failure = str(error)
                failures[name] = infrastructure_failure
                not_run.extend(remaining)
            except Exception as error:
                # One sample's unexpected error must not discard the other samples' results.
                failures[name] = f"{type(error).__name__}: {error}"
            outcome = ("NotRun" if name in not_run_reasons else "Failed" if name in failures
                       else "Unavailable" if name in unavailable_visual else "Passed")
            record_sample_attempt(self.run, stage, name, outcome,
                                  not_run_reasons.get(name) or failures.get(name)
                                  or (unavailable_visual.get(name) or {}).get("reason", ""),
                                  run / "results" / name)
            if infrastructure_failure is not None:
                break
        harness.write(progress_path, {"stage": stage, "activeSample": None, "notRun": not_run})
        harness.write(run / "sample-evidence.json", evidence_by_sample)
        if failures:
            result = {"status": "Failed", "evidence": str(run), "failures": failures}
            if not_run or infrastructure_failure is not None:
                result["notRun"] = not_run
            if not_run_reasons:
                result["notRunReasons"] = not_run_reasons
            if infrastructure_failure is not None:
                result["infrastructureFailure"] = infrastructure_failure
            if unavailable_visual:
                result["visual"] = unavailable_visual
            return result
        if unavailable_visual or not_run_reasons:
            result = {"status": "Unavailable", "evidence": str(run), "visual": unavailable_visual, "notRun": not_run}
            if not_run_reasons:
                result["notRunReasons"] = not_run_reasons
            return result
        return self.passed(run)

    @staticmethod
    def passed(run):
        return {"status": "Passed", "evidence": str(run), "sha256": digest_tree(run)}


def representative_attempts(run, name):
    """evaluate() の record。代表の段（environment・shaders・render）も、代表サンプルの試行として同じ履歴へ残す。

    samples と player は sample_stage がサンプルごとに残すので、ここでは残さない。
    """
    def record(stage, entry):
        if stage not in ("samples", "player"):
            record_sample_attempt(run, stage, name, entry["status"], entry.get("reason", ""),
                                  entry.get("evidence", ""))
    return record


def record_sample_attempt(run, stage, name, outcome, reason, evidence):
    """Append-only history, written after every sample, so a later pass cannot hide an earlier failure."""
    path = Path(run) / "sample-attempts.json"
    history = read(path) if path.is_file() else []
    history.append({"stage": stage, "sample": name, "outcome": outcome, "reason": reason,
                    "evidence": str(evidence), "at": datetime.now(timezone.utc).isoformat()})
    harness.write(path, history)


def save_sample_checkpoint(run, stage, name, proof, project=None):
    """Called only after all sample observations passed, while the run lease is held."""
    run, proof = Path(run).resolve(), Path(proof).resolve()
    inside(proof, run)
    path = run / "sample-progress.json"
    data = read(path) if path.is_file() else {}
    entry = {"status": "Passed", "evidence": str(proof), "sha256": digest_tree(proof),
             "completedAt": datetime.now(timezone.utc).isoformat()}
    if project is not None:
        entry["project"] = {"path": str(project.resolve()), "sha256": digest_tree(project, INPUT_DIRS)}
    data.setdefault(stage, {})[name] = entry
    harness.write(path, data)


def load_sample_checkpoint(run, stage, name, temp):
    path = run / "sample-progress.json"
    if not path.is_file():
        return None
    entry = read(path).get(stage, {}).get(name)
    if not entry or entry.get("status") != "Passed":
        return None
    proof = inside(Path(entry["evidence"]).resolve(), run.resolve())
    if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
        raise RuntimeError(f"Sample evidence changed: {stage}/{name}")
    if stage == "samples":
        saved = entry["project"]
        project = inside(Path(saved["path"]).resolve(), temp.resolve())
        if not project.is_dir() or digest_tree(project, INPUT_DIRS) != saved["sha256"]:
            raise RuntimeError(f"Sample input changed: {stage}/{name}")
        if name == "grass":
            verify_grass_standard_player_input(read(proof / "player-input.json"), project)
    return entry


def execution_plan(inputs, run, temp, names, requested, sources=None):
    """Read-only preview. Identity is all-or-nothing across candidate changes."""
    report_path = run / "report.json"
    report = read(report_path) if report_path.is_file() else None
    matching = report is not None and report.get("inputs") == inputs
    rows = []
    for stage in requested:
        row = {"stage": stage, "action": "Execute", "reason": "No matching completed evidence"}
        if report is not None and not matching:
            row.update(action="NewRunRequired", reason="Candidate, inputs, environment, scope or harness changed")
        elif matching:
            entry = report["stages"][stage]
            if entry["status"] == "Passed":
                proof = inside(Path(entry["evidence"]).resolve(), run.resolve())
                if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
                    raise RuntimeError("Passed evidence changed: " + stage)
                row.update(action="Reuse", reason="Input identity and evidence fingerprint match", evidence=str(proof))
            if stage in ("samples", "player"):
                checkpoints = {name: load_sample_checkpoint(run, stage, name, temp) for name in names}
                row["samples"] = {name: "Reuse" if entry or row["action"] == "Reuse" else "Execute"
                                  for name, entry in checkpoints.items()}
                row["sampleEvidence"] = {name: entry["evidence"] for name, entry in checkpoints.items() if entry}
        rows.append(row)
    purpose = {"runPurpose": inputs["runPurpose"]} if "runPurpose" in inputs else {}
    plan = {**purpose, "matchingIdentity": matching, "stages": rows, "unityStarted": False}
    if sources is not None:
        plan["workPlan"] = work_plan.build(inputs, {name: sources[name] for name in names}, rows)
    return plan


def maintenance_path(config):
    frozen = HERE.parents[1] / "corpus" / "_maintenance"
    return frozen if frozen.is_dir() else config["corpus"] / "_maintenance"


def freeze_runtime(run, config):
    """Keep the executable harness, not just receipts, with each accepted candidate."""
    root = run / "runtime"
    root.mkdir()
    mapping = {}
    for path in issue_cases.files():
        mapping[Path("Tools/SampleProjectAcceptance") / path.relative_to(HERE)] = path
    for path in HERE.iterdir():
        if path.is_file() and path.suffix in (".py", ".cs", ".json") and not path.name.startswith("test_"):
            mapping[Path("Tools/SampleProjectAcceptance") / path.name] = path
    for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py"):
        mapping[Path("corpus/_maintenance") / name] = maintenance_path(config) / name
    hashes = {}
    for relative, source in mapping.items():
        target = root / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
        hashes[relative.as_posix()] = harness.sha(target)
    harness.write(run / "runtime-manifest.json", hashes)
    return root / "Tools/SampleProjectAcceptance/accept.py"


def verify_runtime(run):
    root = (run / "runtime").resolve()
    hashes = read(run / "runtime-manifest.json")
    for relative, digest in hashes.items():
        path = inside((root / relative).resolve(), root)
        if not path.is_file() or harness.sha(path) != digest:
            raise RuntimeError("Frozen runtime changed: " + relative)
    required = "Tools/SampleProjectAcceptance/accept.py"
    if required not in hashes:
        raise RuntimeError("Frozen runtime entry is missing")
    return root / required


def worker(config, profile, args, sources, names, run):
    if (run / "runtime-manifest.json").is_file():
        verify_runtime(run)
    with activity(config) as lease:
        handed_over = getattr(args, "tree_identity", None)
        with timed(run, "worker-identity", precomputedTrees=bool(handed_over) and not args.resume):
            trees = load_tree_identity(run, handed_over, sources) if handed_over else None
            # A resumed stage may reuse evidence without copying or resolving its inputs.
            # Recheck those inputs after the queue wait before accepting any saved evidence.
            inputs = identity(config, profile, args, sources, names, None if args.resume else trees)
        report_path = run / "report.json"
        priority = None
        if args.resume:
            report = read(report_path)
            if digest := report["inputs"].get("priorityPlanSha256"):
                priority = priority_plan.load(run, digest)
                inputs["priorityPlanSha256"] = digest
            if inputs != report["inputs"]:
                raise RuntimeError("Inputs changed. Use a new Run ID.")
            for entry in report["stages"].values():
                if entry["status"] == "Passed":
                    proof = inside(Path(entry["evidence"]).resolve(), run)
                    if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
                        raise RuntimeError(f"Passed evidence changed: {proof}")
        else:
            if getattr(args, "priority_input", None):
                selected = selected_stages(args.full, bool(names), args.stop_after, args.with_player)
                priority = prepare_priority(args.priority_input, inputs, run, config, names, selected, sources)
                inputs["priorityPlanSha256"] = priority_plan.freeze(run, priority)
            report = {"inputs": inputs, "stages": {stage: {"status": "NotRun"} for stage in STAGES}}
        harness.write(report_path, report)
        package = run / "Omni.tgz"
        if not args.resume:
            shutil.copyfile(config["package"], package)
        if harness.sha(package) != args.sha256:
            raise RuntimeError("Frozen Core archive changed")
        execution = Execution(config, profile, args, sources, names, run, package, inputs)
        execution.priority = priority
        execution.lease = lease
        if args.resume:
            for stage in ("samples", "player"):
                for name in names:
                    load_sample_checkpoint(run, stage, name, execution.temp)
        selected = selected_stages(args.full, bool(names), args.stop_after, args.with_player)
        return evaluate(report, selected, leased(lease, execution.stage), lambda: harness.write(report_path, report),
                        representative_attempts(run, profile["representative"]))


def resolve_priority_policy(path):
    policy = read(path)
    if bounds := policy.pop("gitDiff", None):
        diff = priority_plan.from_diff(harness.REPO, bounds)
        specified = policy.get("changes", [])
        explicit = {row["path"] for row in specified}
        policy["changes"] = [*specified, *({"path": item, "features": priority_plan.change_features(item)}
                                          for item in diff["paths"] if item not in explicit)]
        policy["resolvedDiff"] = diff
    policy["measurementRuns"] = [str((path.parent / entry).resolve()) for entry in policy.get("measurementRuns", [])]
    return policy


def prepare_priority(path, inputs, run, config, names, selected, sources, plan=None):
    policy = resolve_priority_policy(path)
    history_paths = [Path(entry) for entry in policy["measurementRuns"]]
    if run in history_paths or len(set(history_paths)) != len(history_paths):
        raise ValueError("Priority measurement Runs must be prior, unique Runs")
    if plan is None:
        plan = execution_plan(inputs, run, config["temp"] / ("omni-accept-" + run.name), names, selected, sources)
    return priority_plan.build(plan["workPlan"], policy, priority_plan.history(history_paths),
                               inputs["firstSamples"])


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("profile", choices=PROFILE_NAMES)
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--environment", help="Select a registered environment for this acceptance profile")
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--sha256", required=True, type=str.lower)
    parser.add_argument("--samples", nargs="+")
    parser.add_argument("--first-samples", nargs="+", default=[])
    parser.add_argument("--full", action="store_true")
    parser.add_argument("--qualify-converter", action="store_true")
    parser.add_argument("--standard-urp-config", action="store_true",
                        help="Use Editor-standard URP Config in disposable copies of the 6.6.8–6.6.12 corpus")
    parser.add_argument("--resume", action="store_true")
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--priority-input", type=Path)
    parser.add_argument("--priority-table", type=Path, help="Write a Markdown priority table in plan-only mode")
    parser.add_argument("--stop-after", choices=STAGES)
    parser.add_argument("--with-player", action="store_true")
    parser.add_argument("--direct", action="store_true",
                        help="Use a locally owned Windows Job and private desktop without the shared broker")
    parser.add_argument("--worker", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument(TREE_IDENTITY_ARGUMENT, nargs=2, help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    if args.priority_input and args.resume:
        parser.error("Resume uses the saved priority plan")
    if args.priority_table and not args.plan_only:
        parser.error("--priority-table requires --plan-only")
    if args.plan_only and args.worker:
        parser.error("Plan-only cannot run as a worker")
    if args.priority_input:
        args.priority_input = args.priority_input.resolve(strict=True)
    if args.tree_identity and not args.worker:
        parser.error("Tree identity is passed only to the worker")
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,70}", args.run_id):
        parser.error("Invalid Run ID")
    if not re.fullmatch(r"[a-f0-9]{64}", args.sha256) or (args.full and args.samples):
        parser.error("Provide a SHA-256 and choose either --samples or --full")
    if args.qualify_converter and (args.full or args.samples or args.first_samples or args.with_player):
        parser.error("Converter qualification only runs the representative environment, shader and render stages")
    try:
        selected_stages(args.full, bool(args.samples), args.stop_after, args.with_player)
    except ValueError as error:
        parser.error(str(error))
    args.config = args.config.resolve()
    config = paths(args.config, args.direct)
    run = inside((config["results"] / args.run_id).resolve(), config["results"])
    if args.plan_only and args.resume and (run / "runtime-manifest.json").is_file():
        frozen_entry = verify_runtime(run)
        if frozen_entry != Path(__file__).resolve():
            result = subprocess.run([sys.executable, "-B", str(frozen_entry), *argv],
                                    env=dict(os.environ, PYTHONIOENCODING="utf-8"),
                                    stdout=subprocess.PIPE, encoding="utf-8")
            if result.returncode:
                sys.stdout.write(result.stdout)
                return result.returncode
            plan = json.loads(result.stdout)
            work_plan.add_saved_run_inventory(plan, run)
            print(json.dumps(plan, ensure_ascii=False, indent=2))
            return 0
    try:
        profile = select_profile(read(HERE / "profiles.json"), args.profile, args.environment)
        if args.standard_urp_config:
            profile = standard_urp_profile(profile)
    except ValueError as error:
        parser.error(str(error))
    sources, names = preflight(config, profile, args)
    selected = selected_stages(args.full, bool(names), args.stop_after, args.with_player)
    dependencies = None
    if "samples" in selected and not args.resume and not args.worker:
        dependencies = inspect_sample_dependencies(sources, names, profile)
        if dependencies["failedReferences"] and not args.plan_only:
            # Pin the rejection to this attempt before reaching a GPU or Unity.
            run.mkdir()
            receipt = run / "sample-dependencies.json"
            harness.write(receipt, dependencies)
            print(json.dumps({"status": "Unavailable", "reason": "Missing or mismatched authored sample dependencies",
                              "evidence": str(receipt), "sampleDependencies": dependencies},
                             ensure_ascii=False, indent=2))
            return 2
    if args.plan_only:
        inputs = identity(config, profile, args, sources, names)
        existing = read(run / "report.json") if (run / "report.json").is_file() else {}
        if digest := existing.get("inputs", {}).get("priorityPlanSha256"):
            inputs["priorityPlanSha256"] = digest
        plan = execution_plan(inputs, run, config["temp"] / ("omni-accept-" + args.run_id), names, selected, sources)
        if profile.get("compatibility") and not args.qualify_converter:
            plan["managerCompatibility"] = {
                "status": "Passed" if "compatibilityUiEvidenceSha256" in inputs else "Unavailable",
                "requiredCases": sorted(ui_compatibility.CASES),
                "evidenceSha256": inputs.get("compatibilityUiEvidenceSha256"),
            }
        if dependencies is not None:
            plan["sampleDependencies"] = dependencies
        if digest:
            plan["priorityPlan"] = priority_plan.load(run, digest)
        elif args.priority_input:
            plan["priorityPlan"] = prepare_priority(args.priority_input, inputs, run, config, names, selected, sources, plan)
        if args.priority_table:
            if "priorityPlan" not in plan:
                parser.error("--priority-table requires a new or saved priority plan")
            args.priority_table.write_text(priority_plan.markdown(plan["priorityPlan"]), encoding="utf-8")
        print(json.dumps(plan, ensure_ascii=False, indent=2))
        return 0
    if args.worker and args.direct:
        native_isolation.verify_worker()
        return worker(config, profile, args, sources, names, run)
    if args.worker:
        task = require_isolated_worker(broker_status(config), args.run_id, os.getpid())
        os.environ["OMNI_ACCEPT_BGO_JOB"] = task["jobName"]
        os.environ["OMNI_ACCEPT_ISOLATION_REQUIRED"] = "1"
        return worker(config, profile, args, sources, names, run)
    env = broker_env(config)
    if not args.direct:
        require_isolated_broker(broker_status(config))
    if not guard_call(config, "--status").get("healthy"):
        raise RuntimeError("MemoryGuard is unavailable")
    if args.preflight:
        if profile.get("urpContentSha256"):
            require_profile_urp_contents(profile, digest_tree(config["urpContents"]))
        print(json.dumps({"status": "Ready", "environment": profile, "run": str(run),
                          "packageSha256": args.sha256, "samples": names,
                          "sampleDependencies": dependencies}, ensure_ascii=False))
        return 0
    if args.resume:
        if not (run / "report.json").is_file():
            raise RuntimeError("No report exists for this Run ID")
    else:
        policy = resolve_priority_policy(args.priority_input) if args.priority_input else None
        run.mkdir()
        freeze_runtime(run, config)
        if dependencies is not None:
            harness.write(run / "sample-dependencies.json", dependencies)
        if policy is not None:
            args.priority_input = run / "priority-input.json"
            harness.write(args.priority_input, policy)
    worker_args = worker_arguments(args)
    if (run / "runtime-manifest.json").is_file():
        worker_args[1] = str(verify_runtime(run))
    # Fingerprint the corpus before queueing, so the GPU lease starts at the first step that needs it.
    # A Run frozen before this argument existed keeps hashing inside its own worker.
    if TREE_IDENTITY_ARGUMENT in Path(worker_args[1]).read_text(encoding="utf-8"):
        with activity(config), timed(run, "tree-identity-before-lease", sources=len(sources)):
            trees = tree_identity(config, sources)
        require_profile_urp_contents(profile, trees["urpSha256"])
        if args.resume:
            require_same_trees(trees, read(run / "report.json"))
        worker_args += save_tree_identity(run, trees)
    if args.direct:
        code = native_isolation.run_worker(
            [sys.executable, *worker_args], env, run, run / ("direct-" + os.urandom(5).hex()))
        print(f"Direct acceptance worker exit {code}: {run / 'report.json'}")
        return code
    spec_path = run / ("spec-" + os.urandom(5).hex() + ".json")
    harness.write(spec_path, acceptance_spec(config, args.run_id, run, worker_args))
    result = subprocess.run(broker_command(config, "run", "--spec", str(spec_path)),
                            env=env, capture_output=True, encoding="utf-8")
    code, record = broker_result(result.returncode, result.stdout)
    harness.write(run / "broker-result.json", record)
    if result.stderr:
        print(result.stderr, file=sys.stderr, end="")
    print("BGO result: " + str(run / "broker-result.json"))
    return code


def broker_result(returncode, stdout):
    """Return (exit code, broker-result.json record) for one BGO run.

    BGO marks every non-zero child exit as Failed and exits 1, but keeps the child's code in
    task.exitCode. A worker that ended Unavailable (2) therefore stays 2 here
    (DevelopmentDocs/Verification.md: Failed=1, Unavailable=2). BGO's own Cancelled/Unavailable stays as BGO returned it.
    """
    try:
        reply = json.loads(stdout)
        if not isinstance(reply, dict):
            raise ValueError("BGO response is not an object")
    except ValueError:
        return returncode, {"exitCode": returncode, "error": "Invalid BGO response"}
    task = reply.get("task") if isinstance(reply.get("task"), dict) else {}
    worker_code = task.get("exitCode")
    record = {
        "exitCode": returncode, "workerExitCode": worker_code, "error": reply.get("error"),
        "task": {key: task.get(key) for key in
                 ("id", "status", "reason", "submittedAt", "startedAt", "endedAt", "artifactDirectory")},
    }
    if returncode == 1 and task.get("status") == "Failed" and worker_code == 2:
        return 2, record
    return returncode, record


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, RuntimeError, KeyError, subprocess.SubprocessError) as error:
        print(f"Acceptance unavailable: {error}", file=sys.stderr)
        sys.exit(2)

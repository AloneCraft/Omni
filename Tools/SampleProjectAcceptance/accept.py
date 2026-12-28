"""Run versioned Core acceptance without opening the checkout in Unity."""
import argparse
from collections import Counter
import contextlib
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import stat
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
MEMORY_HEARTBEAT_RECOVERY_SECONDS = 480
FANTASY_FLOOR_MATERIAL_UNAVAILABLE = "Fantasy VFXTestScene floor has no usable rendered material"
KNOWN_FANTASY_FLOOR_SOURCE = {
    "scene": sample_visual.FANTASY_VFX_TEST_SCENE,
    "sha256": "930df5dad319a1932734a79d4c40dec990346cefec093e1eceb95edb5e545534",
    "materialGuid": "17b0187c8b12d474fb6aeb1aa150a790",
    "materialFileId": 239378781582670930,
}
KNOWN_FANTASY_FLOOR_SOURCES = {
    source["scene"]: source for source in (
        KNOWN_FANTASY_FLOOR_SOURCE,
        {**KNOWN_FANTASY_FLOOR_SOURCE, "scene": sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE,
         "sha256": "8fd2f20f6f105094900680232b933f68ea859ee8f03c375f070139c65fbd78a5"},
    )
}
# The source repair removes five broken references and leaves the same floor material slot.
REPAIRED_FANTASY_ORIGINAL_FLOOR_SOURCE = {
    **KNOWN_FANTASY_FLOOR_SOURCES[sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE],
    "sha256": KNOWN_FANTASY_FLOOR_SOURCE["sha256"],
}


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
    if getattr(args, "corpus_projects", False):
        arguments += ["--corpus-projects"]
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
    if getattr(args, "grass_near_view", False):
        arguments += ["--grass-near-view"]
    if getattr(args, "first_samples", None):
        arguments += ["--first-samples", *args.first_samples]
    if getattr(args, "sample_batch", None):
        arguments += ["--sample-batch", *args.sample_batch]
    if getattr(args, "priority_input", None):
        arguments += ["--priority-input", str(args.priority_input)]
    return arguments
INPUT_DIRS = ("Assets", "Packages", "ProjectSettings")
DEFAULT_PROJECT_INPUTS = Path(r"D:\Unity\Omni検証\Omni受け入れテスト\1,読み込みプロジェクト")
PROJECT_REPRESENTATIVE = "Universal3Dsample"
URP_PACKAGE = "com.unity.render-pipelines.universal"
CONFIG_PATHS = ("corpus", "package", "editor", "licenseEvidence",
                "memoryGuard", "temp", "results", "urpContents")
BROKER_PATHS = ("bgo", "bgoState", "mailbox")
HARNESS_FILES = ("accept.py", "profiles.json", "run.py", "SampleAcceptance.cs", "SampleRsuvInput.cs",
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
UNIVERSAL_3D_URP_CONFIG_SHA = "99e385bcd9343217b5c2faa979bfb9f002275b43885bbde9cd5dbab557100202"
STANDARD_URP_CONFIG = {
    "version": "17.7.0",
    "sha256": "244493c9f083b8ec9268bdf70711e082ffaefffcbf23d043369d40d9a1aab8a2",
}


def standard_urp_profile(profile):
    dependencies = profile.get("renderDependencies", {})
    expected = dependencies.get(URP_CONFIG_PACKAGE, {})
    base, separator, alias = profile.get("converterProfile", "").partition("@")
    standard = profile.get("standardUrpConfig")
    if standard is None and profile["urp"] == STANDARD_URP_CONFIG["version"]:
        standard = STANDARD_URP_CONFIG
    if not separator or alias != LEGACY_URP_CONFIG_SHA or expected.get("sha256") != alias:
        raise ValueError("Standard URP Config migration requires the registered legacy configuration")
    if standard is None or standard.get("version") != profile["urp"]:
        raise ValueError("No standard URP Config is pinned for this environment")
    return {**profile, "converterProfile": base,
            "renderDependencies": {**dependencies, URP_CONFIG_PACKAGE: standard},
            "replaceLegacyUrpConfig": True}


def original_project_profile(profile):
    profile = {**profile, "representative": PROJECT_REPRESENTATIVE}
    if profile.get("converterProfile", "").endswith("@" + LEGACY_URP_CONFIG_SHA):
        return standard_urp_profile(profile)
    return profile


def use_standard_urp_config(project, *, original_project=False, urp_version=STANDARD_URP_CONFIG["version"],
                            standard_digest=STANDARD_URP_CONFIG["sha256"]):
    packages = project / "Packages"
    embedded = packages / URP_CONFIG_PACKAGE
    if embedded.exists():
        known = {LEGACY_URP_CONFIG_SHA}
        if original_project:
            known.update((UNIVERSAL_3D_URP_CONFIG_SHA, standard_digest))
        if embedded.is_symlink() or not embedded.is_dir() or digest_tree(embedded) not in known:
            raise ValueError(f"Unknown embedded URP Config in the sample copy: {embedded}")
        embedded.rename(project / "LegacyUrpConfig~")
    manifest_path = packages / "manifest.json"
    manifest = read(manifest_path)
    manifest["dependencies"][URP_CONFIG_PACKAGE] = urp_version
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
    r"|Omni\.Editor\.Manager\.Tests\.H2PlateWindow[xywhz]_h[0-9]+"
    r"|OmniInputProbeWindow[xywhz]_h[0-9]+"
    r"|Omni\.Editor\.BatchRendering\.OmniLightProbeSpaceValidationWindow[xywhz]_h[0-9]+"
    r"|Omni\.Issue\.[0-9a-f]{32}_h[0-9]+"
    r"|Omni\.RenderingProfile\.Approved\.[0-9a-f]{64}_h[0-9]+")
# GrassEnvironmentProfileCatalog's 10,000-item quota allows 1,428 flat v1 rows on Unity Mono.
GRASS_CATALOG_MAX_PROFILES = 1428


def is_acceptance_editor_pref(name):
    if not name.startswith("Omni") or NON_BEHAVIOR_EDITOR_PREF.fullmatch(name):
        return False
    marker = re.fullmatch(r"Omni\.BrgShaderStripping\.Original:(.+[/\\]Assets)_h[0-9]+", name)
    if marker:
        project = Path(marker[1]).parent
        if project.is_absolute():
            # The Editor restores this setting only in the original project's GraphicsSettings.
            try:
                Path(project.anchor).stat()
            except OSError:
                return True
            try:
                project.stat()
            except FileNotFoundError:
                return False
            except OSError:
                return True
    return True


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


GRASS_SHADOW_BY_PHASE = {"on": True, "repeat": True, "shadow-off": False, "grass-off": False, "return": True}


def grass_shadow_observations(receipt):
    observations = receipt.get("shadowStates")
    if not isinstance(observations, list) or len(observations) != len(GRASS_SHADOW_BY_PHASE):
        raise ValueError("expected one Grass render observation per control")
    states = {entry["phase"]: entry for entry in observations}
    if states.keys() != GRASS_SHADOW_BY_PHASE.keys():
        raise ValueError("Grass render observations do not identify every control")

    reference = states["on"].get("cameraAspect")
    for phase in GRASS_SHADOW_BY_PHASE:
        aspect = states[phase].get("cameraAspect")
        if type(aspect) not in (int, float) or not 0 < aspect < float("inf"):
            raise ValueError(f"Grass render camera aspect is unproven for {phase}: {aspect!r}")
        if aspect != reference:
            raise ValueError(f"Grass render camera aspect differs for {phase}: {aspect:g} vs on {reference:g}")
    return states


def inspect_grass_player(output, scenes, grass_mode=None, *, near_view=False, require_capture_proof=False):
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
            if require_capture_proof:
                states = grass_shadow_observations(receipt)
                for phase, casting in GRASS_SHADOW_BY_PHASE.items():
                    if (states[phase].get("mainLightShadows") is not True or
                            states[phase].get("castGrassShadows") is not casting):
                        return "Unavailable", f"Grass shadow state is unproven: {scene}/{phase}"
                    try:
                        clock = read(output / (prefix + phase + ".clock.json"))
                        if (clock["stage"], clock["file"], clock["camera"]) != (
                                phase, prefix + phase + ".png", camera["camera"]):
                            raise ValueError("capture identity differs")
                        sample_visual.validate_capture_clock(clock, 1.0, 1)
                    except (OSError, KeyError, TypeError, ValueError) as error:
                        return "Unavailable", f"Grass fixed clock is unproven: {scene}/{phase}: {error}"
            on, repeat, shadow_off, grass_off, returned = (
                sample_visual.decode_png(output / (prefix + phase + ".png"))
                for phase in GRASS_SHADOW_BY_PHASE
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


def fantasy_loaders_in_build(scenes):
    return {
        loader: sample_visual.FANTASY_DEMO_BY_SAMPLE[sample]
        for sample, loader in sample_visual.FANTASY_LOADER_BY_SAMPLE.items()
        if loader in scenes and (sample == "fantasy" or sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE in scenes)
    }


def inspect_brg_packet(receipt, mode, camera):
    if not isinstance(receipt, dict) or receipt.get("expected") != mode:
        return "Unavailable", "Missing Scene BRG observation for the requested mode"
    before, after = receipt.get("before"), receipt.get("after")
    for sample in (before, after):
        if (not isinstance(sample, dict) or not camera or sample.get("camera") != camera
                or not isinstance(sample.get("view"), str) or not sample["view"].isdigit()
                or int(sample["view"]) == 0
                or any(type(sample.get(key)) is not int or sample[key] < 0
                       for key in ("frame", "generation", "owned", "visible", "commands", "sequence"))
                or any(type(sample.get(key)) is not bool for key in ("active", "packet"))):
            return "Unavailable", "Incomplete Scene BRG camera observation"
    if any(before[key] != after[key] for key in ("frame", "generation", "view")):
        return "Failed", "Scene BRG frame, generation or camera changed during capture"
    if mode == "on" and after["active"] and after["packet"] and min(
            after["owned"], after["visible"], after["commands"], after["sequence"] - before["sequence"]) > 0:
        return "Passed", "New visible Scene BRG packet for the captured camera"
    if mode == "off" and all(not s["active"] and not s["packet"] and not any(
            s[k] for k in ("owned", "visible", "commands", "sequence")) for s in (before, after)):
        return "Passed", "Scene BRG inactive during capture"
    return "Failed", "Scene BRG ownership or visible packet disagrees with the requested mode"


def inspect_brg_renderers(path, owned):
    entities, slots = set(), set()
    enabled = 0
    try:
        with path.open(encoding="utf-8-sig") as stream:
            for line, text in enumerate(stream, 1):
                row = json.loads(text)
                if not isinstance(row, dict):
                    return "Unavailable", f"Invalid BRG renderer record at line {line}"
                entity, slot = row.get("entity"), row.get("slot")
                if (not isinstance(entity, str) or not entity.isdecimal() or int(entity) <= 0
                        or not isinstance(row.get("path"), str) or not row["path"]
                        or type(row.get("residentEnabled")) is not bool):
                    return "Unavailable", f"Incomplete BRG renderer identity at line {line}"
                if (row.get("registered") is not True or row.get("forceRenderingOff") is not True
                        or type(slot) is not int or slot <= 0
                        or type(row.get("generation")) is not int or row["generation"] <= 0):
                    return "Failed", f"Renderer {entity} lacks resident ownership or suppression at line {line}"
                if entity in entities or slot in slots:
                    return "Failed", f"Duplicate BRG renderer or resident slot at line {line}"
                entities.add(entity)
                slots.add(slot)
                enabled += row["residentEnabled"]
    except (OSError, ValueError) as error:
        return "Unavailable", f"Cannot read BRG renderer evidence: {error}"
    if len(entities) != owned or (owned and not enabled):
        return "Failed", f"BRG owned={owned}, suppressed={len(entities)}, enabled={enabled}"
    return "Passed", f"{owned} suppressed renderers with unique resident slots, {enabled} enabled"


def inspect_player(result, step, without_camera, *, expected_unity, require_grass=False, grass_mode=None, standard_brg=None,
                   require_clock=False, require_fantasy_floor=False, fantasy_floor_source=None, scene_evidence=None):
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
    if standard_brg is not None and (standard_brg not in ("on", "off") or step != "build-standard"
            or record.get("standardBrgRequested") != standard_brg or record.get("radialPreparation") is not False):
        return "Failed", "Standard Scene BRG build mode was not confirmed"
    if record["result"] != "Succeeded" or record["errors"] or not scenes:
        return "Failed", "Build result is not a clean success"
    fantasy_loaders = fantasy_loaders_in_build(scenes)
    if any(scenes[0] != loader or scenes.count(loader) != 1 or demo not in scenes
           for loader, demo in fantasy_loaders.items()):
        return "Failed", "Fantasy Loader must appear once, at startup, with Demo in the build"
    if grass_mode and record.get("radialPreparation") is not (grass_mode == "radial"):
        return "Failed", f"Grass {grass_mode} build selected the wrong preparation mode"
    exit_code = read(output / "process.json")["exitCode"]
    if not (output / "completed.json").is_file():
        if exit_code != 0:
            return "Failed", "Player exited with a non-zero code before reporting completion"
        return "Unavailable", "Player did not report completion"
    completed = read(output / "completed.json")
    if completed["sceneCount"] != len(scenes) or len(set(scenes)) != len(scenes):
        return "Failed", "Player scene count differs or build scenes are duplicated"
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
    first_problem = None
    known_floor_unavailable = False
    brg_captures = 0
    for index, scene in enumerate(scenes):
        outcome, reason = inspect_player_scene(output, index, scenes, without_camera, require_clock,
                                              radial_preparation=record.get("radialPreparation"))
        scene_result = {"index": index, "outcome": outcome, "reason": reason}
        if standard_brg is not None and outcome == "Passed":
            camera = read(output / f"scene-{index}.camera.json")["camera"]
            if camera:
                brg_captures += 1
                path = output / f"scene-{index}.brg.json"
                receipt = read(path) if path.is_file() else None
                packet, detail = inspect_brg_packet(receipt, standard_brg, camera)
                if packet == "Passed":
                    packet, ownership = inspect_brg_renderers(
                        output / f"scene-{index}.brg-renderers.jsonl", receipt["after"]["owned"])
                    detail += ". " + ownership
                scene_result["sceneBrg"] = {"mode": standard_brg, "outcome": packet, "reason": detail}
                if packet != "Passed":
                    outcome, reason = packet, detail
                    scene_result.update(outcome=outcome, reason=reason)
        if require_fantasy_floor and scene in sample_visual.FANTASY_VFX_TEST_SCENES and outcome == "Passed":
            floor_outcome, floor_reason = inspect_fantasy_player_floor(output, index)
            known_source = (
                fantasy_floor_source == KNOWN_FANTASY_FLOOR_SOURCES[scene]
                or (scene == sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE
                    and fantasy_floor_source == REPAIRED_FANTASY_ORIGINAL_FLOOR_SOURCE)
            )
            if (require_clock and known_source
                    and (floor_outcome, floor_reason) == ("Unavailable", FANTASY_FLOOR_MATERIAL_UNAVAILABLE)):
                known_floor_unavailable = True
                scene_result["floor"] = {"outcome": floor_outcome, "reason": floor_reason,
                                         "source": fantasy_floor_source}
                scene_result["reason"] += "; floor Unavailable: known missing source material"
            else:
                outcome, reason = floor_outcome, floor_reason
                scene_result.update(outcome=outcome, reason=reason)
        if scene_evidence is not None:
            scene_evidence[scene] = scene_result
        if outcome != "Passed" and first_problem is None:
            first_problem = outcome, reason
    if exit_code != 0:
        return "Failed", "Player exited with a non-zero code"
    if completed["failedScenes"]:
        return "Failed", "Player reported one or more scene failures"
    if first_problem is not None:
        return first_problem
    if standard_brg is not None and not brg_captures:
        return "Unavailable", "No camera captured for the Scene BRG comparison"
    if require_grass:
        return inspect_grass_player(output, scenes, grass_mode, require_capture_proof=require_clock)
    reason = f"{len(scenes)} scene(s) loaded; {len(set(without_camera) - fantasy_loaders.keys())} without a camera by design"
    if known_floor_unavailable:
        reason += "; Fantasy VFXTestScene floor Unavailable: known missing source material"
    return "Passed", reason


def inspect_player_scene(output, index, scenes, without_camera, require_clock, *, radial_preparation=None):
    scene = scenes[index]
    capture, camera, errors = (output / f"scene-{index}.png", output / f"scene-{index}.camera.json",
                               output / f"scene-{index}.errors.txt")
    try:
        if not errors.is_file():
            return "Unavailable", f"Scene {index} did not record load or rendering completion"
        error_text = errors.read_text(encoding="utf-8-sig").strip()
        if error_text:
            return "Failed", f"Scene {scene} logged errors: {error_text.splitlines()[0]}"
        if not camera.is_file():
            return "Unavailable", f"Scene {index} camera receipt is missing"
        observation = read(camera)
        if observation["scene"] != scene:
            return "Failed", f"Scene {index} is {observation['scene']}, expected {scene}"
        fantasy_demo = fantasy_loaders_in_build(scenes).get(scene)
        if fantasy_demo:
            receipt = output / f"scene-{index}.loader.json"
            if not receipt.is_file():
                return "Unavailable", "Fantasy Loader startup receipt is missing"
            startup = read(receipt)
            if not isinstance(startup, dict):
                return "Unavailable", "Fantasy Loader startup receipt is malformed"
            loaded = startup.get("loadedScenes")
            if (startup.get("scene") != scene or not isinstance(loaded, list)
                    or len(loaded) != len(scenes) or not all(isinstance(path, str) for path in loaded)
                    or set(loaded) != set(scenes)
                    or startup.get("ready") is not True or startup.get("fadeObserved") is not True):
                return "Failed", "Fantasy Loader did not complete the additive loads and overlay fade"
            if not observation["camera"] or observation.get("cameraScene") != fantasy_demo:
                return "Failed", "Fantasy Loader was not captured through the loaded Demo camera"
        if not observation["camera"]:
            if scene in without_camera and observation.get("expectedNoCamera") is True:
                return "Passed", "Scene loaded without a camera by design"
            return "Failed", f"Scene {scene} has no capture camera"
        if not capture.is_file() or not capture.stat().st_size:
            return "Unavailable", f"Scene {scene} capture is missing"
        if require_clock:
            try:
                clock = read(output / f"scene-{index}.clock.json")
                if (clock["stage"] != "player" or clock["file"] != capture.name
                        or clock["camera"] != observation["camera"]):
                    raise ValueError("capture identity differs")
                sample_visual.validate_capture_clock(clock, 1.0, 1)
            except (OSError, KeyError, TypeError, ValueError) as error:
                return "Unavailable", f"Scene {scene} fixed clock evidence is invalid: {error}"
            if scene in sample_visual.FANTASY_VFX_TEST_SCENES:
                if (not isinstance(radial_preparation, bool) or clock.get("radialCameraObserved") is not True
                        or not isinstance(clock.get("radialCameraEnabled"), bool)):
                    return "Unavailable", "Fantasy VFXTestScene render-time camera mode evidence is missing"
                if clock["radialCameraEnabled"] != radial_preparation:
                    return "Failed", "Fantasy VFXTestScene rendered with a camera mode different from the Player build"
            if scene == sample_visual.VFX_LEARNING_SCENE:
                outcome, reason = inspect_vfx_player(output, index, scene, observation["camera"])
                if outcome != "Passed":
                    return outcome, reason
    except (OSError, ValueError, KeyError, TypeError) as error:
        return "Unavailable", f"Scene {scene} receipts are invalid: {error}"
    return "Passed", "Scene loaded and a capture was recorded"


def inspect_fantasy_player_floor(output, index):
    prefix = output / f"scene-{index}-floor"
    try:
        floor = read(prefix.with_suffix(".json"))
        camera = read(output / f"scene-{index}.camera.json")["camera"]
        if floor["renderer"] != "Plane" or not floor["mesh"] or floor["forceRenderingOffRestored"] is not True:
            return "Failed", "Fantasy VFXTestScene floor renderer or visibility restoration differs"
        materials = floor["materials"]
        if not materials or any(not item["name"] or not item["shader"] or item["shader"] == "Hidden/InternalErrorShader"
                                or item["shaderSupported"] is not True or item["passCount"] <= 0 for item in materials):
            return "Unavailable", FANTASY_FLOOR_MATERIAL_UNAVAILABLE
        images = []
        for condition in ("visible", "hidden", "restored"):
            image = prefix.with_name(f"{prefix.name}-{condition}.png")
            clock = read(image.with_suffix(".clock.json"))
            if (clock["stage"], clock["file"], clock["camera"]) != (condition, image.name, camera):
                raise ValueError(f"invalid floor capture identity for {condition}")
            sample_visual.validate_capture_clock(clock, 1.0, 1)
            images.append(sample_visual.decode_png(image))
        normal = sample_visual.decode_png(output / f"scene-{index}.png")
        if any(frame[:2] != (1280, 720) for frame in (normal, *images)):
            raise ValueError("floor control did not use the Player capture resolution")
        policy = sample_visual.load_policy()
        visible, hidden, restored = images
        threshold = policy["channelThreshold"]
        if sample_visual.differing_fraction(normal, visible, threshold) > policy["maxDifferentFraction"]:
            return "Unavailable", "Fantasy VFXTestScene floor control did not reproduce the normal Player image"
        if sample_visual.differing_fraction(visible, hidden, threshold) == 0:
            return "Failed", "Fantasy VFXTestScene floor did not contribute visible pixels"
        if sample_visual.differing_fraction(visible, restored, threshold) > policy["maxDifferentFraction"]:
            return "Failed", "Fantasy VFXTestScene floor image did not recover after visibility restoration"
    except (OSError, ValueError, KeyError, TypeError, zlib.error) as error:
        return "Unavailable", f"Fantasy VFXTestScene floor evidence is incomplete: {error}"
    return "Passed", "Fantasy VFXTestScene floor material and visible contribution were verified"


def inspect_vfx_player(output, index, scene, camera):
    phases = ("shown", "shown-repeat", "hidden", "hidden-repeat", "restored-transition", "restored")
    prefix = output / f"scene-{index}-vfx"
    try:
        receipt = read(prefix.with_suffix(".json"))
        particles = receipt["frameParticleCounts"]
        if (receipt["scene"] != scene or receipt["camera"] != camera or receipt["simulationSeconds"] != 1
                or receipt["radial"] is not True or receipt["taaHistoryReset"] is not True
                or type(receipt["graphCount"]) is not int or receipt["graphCount"] <= 0
                or not isinstance(particles, list) or len(particles) != len(phases)
                or any(type(count) is not int or count <= 0 or count != particles[0] for count in particles)):
            raise ValueError("The VFX Player did not establish fixed simulation and a live, stable graph state")
        frames = {}
        for phase in phases:
            image = prefix.with_name(f"{prefix.name}-{phase}.png")
            clock = read(image.with_suffix(".clock.json"))
            if (clock["stage"], clock["file"], clock["camera"]) != (phase, image.name, camera):
                raise ValueError(f"VFX frame identity differs: {phase}")
            sample_visual.validate_capture_clock(clock, 1.0, 1)
            frames[phase] = sample_visual.decode_png(image)
        if len({frame[:2] for frame in frames.values()}) != 1:
            raise ValueError("VFX control frames have different resolutions")
        policy = sample_visual.load_policy()

        def difference(first, second):
            return sample_visual.differing_fraction(frames[first], frames[second], policy["channelThreshold"])

        if max(difference("shown", "shown-repeat"), difference("hidden", "hidden-repeat"),
               difference("shown", "restored")) > policy["maxDifferentFraction"]:
            return "Unavailable", "The VFX Player captures did not stabilize or recover"
        if min(difference("shown", "hidden"), difference("restored", "hidden")) < policy["minSubjectFraction"]:
            return "Failed", "VFX contribution was not visible in the Windows Player"
        return "Passed", "VFX visibility, fixed time and restoration verified"
    except (OSError, ValueError, KeyError, TypeError, zlib.error) as error:
        return "Unavailable", f"VFX Player capture evidence is incomplete: {error}"


def compare_fog_player_pair(directory):
    cameras = {
        sample_visual.URP_FOG_SAMPLE_SCENE: ["Main Camera"],
        "Assets/URPFog/Scenes/TransparentScene.unity": ["Main Camera", "Overlay Camera"],
    }
    steps = ("build-standard", "build")
    rows = []
    try:
        standard, radial = (read(directory / (step + ".json"))["scenes"] for step in steps)
        if (not isinstance(standard, list) or standard != radial or
                any(standard.count(scene) != 1 for scene in cameras)):
            raise ValueError("The fog Player pair must contain both authored scenes in the same order")
        policy = sample_visual.load_policy()
    except (OSError, ValueError, KeyError, TypeError) as error:
        return {"outcome": "Unavailable", "reason": f"Fog Player pair evidence is incomplete: {error}", "rows": rows}

    for scene, expected_cameras in cameras.items():
        try:
            key = f"scene-{standard.index(scene)}"
            frames = []
            controls = {}
            for step, expected_radial in zip(steps, (False, True), strict=True):
                output = directory / (step + "-player")
                info = read(output / (key + ".camera.json"))
                fog = read(output / (key + ".fog.json"))
                if (info["scene"], info["camera"], fog["scene"], fog["renderedCameras"]) != (
                        scene, expected_cameras[0], scene, expected_cameras):
                    raise ValueError(f"{step}: fog camera stack did not render as authored for {scene}")
                if fog["radialCamera"] is not expected_radial or fog["targetsRestored"] is not True:
                    raise ValueError(f"{step}: fog camera mode or target restoration differs for {scene}")
                clock = read(output / (key + ".clock.json"))
                image = output / (key + ".png")
                if (clock["stage"], clock["file"], clock["camera"]) != ("player", image.name, info["camera"]):
                    raise ValueError(f"{step}: fog clock does not identify the Player image for {scene}")
                sample_visual.validate_capture_clock(clock, 1.0, 1)
                decoded = sample_visual.decode_png(image)
                if decoded[:2] != (640, 360):
                    raise ValueError(f"{step}: fog capture must match the Editor's 640×360 comparison")
                frames.append(decoded)
                if len(expected_cameras) > 1:
                    control = read(output / f"{key}-fog-overlay.json")
                    if (control["baseOnlyCameras"] != expected_cameras[:1] or control["restoredCameras"] != expected_cameras
                            or control["restoredStackAndTargets"] is not True):
                        raise ValueError(f"{step}: the overlay control did not restore the authored camera stack and targets")
                    differences = []
                    for condition in ("base-only", "overlay-restored"):
                        image = output / f"{key}-fog-{condition}.png"
                        clock = read(image.with_suffix(".clock.json"))
                        if (clock["stage"], clock["file"], clock["camera"]) != (condition, image.name, info["camera"]):
                            raise ValueError(f"{step}: invalid fog overlay control clock identity for {condition}")
                        sample_visual.validate_capture_clock(clock, 1.0, 1)
                        differences.append(sample_visual.differing_fraction(decoded, sample_visual.decode_png(image),
                                                                            policy["channelThreshold"]))
                    contribution, restored = differences
                    controls[step] = {"contributionPixels": round(contribution * 640 * 360),
                                      "restorationPixels": round(restored * 640 * 360),
                                      "passed": contribution > 0 and restored <= policy["maxDifferentFraction"]}
            a, b = frames
            fraction = sample_visual.differing_fraction(a, b, policy["channelThreshold"])
            horizon = sample_visual.urp_fog_horizon_comparison(policy, "urpfog", scene, "convert", a, b, fraction)
            scored = horizon.get("scoredDifferent", fraction)
            horizon_row = horizon.get("urpFogHorizon")
            scored_image = b
            if horizon_row and horizon_row["withinAllowance"]:
                stride = a[0] * 3
                start = horizon_row["row"] * stride
                end = start + stride
                scored_image = (*b[:2], b[2][:start] + a[2][start:end] + b[2][end:])
            perceptual, _ = sample_visual.perceptual_comparison(a, scored_image, policy["perceptualLimits"])
            if scored_image is not b:
                perceptual["rawValues"] = sample_visual.perceptual_comparison(a, b, policy["perceptualLimits"])[0]["values"]
            rows.append({"scene": scene, "differentPixels": round(fraction * a[0] * a[1]), **horizon,
                         "perceptual": perceptual, "overlayControls": controls,
                         "passed": (scored <= policy["maxDifferentFraction"] and perceptual["passed"] and
                                    all(item["passed"] for item in controls.values()))})
        except (OSError, ValueError, KeyError, TypeError, zlib.error) as error:
            rows.append({"scene": scene, "outcome": "Unavailable", "reason": str(error)})
    unavailable = [row for row in rows if row.get("outcome") == "Unavailable"]
    if unavailable:
        reasons = " / ".join(f"{row['scene']}: {row['reason']}" for row in unavailable)
        return {"outcome": "Unavailable", "reason": f"Fog Player pair evidence is incomplete: {reasons}", "rows": rows}
    failures = sum(not row["passed"] for row in rows)
    return {"outcome": "Failed" if failures else "Passed",
            "reason": f"{failures} of {len(rows)} fog Player scene pairs failed visual or overlay controls", "rows": rows}


def compare_water_player_pair(directory):
    try:
        standard, radial = (read(directory / (step + ".json")) for step in ("build-standard", "build"))
        if standard["scenes"] != radial["scenes"] or standard["scenes"].count(sample_visual.WATER_SCENE) != 1:
            raise ValueError("Water Player scenes differ")
        index = standard["scenes"].index(sample_visual.WATER_SCENE)
        receipts = [read(directory / (step + "-player") / f"scene-{index}-water.json") for step in ("build-standard", "build")]
        if (receipts[0]["radialCamera"] is not False or receipts[1]["radialCamera"] is not True
                or receipts[0]["camera"] != receipts[1]["camera"]
                or any(r["scene"] != sample_visual.WATER_SCENE or r["shaderTimeSeconds"] != 1 for r in receipts)):
            return {"outcome": "Failed", "reason": "Water Player camera mode or capture conditions differ"}
        def checked_paths(step, camera):
            paths = {name: directory / (step + "-player") / f"scene-{index}-water-{name}.png"
                     for name in sample_visual.WATER_CONTROLS}
            for control, image in paths.items():
                try:
                    clock = read(image.with_suffix(".clock.json"))
                    if (clock["stage"], clock["file"], clock["camera"]) != (control, image.name, camera):
                        raise ValueError("capture identity differs")
                    sample_visual.validate_capture_clock(clock, 1.0, 1)
                except (OSError, KeyError, TypeError, ValueError) as error:
                    raise ValueError(f"{step}/{control}: {error}") from error
            return paths

        return sample_visual.compare_water_controls(
            checked_paths("build-standard", receipts[0]["camera"]),
            checked_paths("build", receipts[1]["camera"]),
            sample_visual.load_policy())
    except (OSError, ValueError, KeyError, TypeError, zlib.error) as error:
        return {"outcome": "Unavailable", "reason": f"Water Player pair evidence is incomplete: {error}"}


def compare_grass_player_pair(directory, *, near_view=False):
    try:
        standard, radial = (read(directory / (step + ".json")) for step in ("build-standard", "build"))
        if (standard["scenes"] != radial["scenes"] or standard.get("radialPreparation") is not False
                or radial.get("radialPreparation") is not True):
            return {"outcome": "Failed", "reason": "Grass build scenes or rendering modes do not match the intended pair"}
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        return {"outcome": "Unavailable", "reason": f"Grass Player build evidence is incomplete: {error}"}
    return compare_grass_controls((directory / "build-standard-player", directory / "build-player"),
                                  "Grass Player", near_view=near_view)


def compare_grass_controls(outputs, label, *, near_view=False):
    try:
        pattern = "scene-*.grass-near-controls.json" if near_view else "scene-*.grass-controls.json"
        controls = [sorted(output.glob(pattern)) for output in outputs]
        if not all(len(files) == 1 for files in controls) or controls[0][0].name != controls[1][0].name:
            return {"outcome": "Unavailable", "reason": "The paired Grass Scene could not be identified"}
        native, converted = (read(files[0]) for files in controls)
        if (not native.get("captureState") or any(native.get(field) != converted.get(field)
                                                for field in ("scene", "camera", "captureState"))):
            return {"outcome": "Unavailable", "reason": "Grass scene, camera or capture state differs"}
        # Older runs have no render-time observations. Current formal captures require them.
        if "shadowStates" in native or "shadowStates" in converted:
            native_aspect, converted_aspect = (grass_shadow_observations(receipt)["on"]["cameraAspect"]
                                               for receipt in (native, converted))
            if native_aspect != converted_aspect:
                return {"outcome": "Unavailable", "reason": f"{label} render camera aspect differs: "
                        f"standard {native_aspect:g}, radial {converted_aspect:g}"}
        policy = sample_visual.load_policy()
        prefix = controls[0][0].name.removesuffix("controls.json")
        fractions = {}
        for phase in ("on", "shadow-off", "grass-off"):
            images = (sample_visual.decode_png(output / (prefix + phase + ".png")) for output in outputs)
            fractions[phase] = sample_visual.differing_fraction(*images, policy["channelThreshold"])
        passed = max(fractions.values()) <= policy["maxDifferentFraction"]
        return {"outcome": "Passed" if passed else "Failed", "differentFractions": fractions,
                "reason": f"{label} images match" if passed else f"{label} images differ beyond visual policy",
                "scene": native["scene"], "channelThreshold": policy["channelThreshold"],
                "maxDifferentFraction": policy["maxDifferentFraction"]}
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zlib.error) as error:
        return {"outcome": "Unavailable", "reason": f"{label} pair evidence is incomplete: {error}"}


def inspect_grass_editor_pair(directory, scene, *, require_capture_proof=False):
    outputs = (directory / "grass-editor-standard-captures", directory / "grass-editor-radial-captures")
    checks = {}
    for view in ("authored", "near"):
        near = view == "near"
        for output, mode in zip(outputs, ("standard", "radial"), strict=True):
            outcome, reason = inspect_grass_player(output, [scene], mode, near_view=near,
                                                   require_capture_proof=require_capture_proof)
            if outcome != "Passed":
                checks[view] = {"outcome": outcome, "reason": f"{mode} Grass Editor {view}: {reason}"}
                break
        else:
            checks[view] = compare_grass_controls(outputs, "Grass Editor", near_view=near)
    outcomes = {item["outcome"] for item in checks.values()}
    outcome = next((value for value in ("Failed", "Unavailable") if value in outcomes), "Passed")
    return {"outcome": outcome, "reason": "; ".join(f"{view}: {item['reason']}" for view, item in checks.items()),
            "views": checks}


def inspect_grass_near_pair(directory, *, require_capture_proof=False):
    for step, mode in (("build-standard", "standard"), ("build", "radial")):
        scenes = read(directory / (step + ".json"))["scenes"]
        outcome, reason = inspect_grass_player(directory / (step + "-player"), scenes, mode, near_view=True,
                                               require_capture_proof=require_capture_proof)
        if outcome != "Passed":
            return {"outcome": outcome, "reason": f"{mode} Grass near view: {reason}"}
    return compare_grass_player_pair(directory, near_view=True)


def combine_visual(fixture, parity, *, grass_editor=None):
    """Every sample needs Standard parity; a registered fixture check must also pass."""
    checks = {"standardParity": parity}
    if fixture is not None:
        checks["fixture"] = fixture
    if grass_editor is not None:
        checks["grassEditor"] = grass_editor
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
    if "projectInputs" in config:
        value = config["projectInputs"]
        if not isinstance(value, str) or not Path(value).is_absolute():
            raise ValueError("projectInputs must be an absolute path")
        result["projectInputs"] = Path(value).resolve()
    result["transport"] = config.get("transport", "file")
    if result["transport"] not in ("file", "pipe"):
        raise ValueError("Transport must be explicitly file or pipe")
    if "unityWorkerCount" in config:
        workers = config["unityWorkerCount"]
        if type(workers) is not int or not 1 <= workers <= 4:
            raise ValueError("unityWorkerCount must be an integer from 1 to 4")
        result["unityWorkerCount"] = workers
    return result


def inside(path, root):
    if not path.is_relative_to(root) or path == root:
        raise ValueError(f"Path is outside its owned root: {path}")
    return path


def acceptance_work_root(base, run_id):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]*", run_id) or run_id.endswith("."):
        raise ValueError(f"Invalid acceptance Run ID: {run_id}")
    base = Path(base).resolve()
    root = base / ("omni-accept-" + run_id)
    if root.resolve() != root:
        raise ValueError(f"Acceptance work root was redirected: {root}")
    return root


WORK_OWNER = ".omni-accept-owned.json"


def clean_acceptance_work(base, run_id, run, *, preserve_checkpoints=False):
    """Remove temporary Unity data only after the worker and its child processes have stopped."""
    run = Path(run).resolve()
    root = acceptance_work_root(base, run_id)
    if run.is_relative_to(root):
        raise ValueError(f"Acceptance evidence is inside the cleanup target: {run}")
    if not root.exists():
        return 0
    marker = root / WORK_OWNER
    try:
        if not marker.is_file() or read(marker) != {"run": str(run), "runId": run_id}:
            print(f"Temporary acceptance folder has no matching ownership record: {root}", file=sys.stderr)
            return 0
        retained = set()
        progress = run / "sample-progress.json"
        if preserve_checkpoints and progress.is_file():
            for entry in read(progress).get("samples", {}).values():
                if entry.get("status") == "Passed" and "project" in entry:
                    project = inside(Path(entry["project"]["path"]).resolve(), root)
                    retained.add(project.relative_to(root).parts[0])
        targets = ([item for item in root.iterdir() if item.name not in retained and item != marker]
                   if retained else [root])
        # On Windows shutil.rmtree removes directory junctions without traversing their targets.
        # Refuse a redirected top-level deletion target before modifying any directory.
        for target in targets:
            if target.resolve() != target:
                raise ValueError(f"Cleanup target was redirected: {target}")

        def retry_read_only(remove, path, error):
            if not isinstance(error, PermissionError):
                raise error
            candidate = Path(path)
            attributes = getattr(candidate.lstat(), "st_file_attributes", 0)
            if (not filesystem_path(candidate.resolve()).is_relative_to(filesystem_path(root)) or
                    attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT or
                    not attributes & stat.FILE_ATTRIBUTE_READONLY):
                raise error
            candidate.chmod(stat.S_IWRITE)
            remove(path)

        removed = []
        for target in targets:
            native_target = filesystem_path(target)
            for attempt in range(3):
                try:
                    if native_target.is_dir():
                        shutil.rmtree(native_target, onexc=retry_read_only)
                    else:
                        try:
                            native_target.unlink()
                        except PermissionError as error:
                            retry_read_only(os.unlink, native_target, error)
                    break
                except FileNotFoundError:
                    break
                except PermissionError:
                    if attempt == 2:
                        raise
                    time.sleep(0.5)
            removed.append(str(target))
        harness.write(run / "work-cleanup.json",
                      {"status": "Passed", "removed": removed, "retained": sorted(retained)})
        return 0
    except (OSError, ValueError, KeyError, TypeError) as error:
        harness.write(run / "work-cleanup.json", {"status": "Failed", "root": str(root), "error": str(error)})
        print(f"Temporary acceptance cleanup failed: {error}", file=sys.stderr)
        return 2


def source_project(config, profile, name):
    source = inside((config["corpus"] / "source" / profile["environment"] / name).resolve(),
                    config["corpus"] / "source")
    for folder in INPUT_DIRS:
        if not (source / folder).is_dir():
            raise ValueError(f"Missing sample input: {source / folder}")
    manifest = read(source / "Packages/manifest.json")["dependencies"]
    if "com.alonecraft.omni" in manifest or (source / "Packages/com.alonecraft.omni").exists():
        raise ValueError(f"Sample must start without Omni: {source}")
    if manifest.get("com.unity.render-pipelines.universal") != profile["urp"]:
        raise ValueError(f"Unexpected URP declaration: {source}")
    version = (source / "ProjectSettings/ProjectVersion.txt").read_text(encoding="utf-8-sig")
    if not re.search(r"(?m)^m_EditorVersion:\s*" + re.escape(profile["unity"]) + r"\s*$", version):
        raise ValueError(f"Unexpected source Editor version: {source}")
    return source


def unity_version(value):
    match = re.fullmatch(r"(\d+)\.(\d+)\.(\d+)([abfp])(\d+)", value)
    if not match:
        raise ValueError(f"Unrecognized Unity Editor version: {value}")
    major, minor, patch, channel, build = match.groups()
    return int(major), int(minor), int(patch), "abfp".index(channel), int(build)


def original_version(source):
    settings = source / "ProjectSettings/ProjectVersion.txt"
    if settings.is_file():
        match = re.search(r"(?m)^m_EditorVersion:[ \t]*(\S+)", settings.read_text(encoding="utf-8-sig"))
    else:
        log = source / "Logs/Editor.log"
        match = None
        if log.is_file():
            with log.open(encoding="utf-8-sig", errors="replace") as stream:
                for line in stream:
                    if match := re.search(r"Version is '(\S+) \([0-9a-f]+\)", line):
                        break
    if not match:
        raise ValueError(f"Cannot establish the original Unity Editor version: {source}")
    unity_version(match[1])
    return match[1]


def original_projects(root, target_unity):
    sources, excluded = {}, {}
    for entry in sorted(root.iterdir(), key=lambda path: path.name.casefold()):
        if not entry.is_dir() or entry.name.startswith("."):
            continue
        source = inside(entry.resolve(), root)
        if source.parent != root or source.name != entry.name:
            raise ValueError(f"Project must be a direct child of the input root: {entry}")
        if not any((source / folder).exists() for folder in INPUT_DIRS):
            continue
        for folder in INPUT_DIRS:
            if not (source / folder).is_dir():
                raise ValueError(f"Incomplete Unity project: {source / folder}")
        dependencies = read(source / "Packages/manifest.json")["dependencies"]
        if ("com.alonecraft.omni" in dependencies or (source / "Packages/com.alonecraft.omni").exists()
                or (source / "Packages" / URP_PACKAGE).exists()):
            raise ValueError(f"Original must start without Omni or an embedded URP override: {source}")
        version = original_version(source)
        if unity_version(version) > unity_version(target_unity):
            excluded[entry.name] = f"NotApplicable: original Editor {version} is newer than {target_unity}"
        else:
            sources[entry.name] = source
    if not sources:
        raise ValueError(f"No eligible Unity projects under {root} for {target_unity}")
    return sources, excluded


def pin_project_urp(project, urp):
    manifest_path = project / "Packages/manifest.json"
    manifest = read(manifest_path)
    if manifest["dependencies"].get(URP_PACKAGE) != urp:
        manifest["dependencies"][URP_PACKAGE] = urp
        harness.write(manifest_path, manifest)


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


def require_isolated_broker(status, *, transport=None):
    if status.get("isolatedRenderProtocol") != 1:
        raise RuntimeError("Shared BGO isolated render protocol is unavailable; Unity was not started")
    if transport == "pipe" and status.get("sharedCpuBudget", 0) > 0:
        raise RuntimeError('Shared BGO CPU allocation requires a registered mailbox with transport "file"; Unity was not started')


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
            *([{"id": "workspace:" + str(config["projectInputs"]), "mode": "S"}]
              if config.get("projectInputs") and config["projectInputs"] != config["corpus"] else []),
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


def profile_dependency_fingerprints(profile):
    dependencies = profile.get("dependencies")
    if not isinstance(dependencies, list):
        return None
    fingerprints = {}
    for dependency in dependencies:
        if not isinstance(dependency, dict):
            return None
        name, version, digest = (dependency.get(field) for field in ("name", "version", "contentSha256"))
        if not all(isinstance(value, str) and value.strip() for value in (name, version, digest)):
            return None
        if name in fingerprints or not re.fullmatch(r"[0-9a-fA-F]{64}", digest):
            return None
        fingerprints[name] = (version, digest.lower())
    return fingerprints


def matches_rendered_profile_inputs(record, descriptor):
    # Unity's IsVerifiedHere binds a rendering record to these same immutable inputs.
    for field in ("converterResolvedHash", "shadersResolvedHash", "injectionSha256"):
        expected, observed = descriptor.get(field), record.get(field)
        if (not isinstance(expected, str) or not re.fullmatch(r"[0-9a-fA-F]{64}", expected)
                or not isinstance(observed, str) or expected.lower() != observed.lower()):
            return False
    contract = descriptor.get("runtimeContract")
    if not isinstance(contract, str) or not contract.strip() or record.get("runtimeContract") != contract:
        return False
    interface = descriptor.get("controllerInterfaceVersion")
    if type(interface) is not int or interface <= 0 or type(record.get("controllerInterfaceVersion")) is not int:
        return False
    if record["controllerInterfaceVersion"] != interface:
        return False
    expected = profile_dependency_fingerprints(descriptor)
    observed = profile_dependency_fingerprints(record)
    return expected is not None and observed is not None and expected.items() <= observed.items()


def archived_runtime_shader_digest(archive):
    root = "package/Runtime/Sharders/"
    files = [member for member in archive.getmembers() if member.name.startswith(root) and member.isfile()]
    if not files or len({member.name for member in files}) != len(files):
        raise ValueError("Core runtime shader archive is empty or contains duplicate paths")
    # Match PackageContentDigest's per-component ordering and hash the file bytes from the archive.
    out = hashlib.sha256()
    for member in sorted(files, key=lambda item: (item.name.lower().split("/"), item.name)):
        name = member.name.removeprefix(root)
        out.update(name.encode("utf-8") + b"\0")
        with archive.extractfile(member) as stream:
            out.update(hashlib.file_digest(stream, "sha256").digest())
    return out.hexdigest()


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
    records = descriptor.get("verification")
    if require_rendered and (not isinstance(records, list) or not any(
            isinstance(record, dict) and record.get("status") == "rendered"
            and record.get("unityVersion") == profile["unity"] and record.get("unityRevision") == profile["revision"]
            and isinstance(record.get("runId"), str) and record["runId"].strip()
            and isinstance(record.get("testedCases"), list)
            and any(isinstance(case, str) and case.strip() for case in record["testedCases"])
            and matches_rendered_profile_inputs(record, descriptor)
            for record in records)):
        raise ValueError(f"Core converter profile {expected} has no rendering verification matching the Editor revision, "
                         "converter, shaders, runtime, and declared dependencies")
    injection = descriptor.get("injectionSha256")
    if not isinstance(injection, str) or archived_runtime_shader_digest(archive) != injection.lower():
        raise ValueError(f"Core converter profile {expected} does not match the runtime shader archive")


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
    if "projectInputs" in config:
        available, _ = original_projects(config["projectInputs"], profile["unity"])
        requested = list(available) if args.full else args.samples or []
        first = getattr(args, "first_samples", []) or []
        if len(set(first)) != len(first) or any(name not in requested for name in first):
            raise ValueError("First projects must be unique members of the requested scope")
        requested = [*first, *(name for name in requested if name not in first)]
        names = [profile["representative"], *requested]
        if any(name not in available for name in names):
            raise ValueError("Unknown or ineligible original project")
        return {name: available[name] for name in names}, requested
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


def known_fantasy_floor_source(project):
    source = filesystem_path(Path(project))
    evidence_by_scene = (*KNOWN_FANTASY_FLOOR_SOURCES.values(), REPAIRED_FANTASY_ORIGINAL_FLOOR_SOURCE)
    matching = [entry for entry in evidence_by_scene
                if (source / entry["scene"]).is_file() and harness.sha(source / entry["scene"]) == entry["sha256"]]
    if len(matching) != 1:
        return None
    evidence = matching[0]
    guid = evidence["materialGuid"].encode("ascii")
    meta_guid = re.compile(rb"^guid:[ \t]*" + guid + rb"[ \t]*\r?$", re.MULTILINE | re.IGNORECASE)
    for folder in ("Assets", "Packages"):
        for meta in (source / folder).rglob("*.meta"):
            if meta_guid.search(meta.read_bytes()):
                return None
    return dict(evidence)


def digest_tree(root, folders=None, *, manager_source_order=False):
    root = filesystem_path(root)
    result = hashlib.sha256()
    files = root.rglob("*") if folders is None else (
        path for folder in folders for path in (root / folder).rglob("*"))
    # Manager evidence v2 uses the same slash-separated ordinal order as the C# producer.
    sort_key = (lambda path: path.relative_to(root).as_posix().encode("utf-16-be")) if manager_source_order else None
    for path in sorted(files, key=sort_key):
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
        evidence, digest, _ = ui_compatibility.load(config["compatibilityUiEvidence"], profile, args.sha256)
        representative = profile["representative"]
        representative_sha = trees["sources"][representative]["sha256"]
        if evidence["schemaVersion"] == 2:
            representative_sha = digest_tree(sources[representative], INPUT_DIRS, manager_source_order=True)
        ui_compatibility.verify_representative_source(evidence, representative_sha)
        compatibility = {"compatibilityUiEvidenceSha256": digest,
                         "compatibilityUiRepresentativeSha256": representative_sha}
    project_scope = {}
    if "projectInputs" in config:
        root = config["projectInputs"]
        available, excluded = original_projects(root, profile["unity"])
        project_scope["projectScope"] = {"root": str(root),
                                         "eligible": sorted(available), "excluded": excluded}
    fantasy_floors = {name: evidence for name in requested if name in sources
                      and (evidence := known_fantasy_floor_source(sources[name])) is not None}
    return {
        **compatibility,
        **project_scope,
        **({"knownFantasyFloorSources": fantasy_floors} if fantasy_floors else {}),
        **({"unityWorkerCount": config["unityWorkerCount"]} if "unityWorkerCount" in config else {}),
        **({"runPurpose": "qualify-converter"} if getattr(args, "qualify_converter", False) else {}),
        "profile": args.profile, "environment": profile,
        "packageSha256": args.sha256, "unityExeSha256": harness.sha(config["editor"]),
        "urpSha256": trees["urpSha256"],
        "harness": {name: harness.sha(HERE / name)
                    for name in harness_files(getattr(args, "direct", False))},
        **({"executionMode": "direct"} if getattr(args, "direct", False) else {}),
        "issueCases": {p.relative_to(HERE).as_posix(): harness.sha(p) for p in issue_cases.files()},
        **({} if project_scope else {
            "catalogSha256": harness.sha(config["corpus"] / "_maintenance/samples.json"),
            "corpusProfilesSha256": harness.sha(config["corpus"] / "_maintenance/profiles.json"),
        }),
        "sampleRunner": {name: harness.sha(maintenance_path(config) / name)
                         for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py")},
        "sources": trees["sources"],
        "requested": requested, "full": args.full, "withPlayer": getattr(args, "with_player", False),
        "grassNearView": "grass" in requested and (args.full or getattr(args, "grass_near_view", False)),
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
    options = {"stderr": subprocess.PIPE} if args[0] in ("--activity-refresh", "--status") else {}
    if args[0] == "--activity-refresh":
        options["timeout"] = 12
    result = subprocess.check_output([sys.executable, "-B", str(config["memoryGuard"]), *args],
                                     encoding="utf-8", errors="replace", env=broker_env(config), **options)
    return json.loads(result)


def guard_status(config):
    # The monitor replaces status.json every few seconds; Windows denies a read that lands on the replacement.
    for attempt in range(3):
        try:
            return guard_call(config, "--status")
        except subprocess.CalledProcessError as error:
            detail = error.stderr if isinstance(error.stderr, str) else ""
            contention = "status.json" in detail and re.search(r"PermissionError: \[(?:Errno 13|WinError (?:5|32))\]", detail)
            if not contention or attempt == 2:
                print(detail, file=sys.stderr, end="")
                raise
            time.sleep(0.25)


def memory_ready(config, *, retries=0, lease=None):
    for attempt in range(retries + 1):
        if lease is not None:
            lease.check()
        try:
            status = guard_status(config)
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            raise SharedInfrastructureError(f"Cannot read MemoryGuard status: {error}") from error
        if not isinstance(status, dict) or not isinstance(status.get("lastStatus"), dict):
            raise SharedInfrastructureError("MemoryGuard returned a malformed status object")
        used_percent = status.get("currentUsedPercent")
        if type(used_percent) not in (int, float) or not 0 <= used_percent <= 100:
            raise SharedInfrastructureError("MemoryGuard returned an invalid memory percentage")
        if used_percent >= 80:
            raise SharedInfrastructureError(f"MemoryGuard reported {used_percent:g}% memory use, at or above 80%")
        healthy = status.get("healthy") is True
        coding_active = status["lastStatus"].get("codingActive") is True
        if healthy and coding_active:
            return
        if attempt < retries:
            time.sleep(1)
    raise SharedInfrastructureError(f"MemoryGuard is unavailable (healthy={healthy}, codingActive={coding_active})")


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


def refresh_activity(config, token, stopped):
    # The monitor can have the existing activity JSON open when Windows tries to replace it.
    for attempt in range(3):
        try:
            guard_call(config, "--activity-refresh", token)
            return
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired) as error:
            # Three bounded attempts still fit well within the prior 120-second lease.
            detail = error.stderr if isinstance(error.stderr, str) else ""
            retryable = (isinstance(error, subprocess.TimeoutExpired) or
                         (f"{token}.tmp" in detail and f"{token}.json" in detail and
                          re.search(r"PermissionError: \[WinError (?:5|32)\]", detail)))
            if not retryable or attempt == 2:
                print(detail, file=sys.stderr, end="")
                raise
            if stopped.wait(0.25):
                return


@contextlib.contextmanager
def activity(config):
    token = guard_call(config, "--activity-start")["token"]
    stopped = threading.Event()
    lease = ActivityLease()

    def refresh():
        while not stopped.wait(20):
            try:
                refresh_activity(config, token, stopped)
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
    shutil.copyfile(harness_dir / "SampleRsuvInput.cs", scripts / "Editor/SampleRsuvInput.cs")
    shutil.copyfile(harness_dir / "SamplePlayerAcceptance.cs", scripts / "SamplePlayerAcceptance.cs")
    return project


def validate_vfx_batch_stage(report, step, scene):
    if (report.get("step") != step or report.get("errors") != [] or
            sum(item.get("path") == scene and not item.get("exclusion")
                for item in report.get("scenes", ())) != 1):
        raise RuntimeError(f"{step}: Unity did not complete the requested VFX scene")


def vfx_human_review(review, candidate, scene, asset, step, fingerprints, *, simulation_frames, camera):
    decisions = review / "vfx-human-review.json"
    if not decisions.is_file():
        return None
    return next((entry for entry in read(decisions)["decisions"]
                 if (entry["candidateSha256"], entry["scene"], entry["asset"], entry["stage"], entry["sourceSha256"],
                     entry["simulationFrames"], entry["camera"])
                 == (candidate, scene, asset, step, fingerprints, simulation_frames, camera)), None)


def vfx_assessment(machine_outcome, decision):
    if decision == "Approved" and machine_outcome != "Unavailable":
        return "Passed"
    if decision == "Rejected":
        return "Failed"
    if decision == "RetakeWithAlignedTime":
        return "Unavailable"
    return machine_outcome


def score_vfx_review_images(review, policy):
    review = Path(review).resolve()
    reviewed = read(review / "vfx-human-review.json")
    rows = []
    for entry in reviewed["decisions"]:
        run = review.parent / "RawReview103-668" / entry["runId"]
        if read(run / "input-proof.json")["candidate"] != entry["candidateSha256"]:
            raise ValueError(f"The saved VFX candidate differs from the review of {entry['asset']}")
        batch = read(run / "results/vfx/vfx-batch-summary.json")
        recording, = (row["webp"][entry["stage"]] for row in batch["rows"] if row["asset"] == entry["asset"])
        standard, observed = (Path(path) for path in recording["sources"])
        if ([harness.sha(standard), harness.sha(observed)] != entry["sourceSha256"] or
                harness.sha(Path(recording["raw"])) != entry["webpSha256"]):
            raise ValueError(f"Saved images do not match the review of {entry['asset']}")
        directory = standard.parent.parent.parent
        installed = read(directory / "installed-vfx.json")
        phase = entry["stage"]
        result = sample_visual.inspect_vfx_target(directory, entry["scene"], installed["targetId"],
                                                  entry["simulationFrames"], policy, sample="vfx", compared_steps=(phase,))
        score = result["rows"][0].get("steps", {}).get(phase, {}) if result["rows"] else {}
        drawing = next(row for row in result["vfxParticles"]["rows"] if row["phase"] == phase)
        rows.append({**entry, "previousMachineOutcome": entry["machineOutcome"], "machineOutcome": result["outcome"],
                     "machineReason": score.get("reason", result["reason"]),
                     "assessmentOutcome": vfx_assessment(result["outcome"], entry["decision"]),
                     "captureIssue": drawing.get("category"), "collisionHand": drawing.get("collisionHand"),
                     "subjectGeometry": score.get("vfxSubjectGeometry"), "rawDifferentFraction": score.get("different"),
                     "scoredDifferentFraction": score.get("scoredDifferent", score.get("different")),
                     "perceptual": score.get("perceptual")})
    return {"policySha256": policy["sha256"], "uncompared": reviewed["uncompared"], "rows": rows,
            "machineCounts": dict(Counter(row["machineOutcome"] for row in rows)),
            "reviewedCounts": dict(Counter(row["assessmentOutcome"] for row in rows))}


def vfx_capture_cases(exhibits):
    """Give each required frame its own receipt while keeping fallback frames together."""
    next_slot = max((entry["slot"] for entry in exhibits), default=-1) + 1
    cases = []
    for entry in exhibits:
        frames = entry["frames"]
        if not entry.get("captureEachFrame"):
            cases.append(entry)
            continue
        if not frames or len(set(frames)) != len(frames):
            raise ValueError(f"Required VFX frames must be nonempty and unique: {entry['asset']}")
        cases.append({**entry, "frames": [frames[0]]})
        for frame in frames[1:]:
            cases.append({**entry, "slot": next_slot, "frames": [frame]})
            next_slot += 1
    return cases


def capture_vfx_batch(runner, project, output, name, batch, review, *, launch_time=None, baseline_reference=None,
                      installed_reference=None, on_initial_conversion=None, capture_unmatched_standard=False):
    """Capture authored VFX viewpoints in one Play Mode per sample stage."""
    directory = output / "results" / name
    run_id = output.name
    profile = runner.profile
    import comparison_animation
    from PIL import Image

    started = time.monotonic()
    launch_lead = ((datetime.now(timezone.utc) - launch_time).total_seconds()
                   if launch_time is not None else None)
    scene, camera, exhibits = (batch[key] for key in ("scene", "camera", "exhibits"))
    exhibits = vfx_capture_cases(exhibits)
    hand_mesh_contrast = batch.get("handMeshContrast", False)
    static_mesh_product = batch.get("staticMeshProduct", False)
    authored_speaker_led_order = batch.get("authoredSpeakerLedOrder", False)
    flipbook_clip_contrast = batch.get("flipbookClipContrast", False)
    flipbook_geometry_contrast = batch.get("flipbookGeometryContrast", False)
    brush_stroke_contrast = batch.get("brushStrokeContrast", False)
    letter_output_contrast = batch.get("letterOutputContrast", False)
    back_letter_pass_contrast = batch.get("backLetterPassContrast", False)
    actor_shadow_contrast = batch.get("actorShadowContrast", False)
    playback = batch.get("flipbookPlayback", False)
    reapply_assets = set(batch.get("reapplyAssets", ()))
    flipbook_labels = {None: "通常対照", "nativeClipW": "標準の補間W対照", "solidQuad": "単色の四角形対照",
                       "singleFrameClipW": "補間なし出力のW対照", "solidRasterDepth": "既存の深度を明示した単色対照",
                       "solidProductDepth": "製品の画素深度を使う単色対照",
                       "solidFragmentDepth": "画素深度を再計算した単色対照", "texturedFragmentDepth": "画素深度を再計算した通常表示"}
    brush_labels = {None: "通常対照", "muteFront": "前面筆跡非表示", "muteBack": "背面筆跡非表示",
                    "frontDepthAlways": "前面筆跡の深度比較対照", "explicitRasterDepth": "既存深度を明示出力",
                    "fragmentWarpDepth": "画素位置から深度を再計算",
                    "letterRaster": "文字3出力のラスタ深度",
                    "letterBackFragment": "背面文字の画素深度",
                    "letterFrontBorderFragment": "前面と縁の画素深度",
                    "letterAllFragment": "文字3出力の画素深度"}
    back_letter_labels = {None: "通常対照", "shadow-caster-off": "背面文字の影なし",
                          "camera-depth-prepass-off": "背面文字の深度プリパスなし",
                          "forward-output-cyan": "背面文字のForwardを水色で表示"}
    led_capture_labels = {"compareLedDepthTest": "LED深度対照", "encodeLedAttachmentDepth": "LED深度符号化対照",
                          "muteLedForward": "LED出力停止対照", "ledCoverFirst": "LEDカバー先描画対照",
                          "ledCoverLast": "LEDカバー後描画対照"}
    led_contrast = bool(exhibits) and all(any(entry.get(key) for key in led_capture_labels) for entry in exhibits)
    internal_contrast = (flipbook_clip_contrast or flipbook_geometry_contrast or brush_stroke_contrast
                         or letter_output_contrast or back_letter_pass_contrast or actor_shadow_contrast)
    single_conversion = hand_mesh_contrast or led_contrast or internal_contrast or playback
    required_comparisons = {entry["asset"]: 4 if not single_conversion or entry["asset"] in reapply_assets else 1
                            for entry in exhibits}
    policy = sample_visual.load_policy()
    selected = {}
    baseline_frames = {}
    standard_reuse = {}
    rows = {entry["slot"]: {"asset": entry["asset"], "id": entry["id"], "attempts": [], "stages": {},
                            "captureConditions": {key: entry[key] for key in
                                                  ("fieldOfView", "freezeScene", "fixedCamera", "activateInactive", "captureStandardAlternates",
                                                   "enableDecalFeature", "flipbookNativeClipXY", "flipbookGeometryControl",
                                                    "brushStrokeControl", "cubeControl", "mutedVfxOutput", "backLetterPassControl", "suppressActorShadows",
                                                   *led_capture_labels)
                                                  if key in entry}}
            for entry in exhibits}
    timings = []
    first_webp = None
    converter_args = ()
    failure = None

    def save_summary():
        for row in rows.values():
            stages = row["stages"]
            if any(item["assessmentOutcome"] == "Failed" for item in stages.values()):
                row["category"] = "RenderingInvestigation"
            elif stages and all(item["assessmentOutcome"] == "Passed" for item in stages.values()):
                row["category"] = "Compared"
            elif row["attempts"]:
                row["category"] = "RetryCapture"
            else:
                row["category"] = "NotRun"
            standard = row.get("standard")
            if row["category"] == "NotRun" or len(stages) < required_comparisons[row["asset"]]:
                if failure:
                    row["remainingReason"] = failure
                elif row["attempts"] and "frames" not in row:
                    row["remainingReason"] = "No attempted baseline frame passed the subject and repeatability checks"
                elif standard and standard["outcome"] != "Passed":
                    row["remainingReason"] = standard["reason"]
                else:
                    row["remainingReason"] = "Required capture stages have not yet completed"
            else:
                row.pop("remainingReason", None)
        elapsed = time.monotonic() - started
        atomic(directory / "vfx-batch-summary.json", {
            "runId": run_id, "candidateSha256": runner.inputs["packageSha256"], "policySha256": policy["sha256"],
            "elapsedSeconds": elapsed, "firstWebpSeconds": first_webp,
            "elapsedSecondsFromLaunch": elapsed + launch_lead if launch_lead is not None else None,
            "firstWebpSecondsFromLaunch": (first_webp + launch_lead
                                           if first_webp is not None and launch_lead is not None else None),
            "unityLaunchReceipts": [path.name for path in sorted(directory.glob("*.process.json"))], "playerBuilds": 0,
            "baselineReference": str(baseline_reference) if baseline_reference else None,
            "installedReference": str(installed_reference) if installed_reference else None,
            "standardReuse": standard_reuse,
            "stageTimings": timings, "runError": failure, "rows": list(rows.values())})

    atomic = harness.write

    def publish(row, step, raw_webp, captures, frame_count, stem, simulation, judgement):
        published = review / "WebP" / raw_webp.name
        pending = published.with_suffix(f".{run_id}.tmp")
        archived = []
        item = {"file": published.name, "frames": frame_count, "sha256": harness.sha(raw_webp),
                "raw": str(raw_webp), "runId": run_id, "sources": [str(path) for path in captures],
                "sourceSha256": [harness.sha(path) for path in captures], "archived": archived,
                "machineOutcome": row["stages"][step]["outcome"],
                "assessmentOutcome": row["stages"][step]["assessmentOutcome"],
                "comparisonContext": {"scene": scene, "effect": row["asset"], "camera": camera, "stage": step,
                                      "simulationSeconds": simulation["simulationSeconds"],
                                      "simulationFrames": simulation["simulationFrames"],
                                      "seed": simulation["targetSeed"], "viewPoint": simulation.get("display"),
                                      **row["captureConditions"]}}
        if judgement is not None:
            item["humanReview"] = judgement["decision"]
        row.setdefault("webp", {})[step] = item
        if back_letter_pass_contrast or batch.get("letterDepthContrast") or batch.get("cubeContrast"):
            comparison = "TexIndexAdvanced-文字の深度" if batch.get("letterDepthContrast") else "TexIndexAdvanced-背面文字のパス"
            if batch.get("cubeContrast"):
                comparison = "TexIndexAdvanced-立方体の描画差"
            diagnostic = review / "WebP" / "いくつかの手法" / comparison / run_id / raw_webp.name
            diagnostic.parent.mkdir(parents=True, exist_ok=True)
            partial = diagnostic.with_suffix(".tmp")
            try:
                shutil.copyfile(raw_webp, partial)
                if harness.sha(partial) != item["sha256"]:
                    raise ValueError("The Back Letter comparison changed during publication")
                partial.replace(diagnostic)
            finally:
                partial.unlink(missing_ok=True)
            item["diagnosticWebp"] = str(diagnostic)
            return diagnostic
        if authored_speaker_led_order or internal_contrast or batch.get("privatePublication", False):
            return raw_webp
        prior = row.get("webp", {}).get("convert", {}).get("file") if step == "reenter" else None
        previous_names = {comparison_animation.comparison_filename(stem, outcome)
                          for outcome in ("Passed", "Failed", "Unavailable")}
        if prior:
            previous_names.add(prior)
        for filename in sorted(previous_names):
            old = published.parent / filename
            if not old.is_file():
                continue
            history = raw_webp.parent / "previous-webp" / step / filename
            history.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(old, history)
            archived.append({"file": filename, "raw": str(history), "sha256": harness.sha(history)})
        shutil.copyfile(raw_webp, pending)
        pending.replace(published)
        for old in archived:
            if old["file"] != published.name:
                (published.parent / old["file"]).unlink()
        index = review / "webp-index.json"
        existing = read(index) if index.is_file() else []
        atomic(index, [entry for entry in existing if entry["file"] not in previous_names] + [item])
        from image_report import deduplicate_webp_gallery

        replacements = deduplicate_webp_gallery(review, vfx_effect=row["asset"])["replacements"]
        return published.parent / replacements.get(published.name, published.name)

    def read_completed(step, frame_inputs, consumed):
        nonlocal first_webp
        for entry in frame_inputs:
            slot, target = entry["slot"], entry["id"]
            row = rows[slot]
            for frames in entry["frames"]:
                receipt = directory / "vx" / f"{slot:02}" / str(frames)
                marker = receipt / f"{step}.done"
                if marker in consumed or not marker.is_file():
                    continue
                if runner.lease is not None:
                    runner.lease.check()
                consumed.add(marker)
                error = marker.read_text(encoding="utf-8-sig")
                evidence = receipt / f"{step}-vfx.json"
                if not error and evidence.is_file():
                    observed = read(evidence)
                    graphs = [graph for graph in observed["graphs"] if graph["id"] == target]
                    if [(graph["asset"], graph["seed"]) for graph in graphs] != [(entry["asset"], observed["targetSeed"])]:
                        error = "The capture does not identify the requested VFX asset and seed"
                if error:
                    row.setdefault("captureErrors", {})[f"{step}/{frames}"] = error
                if step == "baseline":
                    presence = sample_visual.subject_presence(
                        receipt, name, policy, ("vfxParticles", scene, "vfx", "VFX particles"),
                        steps=(step,), vfx_target=target, vfx_frames=frames)
                    accepted = not error and presence["outcome"] == "Passed"
                    row["attempts"].append({"frames": frames, "error": error, "presence": presence})
                    if accepted:
                        baseline_frames.setdefault(slot, []).append(frames)
                        if slot not in selected:
                            selected[slot] = frames
                            row["frames"] = frames
                    decision = receipt / "baseline.accepted"
                    pending = decision.with_suffix(".tmp")
                    reason = presence["rows"][0].get("reason", "").lower()
                    may_be_carried_over = (not accepted and not error and
                                           any(word in reason for word in ("stabilize", "camera", "viewpoint")))
                    keep_first = accepted and not entry.get("captureStandardAlternates")
                    pending.write_text("yes" if keep_first else "reload" if may_be_carried_over else "no", encoding="ascii")
                    pending.replace(decision)
                elif step == "installed":
                    result = sample_visual.inspect_vfx_target(receipt, scene, target, frames, policy,
                                                             sample=name, compared_steps=())
                    if error:
                        result = {**result, "outcome": "Unavailable", "reason": error}
                    row["standard"] = result
                    row["frames"] = frames
                    if entry.get("captureStandardAlternates"):
                        reasons = [capture["reason"] for capture in result.get("vfxParticles", {}).get("rows", [])
                                   if capture.get("reason")]
                        row.setdefault("standardAttempts", []).append({"frames": frames, "outcome": result["outcome"],
                                                                      "reason": result["reason"], "presenceReasons": reasons})
                    accepted = result["outcome"] == "Passed"
                    if accepted:
                        selected[slot] = frames
                    if len(entry["frames"]) > 1:
                        decision = receipt / "installed.accepted"
                        pending = decision.with_suffix(".tmp")
                        pending.write_text("yes" if accepted else "no", encoding="ascii")
                        pending.replace(decision)
                else:
                    result = sample_visual.inspect_vfx_target(receipt, scene, target, frames, policy,
                                                             sample=name, compared_steps=(step,))
                    if error:
                        result = {**result, "outcome": "Unavailable", "reason": error}
                    elif capture_unmatched_standard:
                        result = {**result, "outcome": "Unavailable",
                                  "reason": "Diagnostic camera depth capture without a deterministic Standard reference"}
                    result["assessmentOutcome"] = result["outcome"]
                    row["stages"][step] = result
                    if ((not playback or row["asset"] in reapply_assets) and not error and
                            step in ("convert", "reenter") and result["outcome"] in ("Passed", "Failed")):
                        views = result["vfxParticles"]["rows"]
                        comparison = next((item for item in result["rows"] if step in item.get("steps", {})), None)
                        if comparison and len(views) == 3 and all("simulation" in view for view in views):
                            stats = comparison["steps"][step]
                            label = ("手メッシュ対照" if hand_mesh_contrast else
                                     {"convert": "初回対数化", "reenter": "対数再適用"}[step])
                            if static_mesh_product:
                                label += "-製品試作"
                            if authored_speaker_led_order:
                                label += "-LED描画順修正"
                            if flipbook_clip_contrast:
                                label += "-標準投影XY対照" if entry.get("flipbookNativeClipXY") else "-通常対照"
                            if flipbook_geometry_contrast or entry.get("flipbookGeometryControl") == "singleFrameClipW":
                                label += "-" + flipbook_labels[entry.get("flipbookGeometryControl")]
                            if brush_stroke_contrast:
                                label += "-" + brush_labels[entry.get("brushStrokeControl")]
                            if batch.get("cubeContrast"):
                                label += "-" + batch["cubeContrast"][entry.get("cubeControl", "normal")]
                            if letter_output_contrast:
                                output_name = entry.get("mutedVfxOutput")
                                label += "-文字の通常対照" if output_name is None else f"-{output_name}非表示"
                            if back_letter_pass_contrast:
                                label += "-" + back_letter_labels[entry.get("backLetterPassControl")]
                            if actor_shadow_contrast:
                                label += "-キャラクター落ち影なし" if entry.get("suppressActorShadows") else "-通常対照"
                            for condition, description in led_capture_labels.items():
                                if entry.get(condition):
                                    label += "-" + description
                            prefix = "vfx" if name == "vfx" else f"{name}-VFX"
                            stem = f"{prefix}-{entry['asset']}-{frames / 60:g}秒-{label}"
                            captures = [sample_visual.step_captures(receipt, stage)[0][comparison["key"]][1]
                                        for stage in ("installed", step)]
                            judgement = None if internal_contrast else vfx_human_review(
                                                         review, runner.inputs["packageSha256"], scene, entry["asset"],
                                                         step, [harness.sha(path) for path in captures],
                                                         simulation_frames=frames, camera=camera)
                            if judgement is not None:
                                result["humanReview"] = judgement["decision"]
                                result["assessmentOutcome"] = vfx_assessment(result["outcome"], judgement["decision"])
                            assessment = result["assessmentOutcome"]
                            filename = comparison_animation.comparison_filename(stem, assessment)
                            if hand_mesh_contrast or static_mesh_product:
                                controls = [receipt / "captures" / f"{stage}-vfx-hidden" / picture.name
                                            for picture, stage in zip(captures, ("installed", step), strict=True)]
                                measurement = sample_visual.collision_hand_coverage(
                                    (captures[0], controls[0]), (captures[1], controls[1]), policy["channelThreshold"])
                                row.setdefault("handSilhouetteByStage", {})[step] = {**measurement, "sourceSha256": [harness.sha(path)
                                                                                        for path in captures + controls]}
                            raw_webp = receipt / filename
                            comparison_animation.write_rgb_pair(raw_webp, *(sample_visual.decode_png(path) for path in captures),
                                                                policy["channelThreshold"], assessment, stats.get("different"),
                                                                perceptual=stats.get("perceptual"), observed_label=label,
                                                                title=f"{entry['asset']} / {frames / 60:g}秒",
                                                                threshold_only=bool(back_letter_pass_contrast or
                                                                                    batch.get("cubeContrast") or
                                                                                    batch.get("thresholdOnly")))
                            with Image.open(raw_webp) as animation:
                                frames_count = animation.n_frames
                            published = publish(row, step, raw_webp, captures, frames_count, stem, views[-1]["simulation"],
                                                judgement)
                            if first_webp is None:
                                first_webp = time.monotonic() - started
                            print(f"VFX-WEBP {published}", flush=True)
                    atomic(receipt / f"{step}-parity.json", result)
                save_summary()

    def installed_capture_inputs():
        return [{**entry, "frames": baseline_frames[entry["slot"]]} for entry in exhibits
                if entry["slot"] in baseline_frames]

    try:
        save_summary()
        stages = (("baseline", "Baseline"), ("installed", "Installed"), ("convert", "Convert"),
                  ("repeat", "Convert"), ("restore", "Restore"), ("reenter", "Convert"))
        if capture_unmatched_standard or (single_conversion and not reapply_assets):
            stages = stages[:3]
        if installed_reference and not baseline_reference:
            raise ValueError("Reusing installed VFX captures also requires the original baseline")
        for step, reference in (("baseline", baseline_reference), ("installed", installed_reference)):
            if reference is None:
                continue
            frame_inputs = exhibits if step == "baseline" else installed_capture_inputs()
            plan_name = f"{step}-vfx-batch.json"
            try:
                source_plan = read(reference / plan_name)
            except (OSError, ValueError):
                source_plan = None
            # Earlier exhibits can change the scene state observed by a later capture.
            if source_plan != {"targets": frame_inputs}:
                standard_reuse[step] = "Recaptured: saved ordered VFX capture plan differs or is unavailable"
                if step == "baseline" and installed_reference:
                    standard_reuse["installed"] = "Recaptured: the baseline was not reused"
                break
            for entry in frame_inputs:
                for frames in entry["frames"]:
                    relative = Path("vx") / f"{entry['slot']:02}" / str(frames)
                    source, destination = reference / relative, directory / relative
                    marker = source / f"{step}.done"
                    if not marker.is_file():
                        continue
                    destination.mkdir(parents=True, exist_ok=True)
                    for filename in (f"{step}.done", f"{step}.json", f"{step}-vfx.json"):
                        if (source / filename).is_file():
                            shutil.copyfile(source / filename, destination / filename)
                    for capture in (source / "captures").glob(f"{step}*"):
                        shutil.copytree(capture, destination / "captures" / capture.name)
            consumed = set()
            read_completed(step, frame_inputs, consumed)
            if len({marker.parent.parent for marker in consumed}) != len(frame_inputs):
                raise RuntimeError(f"The saved VFX {step} phase does not contain receipts for every exhibit")
            atomic(directory / plan_name, source_plan)
            standard_reuse[step] = "Reused"
            timings.append({"step": step, "reused": True})
            stages = stages[1:]
        if standard_reuse.get("installed") == "Reused":
            if not capture_unmatched_standard and any(row.get("standard", {}).get("outcome") != "Passed" for row in rows.values()):
                raise RuntimeError("The saved VFX standard failed repeatability or visibility validation")
            runner.install(output, name, project, run_import=False)
        for step, method in stages:
            if step == "baseline":
                frame_inputs = exhibits
            elif step == "installed":
                frame_inputs = installed_capture_inputs()
            else:
                # Contrast captures can examine shader changes within a paused simulation.
                # The normal image assessor still requires matching Standard launches for a verdict.
                frame_inputs = [{**entry, "frames": [selected[entry["slot"]]]} for entry in exhibits
                                if entry["slot"] in selected and
                                (capture_unmatched_standard or rows[entry["slot"]].get("standard", {}).get("outcome") == "Passed") and
                                (step == "convert" or required_comparisons[entry["asset"]] == 4)]
            if not frame_inputs:
                break
            if step == "installed":
                runner.install(output, name, project)
            if step == "convert":
                converter_args = runner.prepare_converter(output, name, project, profile["converterProfile"])
                if hand_mesh_contrast:
                    converter_args = (*converter_args, "-acceptanceVfxHandShaderContrast")
            plan = directory / f"{step}-vfx-batch.json"
            atomic(plan, {"targets": frame_inputs})
            stop = threading.Event()
            consumed, errors = set(), []

            def observe():
                try:
                    while not stop.wait(0.25):
                        read_completed(step, frame_inputs, consumed)
                    read_completed(step, frame_inputs, consumed)
                except Exception as error:
                    errors.append(error)

            watcher = threading.Thread(target=observe)
            options = ("-acceptanceVfxScene", scene, "-acceptanceVfxCamera", camera, "-acceptanceVfxBatch", str(plan))
            if batch.get("brushDepthContrast") and step == "convert":
                options += ("-acceptanceVfxBrushDepthInput", str(output / "brush-depth-inputs"))
            if back_letter_pass_contrast and step == "convert":
                options += ("-acceptanceVfxBackLetterPassInput", str(output / "back-letter-pass-inputs"))
            stage_started = time.monotonic()
            watcher.start()
            try:
                runner.unity(output, name, project, step, method, (*converter_args, *options))
                validate_vfx_batch_stage(runner.inspect_identity(directory, step), step, scene)
            finally:
                stop.set()
                watcher.join()
                timings.append({"step": step, "seconds": time.monotonic() - stage_started})
                save_summary()
            if errors:
                raise errors[0]
            if len({marker.parent.parent for marker in consumed}) != len(frame_inputs):
                raise RuntimeError(f"{step}: VFX batch ended with missing exhibit receipts")
            if step == "convert" and on_initial_conversion is not None:
                on_initial_conversion(directory, policy)
    except Exception as error:
        failure = str(error)
        raise
    finally:
        save_summary()
    return 1 if any(row["category"] == "RenderingInvestigation" for row in rows.values()) else (
        0 if all(len(row["stages"]) == required_comparisons[row["asset"]] and row["category"] == "Compared"
                 for row in rows.values()) else 2)



class Execution:
    # Set by worker() to the activity lease; every Unity launch and Player build checks it.
    lease = None

    def __init__(self, config, profile, args, sources, names, run, package, inputs):
        self.config, self.profile, self.args = config, profile, args
        self.sources, self.names, self.run, self.package = sources, names, run, package
        self.inputs = inputs
        self.temp = acceptance_work_root(config["temp"], args.run_id)
        try:
            self.temp.mkdir()
        except FileExistsError:
            if not self.temp.is_dir():
                raise
        else:
            harness.write(self.temp / WORK_OWNER, {"run": str(Path(run).resolve()), "runId": args.run_id})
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

    def freeze_sample_harness(self, run):
        frozen = run / "harness"
        if "projectInputs" in getattr(self, "config", {}):
            frozen.mkdir()
            for name in ("SampleAcceptance.cs", "SamplePlayerAcceptance.cs", "SampleRsuvInput.cs"):
                shutil.copyfile(HERE / name, frozen / name)
            if sample_visual.FANTASY_ORIGINAL_PROJECT in self.names:
                self.freeze_corpus_harness(run / sample_visual.FANTASY_ORIGINAL_PROJECT)
            return
        self.freeze_corpus_harness(run)

    def freeze_corpus_harness(self, run):
        run.mkdir(exist_ok=True)
        frozen = run / "harness"
        self.sample_runner.OMNI = harness.REPO
        self.sample_runner.load_harness(run)
        # The historical version adapter does not rewrite this helper.
        frozen.mkdir(exist_ok=True)
        shutil.copyfile(HERE / "SampleRsuvInput.cs", frozen / "SampleRsuvInput.cs")

    def new_project(self, run, name, *, order_speaker_led=False):
        frozen = run / "harness"
        fantasy_harness = run / sample_visual.FANTASY_ORIGINAL_PROJECT / "harness"
        if name == sample_visual.FANTASY_ORIGINAL_PROJECT and fantasy_harness.is_dir():
            frozen = fantasy_harness
        with self.timed("project-copy", name):
            project = create_project(self.sources[name], self.temp / run.name / name,
                                     self.inputs["sources"][name]["sha256"], frozen if frozen.is_dir() else HERE)
        harness.normalize_owned_sample(project, run, name, source=self.sources[name],
                                       order_speaker_led=order_speaker_led)
        if "projectInputs" in self.config:
            pin_project_urp(project, self.profile["urp"])
            if self.profile.get("replaceLegacyUrpConfig") or (project / "Packages" / URP_CONFIG_PACKAGE).exists():
                config_dependency = self.profile.get("renderDependencies", {}).get(URP_CONFIG_PACKAGE, {})
                use_standard_urp_config(project, original_project=True, urp_version=self.profile["urp"],
                                        standard_digest=config_dependency.get("sha256", STANDARD_URP_CONFIG["sha256"]))
        elif self.profile.get("replaceLegacyUrpConfig"):
            use_standard_urp_config(project, urp_version=self.profile["urp"])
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
        # Allow the monitor to publish its next heartbeat before discarding prepared inputs.
        memory_ready(self.config, retries=getattr(getattr(self, "args", None), "memory_status_retries",
                                                  MEMORY_HEARTBEAT_RECOVERY_SECONDS), lease=self.lease)
        if self.lease is not None:
            self.lease.check()
        try:
            result = harness.unity(run, name, project, step, method, extra,
                                   temp_root=self.temp, editor=self.config["editor"],
                                   worker_count=self.config.get("unityWorkerCount", 4))
        except harness.MemoryPrerequisiteError as error:
            raise SharedInfrastructureError(str(error)) from error
        if self.lease is not None:
            self.lease.check()
        log = Path(result["log"]).read_text(encoding="utf-8", errors="replace")
        shader_error = re.search(r"^[^\S\r\n]*Shader error\b[^\r\n]*", log, re.IGNORECASE | re.MULTILINE)
        failed = (result["exitCode"] != 0 or result["compileErrors"]
                  or result["lastCompileError"] >= 0 or shader_error is not None
                  or (step == "import" and result["lastTundraSuccess"] < 0))
        if method:
            directory = run / "results" / name
            check_process_isolation(directory / (step + "-isolation.json"),
                                    directory / (step + "-isolation-error.txt"), result, failed)
        if failed:
            if shader_error is not None:
                raise RuntimeError(f"{name}/{step} failed: {shader_error.group().strip()} ({result['log']})")
            raise RuntimeError(f"{name}/{step} failed: {result['log']}")
        signature = self.profile["unity"] + " (" + self.profile["revision"] + ")"
        if signature not in log:
            raise RuntimeError(f"Expected Editor {signature}: {result['log']}")
        return result

    def install(self, run, name, project, representative=False, *, run_import=True):
        harness.install_core(project, self.package)
        if representative or self.profile.get("converterProfile") is not None:
            shutil.copyfile(HERE / "RepresentativeAcceptance.cs",
                            project / "Assets/OmniAcceptance/Editor/RepresentativeAcceptance.cs")
        if run_import:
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
        if preparation := work_plan.BASELINE_PREPARATION.get(name):
            self.unity(run, name, project, *preparation)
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
            original_project = "projectInputs" in self.config
            stage_profile = None if original_project else self.profile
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
            if original_project or step in ("baseline", "installed"):
                self.inspect_identity(directory, step)
        if name == "grass":
            grass_outcome = self.sample_runner.inspect_grass_material(directory)
            if grass_outcome != "Passed":
                raise RuntimeError(f"Grass material lifecycle is {grass_outcome}: {directory}")
        sample = {} if "projectInputs" in self.config else next(
            item for item in read(self.config["corpus"] / "_maintenance/samples.json")["samples"]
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
            player_planned = name in sample_visual.FANTASY_LOADER_BY_SAMPLE and "player" in selected_stages(
                self.args.full, True, self.args.stop_after, self.args.with_player)
            parity = sample_visual.inspect(directory, name, sample_visual.load_policy(), defer_fantasy_loader=player_planned,
                                           review_unity=self.profile["unity"] if "projectInputs" in self.config else None,
                                           write_review=True, require_all_clocks=True)
        harness.write(directory / "visual-parity.json", parity)
        grass_editor = None
        if name == "grass" and self.inputs.get("grassNearView"):
            standard = Path(grass_standard_player_input(project)["path"])
            self.unity(run, name, standard, "grass-editor-standard", "GrassEditorVerification")
            self.unity(run, name, project, "grass-editor-radial", "GrassEditorVerification")
            grass_editor = inspect_grass_editor_pair(directory, sample_visual.GRASS_SCENE, require_capture_proof=True)
            harness.write(directory / "grass-editor-pair.json", grass_editor)
        visual = combine_visual(fixture, parity, grass_editor=grass_editor)
        harness.write(directory / "visual-check.json", visual)
        if visual["outcome"] != "Passed":
            return visual
        with self.timed("player-input-fingerprint", name):
            saved = {"path": str(project), "sha256": digest_tree(project, INPUT_DIRS), "buildSettings": build_settings}
            if name == "grass":
                saved["standard"] = grass_standard_player_input(project)
        harness.write(directory / "player-input.json", saved)
        return visual

    def build_player(self, run, name, project, without_camera=(), step="build", *, build_method="Build", build_args=(),
                     require_fantasy_floor=False, standard_brg=None):
        if "-acceptanceStandardBrg" in build_args:
            raise ValueError("Use standard_brg so the Player must also verify the selected mode")
        if standard_brg is not None:
            if step != "build-standard" or standard_brg not in ("on", "off"):
                raise ValueError("Scene BRG comparison requires build-standard and on or off")
            build_args = (*build_args, "-acceptanceStandardBrg", standard_brg)
        self.unity(run, name, project, step, build_method, ("-acceptanceBuildOrder", "authored", *build_args))
        if self.lease is not None:
            self.lease.check()
        memory_ready(self.config, retries=MEMORY_HEARTBEAT_RECOVERY_SECONDS, lease=self.lease)
        grass_mode = ("standard" if step == "build-standard" else "radial") if name == "grass" else None
        grass_near_view = grass_mode is not None and self.inputs.get("grassNearView", False)
        # The Player inherits this environment; only scenes the Editor saw without a Game camera are listed.
        overrides = {NO_CAMERA_VARIABLE: ";".join(sorted(without_camera)),
                     "OMNI_ACCEPT_SCENE_BRG": standard_brg or "",
                     GRASS_PLAYER_VARIABLE: "standard" if grass_mode == "standard" else "1" if grass_mode else "0",
                     GRASS_NEAR_VIEW_VARIABLE: "1" if grass_near_view else "0"}
        if require_fantasy_floor:
            overrides["OMNI_ACCEPT_FANTASY_VFX_FLOOR_CONTROL"] = "1"
        previous = {key: os.environ.get(key) for key in overrides}
        os.environ.update(overrides)
        try:
            harness.player(run, name, project, step, temp_root=self.temp, render_frames=name in ("water", "vfx"))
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
        scene_evidence = {}
        outcome, reason = inspect_player(directory, step, set(without_camera), expected_unity=self.profile["unity"],
                                         standard_brg=standard_brg,
                                         require_grass=name == "grass", grass_mode=grass_mode, require_clock=True,
                                         require_fantasy_floor=require_fantasy_floor,
                                         fantasy_floor_source=(self.inputs.get("knownFantasyFloorSources", {}).get(name)
                                                               if require_fantasy_floor else None),
                                         scene_evidence=scene_evidence)
        check = {"build": "player-check.json", "build-standard": "standard-player-check.json"}.get(
            step, f"{step}-player-check.json")
        harness.write(directory / check, {"outcome": outcome, "reason": reason,
                                          "expectedWithoutCamera": sorted(without_camera), "fixedClockCoverage": "all",
                                          "scenes": scene_evidence})
        if grass_near_view and outcome == "Passed":
            scenes = read(directory / (step + ".json"))["scenes"]
            near_outcome, near_reason = inspect_grass_player(player, scenes, grass_mode, near_view=True,
                                                             require_capture_proof=True)
            harness.write(directory / f"{step}-grass-near-check.json", {"outcome": near_outcome, "reason": near_reason})
        return outcome, reason

    def player_sample(self, run, name, sample_proof):
        saved = read(sample_proof / "player-input.json")
        source = inside(Path(saved["path"]).resolve(), self.temp)
        if digest_tree(source, INPUT_DIRS) != saved["sha256"]:
            raise RuntimeError(f"Player input changed after the sample gate: {source}")
        inputs = [("build", name, saved)]
        if name in ("water", "urpfog"):
            inputs.insert(0, ("build-standard", name + "-standard", saved))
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
            if name in ("water", "urpfog") and step == "build-standard":
                self.unity(run, name, project, name + "-prepare-standard", "Restore")
            require_floor = any((project / scene).is_file() for scene in sample_visual.FANTASY_VFX_TEST_SCENES)
            player_options = {"require_fantasy_floor": True} if require_floor else {}
            outcome, reason = self.build_player(run, name, project, without_camera, step, **player_options)
            outcomes.append((outcome, reason))
        for blocked in ("Failed", "Unavailable"):
            for outcome, reason in outcomes:
                if outcome == blocked:
                    return outcome, reason
        if name == "urpfog":
            directory = run / "results" / name
            comparison = compare_fog_player_pair(directory)
            harness.write(directory / "fog-player-pair.json", comparison)
            return comparison["outcome"], comparison["reason"]
        if name == "water":
            directory = run / "results" / name
            comparison = compare_water_player_pair(directory)
            harness.write(directory / "water-player-pair.json", comparison)
            return comparison["outcome"], comparison["reason"]
        if name == "grass":
            directory = run / "results" / name
            comparison = compare_grass_player_pair(directory)
            harness.write(directory / "grass-player-pair.json", comparison)
            if self.inputs.get("grassNearView", False):
                near_pair = inspect_grass_near_pair(directory, require_capture_proof=True)
                harness.write(directory / "grass-near-player-pair.json", near_pair)
                outcomes = {comparison["outcome"], near_pair["outcome"]}
                status = next((status for status in ("Failed", "Unavailable") if status in outcomes), "Passed")
                return status, f"Grass usual view: {comparison['reason']} / Grass near view: {near_pair['reason']}"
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
                                             self.inputs["packageSha256"], self.inputs["compatibilityUiRepresentativeSha256"],
                                             expected_evidence, directory / "manager-compatibility")
                else:
                    rule, match = observed.get("selectedUrpRule"), observed.get("selectedUrpMatch")
                    expected = self.profile["urpRule"]
                    if (rule, match) != (expected, "InRange"):
                        raise RuntimeError(f"Expected URP rule {expected} (InRange), observed {rule!r} ({match!r})")
                # inspect_identity has just verified the resolved package bytes against this fingerprint.
                harness.write(directory / "environment-identity.json", {"urpSha256": self.inputs["urpSha256"]})
        except SharedInfrastructureError as error:
            return {"status": "Unavailable", "reason": str(error), "evidence": str(run)}
        except (OSError, ValueError, RuntimeError, KeyError) as error:
            return {"status": "Failed", "reason": str(error), "evidence": str(run)}
        return self.passed(run)

    def sample_stage(self, stage):
        run = self.run / (stage + "-" + os.urandom(5).hex())
        if stage == "samples":
            run.mkdir()
            self.freeze_sample_harness(run)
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
        batch = getattr(getattr(self, "args", None), "sample_batch", None)
        for index, name in enumerate(names):
            if batch and (failures or unavailable_visual or any(n in batch for n in not_run_reasons)):
                not_run.extend(names[index:])
                break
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
                    if saved_checkpoint["status"] == "Failed":
                        failures[name] = saved_checkpoint["reason"]
                    else:
                        evidence_by_sample[name] = saved_checkpoint["evidence"]
                    harness.write(run / "reused" / (name + ".json"), saved_checkpoint)
                    continue
                if batch and name not in batch:
                    not_run.append(name)
                    not_run_reasons[name] = "Deferred by --sample-batch"
                    continue
                if stage == "samples":
                    visual = self.sample(run, name)
                    if isinstance(visual, dict) and visual.get("outcome") == "Failed":
                        failures[name] = "Sample visual gate failed: " + str(visual.get("reason", ""))
                        proof = run / "results" / name
                        if (proof / "visual-check.json").is_file():
                            with self.timed("sample-checkpoint", name):
                                save_sample_checkpoint(self.run, stage, name, proof, failure=failures[name])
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


def save_sample_checkpoint(run, stage, name, proof, project=None, *, failure=None):
    """Record completed observations while the run lease is held."""
    run, proof = Path(run).resolve(), Path(proof).resolve()
    inside(proof, run)
    if failure is not None and (stage != "samples" or project is not None or
                                read(proof / "visual-check.json").get("outcome") != "Failed"):
        raise RuntimeError(f"Missing completed visual failure: {stage}/{name}")
    path = run / "sample-progress.json"
    data = read(path) if path.is_file() else {}
    entry = {"status": "Passed" if failure is None else "Failed", "evidence": str(proof), "sha256": digest_tree(proof),
             "completedAt": datetime.now(timezone.utc).isoformat()}
    if failure is not None:
        entry["reason"] = failure
    if project is not None:
        entry["project"] = {"path": str(project.resolve()), "sha256": digest_tree(project, INPUT_DIRS)}
    data.setdefault(stage, {})[name] = entry
    harness.write(path, data)


def load_sample_checkpoint(run, stage, name, temp, *, require_project=True):
    path = run / "sample-progress.json"
    if not path.is_file():
        return None
    entry = read(path).get(stage, {}).get(name)
    if not entry or entry.get("status") not in ("Passed", "Failed"):
        return None
    proof = inside(Path(entry["evidence"]).resolve(), run.resolve())
    if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
        raise RuntimeError(f"Sample evidence changed: {stage}/{name}")
    if entry["status"] == "Failed":
        if stage != "samples" or not entry.get("reason") or read(proof / "visual-check.json").get("outcome") != "Failed":
            raise RuntimeError(f"Invalid visual failure checkpoint: {stage}/{name}")
        return entry
    if stage == "samples" and require_project:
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
                require_project = report["stages"].get("player", {}).get("status") != "Passed"
                checkpoints = {name: load_sample_checkpoint(run, stage, name, temp, require_project=require_project)
                               for name in names}
                row["samples"] = {name: "Reuse" if entry or row["action"] == "Reuse" else "Execute"
                                  for name, entry in checkpoints.items()}
                row["sampleEvidence"] = {name: entry["evidence"] for name, entry in checkpoints.items() if entry}
                row["sampleOutcomes"] = {name: entry["status"] for name, entry in checkpoints.items() if entry}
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
        inventory_path = run / "scene-inventory.json"
        priority = None
        if args.resume:
            report = read(report_path)
            if digest := report["inputs"].get("priorityPlanSha256"):
                priority = priority_plan.load(run, digest)
                inputs["priorityPlanSha256"] = digest
            if inputs != report["inputs"]:
                raise RuntimeError("Inputs changed. Use a new Run ID.")
            if digest := report.get("sceneInventorySha256"):
                if not inventory_path.is_file() or harness.sha(inventory_path) != digest:
                    raise RuntimeError("The planned scene inventory changed. Use a new Run ID.")
            for entry in report["stages"].values():
                if entry["status"] == "Passed":
                    proof = inside(Path(entry["evidence"]).resolve(), run)
                    if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
                        raise RuntimeError(f"Passed evidence changed: {proof}")
        selected = selected_stages(args.full, bool(names), args.stop_after, args.with_player)
        if not args.resume:
            if getattr(args, "priority_input", None):
                priority = prepare_priority(args.priority_input, inputs, run, config, names, selected, sources)
                inputs["priorityPlanSha256"] = priority_plan.freeze(run, priority)
            report = {"inputs": inputs, "stages": {stage: {"status": "NotRun"} for stage in STAGES}}
            if args.full:
                projects = {}
                for name in names:
                    scenes, _ = work_plan.inventory(sources[name])
                    projects[name] = {"sourceTreeSha256": inputs["sources"][name]["sha256"], "scenes": scenes}
                harness.write(inventory_path, {"candidateSha256": inputs["packageSha256"],
                                               "stages": selected, "projects": projects})
                report["sceneInventorySha256"] = harness.sha(inventory_path)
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
            require_project = report["stages"].get("player", {}).get("status") != "Passed"
            for stage in ("samples", "player"):
                for name in names:
                    load_sample_checkpoint(run, stage, name, execution.temp, require_project=require_project)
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
    parser.add_argument("--corpus-projects", action="store_true",
                        help="With --full, use all conversion projects in the configured versioned sample corpus")
    parser.add_argument("--qualify-converter", action="store_true")
    parser.add_argument("--standard-urp-config", action="store_true",
                        help="Use the registered Editor-standard URP Config in disposable sample copies")
    parser.add_argument("--resume", action="store_true")
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--priority-input", type=Path)
    parser.add_argument("--priority-table", type=Path, help="Write a Markdown priority table in plan-only mode")
    parser.add_argument("--stop-after", choices=STAGES)
    parser.add_argument("--sample-batch", nargs="+", help="Only start these pending Editor samples in this invocation")
    parser.add_argument("--with-player", action="store_true")
    parser.add_argument("--grass-near-view", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument("--direct", action="store_true",
                        help="Use a locally owned Windows Job and private desktop without the shared broker")
    parser.add_argument("--worker", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument(TREE_IDENTITY_ARGUMENT, nargs=2, help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    if not args.worker and os.environ.get(GRASS_NEAR_VIEW_VARIABLE) == "1":
        args.grass_near_view = True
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
    if args.corpus_projects and not args.full:
        parser.error("--corpus-projects requires --full")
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
        historical = args.resume and (run / "report.json").is_file() and "projectScope" not in read(run / "report.json")["inputs"]
        if historical or args.corpus_projects:
            config.pop("projectInputs", None)
        elif args.full:
            config.setdefault("projectInputs", DEFAULT_PROJECT_INPUTS.resolve())
        if "projectInputs" in config:
            profile = original_project_profile(profile)
        if args.standard_urp_config and not profile.get("replaceLegacyUrpConfig"):
            profile = standard_urp_profile(profile)
    except ValueError as error:
        parser.error(str(error))
    sources, names = preflight(config, profile, args)
    if args.sample_batch:
        batch = set(args.sample_batch)
        if (not args.full or args.stop_after != "samples" or len(batch) != len(args.sample_batch)
                or not batch.issubset(names) or not batch.issuperset(args.first_samples or [])
                or args.priority_input):
            parser.error("--sample-batch requires --full --stop-after samples, unique in-scope names including all first samples, and no priority input")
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
            if "projectInputs" in config:
                publish_review(run, profile, names, "Unavailable", receipt)
            return 2
    if args.plan_only:
        inputs = identity(config, profile, args, sources, names)
        existing = read(run / "report.json") if (run / "report.json").is_file() else {}
        if digest := existing.get("inputs", {}).get("priorityPlanSha256"):
            inputs["priorityPlanSha256"] = digest
        plan = execution_plan(inputs, run, config["temp"] / ("omni-accept-" + args.run_id), names, selected, sources)
        if args.sample_batch:
            row = next(item for item in plan["stages"] if item["stage"] == "samples")
            if row["action"] == "Execute":
                actions = row.setdefault("samples", {})
                for name in names:
                    if actions.get(name) != "Reuse":
                        actions[name] = "Execute" if name in batch else "NotRun"
                plan["workPlan"] = work_plan.build(inputs, {name: sources[name] for name in names}, plan["stages"])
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
        require_isolated_broker(broker_status(config), transport=config["transport"])
    if not guard_status(config).get("healthy"):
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
        direct_logs = run / ("direct-" + os.urandom(5).hex())
        code = native_isolation.run_worker(
            [sys.executable, *worker_args], env, run, direct_logs)
        if read(direct_logs / "result.json").get("cleanupVerified") is True:
            cleaned = cleanup_completed_acceptance(config, args.run_id, run)
            code = code or cleaned
        print(f"Direct acceptance worker exit {code}: {run / 'report.json'}")
        if args.full or "projectInputs" in config:
            publish_review(run, profile, names, f"Exit {code}")
        return code
    spec_path = run / ("spec-" + os.urandom(5).hex() + ".json")
    harness.write(spec_path, acceptance_spec(config, args.run_id, run, worker_args))
    result = subprocess.run(broker_command(config, "run", "--spec", str(spec_path)),
                            env=env, capture_output=True, encoding="utf-8")
    code, record = broker_result(result.returncode, result.stdout)
    harness.write(run / "broker-result.json", record)
    task = record.get("task", {})
    if task.get("endedAt") and task.get("status") in ("Succeeded", "Failed", "Cancelled", "Unavailable"):
        cleaned = cleanup_completed_acceptance(config, args.run_id, run)
        code = code or cleaned
    if result.stderr:
        print(result.stderr, file=sys.stderr, end="")
    print("BGO result: " + str(run / "broker-result.json"))
    if args.full or "projectInputs" in config:
        publish_review(run, profile, names, f"Exit {code}", run / "broker-result.json")
    return code


def cleanup_completed_acceptance(config, run_id, run):
    path = run / "report.json"
    player = read(path)["stages"].get("player", {}) if path.is_file() else {}
    return clean_acceptance_work(config["temp"], run_id, run, preserve_checkpoints=player.get("status") != "Passed")


def publish_review(run, profile, names, status, receipt=None):
    try:
        from image_report import write_run_index
        write_run_index(run, profile["unity"], names, STAGES, status, receipt)
    except (ImportError, OSError, ValueError, KeyError, TypeError) as error:
        print(f"Review index unavailable: {error}", file=sys.stderr)
    else:
        print("Review index: " + str(run / "index.html"))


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

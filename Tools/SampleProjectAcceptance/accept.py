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
import threading
from datetime import datetime, timezone

import run as harness
import sample_visual


HERE = Path(__file__).resolve().parent
STAGES = ("environment", "shaders", "render", "samples", "player")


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
    if args.samples:
        arguments += ["--samples", *args.samples]
    if args.full:
        arguments += ["--full"]
    if args.resume:
        arguments += ["--resume"]
    if args.stop_after:
        arguments += ["--stop-after", args.stop_after]
    if getattr(args, "with_player", False):
        arguments += ["--with-player"]
    if getattr(args, "first_samples", None):
        arguments += ["--first-samples", *args.first_samples]
    return arguments
INPUT_DIRS = ("Assets", "Packages", "ProjectSettings")
CONFIG_PATHS = ("corpus", "package", "editor", "licenseEvidence", "bgo", "bgoState",
                "mailbox", "memoryGuard", "temp", "results", "urpContents")


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def inspect_visual_safely(runner, directory, check):
    """Report a missing image dependency without converting it into a pass."""
    try:
        return runner.inspect_visual(directory, check)
    except ModuleNotFoundError as error:
        if error.name != "PIL" and not (error.name or "").startswith("PIL."):
            raise
        return {"outcome": "Unavailable", "reason": "Image dependency unavailable: " + str(error)}


NO_CAMERA_VARIABLE = "OMNI_ACCEPT_NO_CAMERA_SCENES"
BUILD_SETTINGS = "ProjectSettings/EditorBuildSettings.asset"
NO_CAMERA_NOTE = "Unavailable: no active Game camera"
MANAGER_WINDOW_LAYOUT = re.compile(r"Omni\.Editor\.Manager\.OmniManagerWindow[xywhz]_h[0-9]+")


def is_acceptance_editor_pref(name):
    return name.startswith("Omni") and MANAGER_WINDOW_LAYOUT.fullmatch(name) is None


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
    """Only the automatic (empty) Omni locale is the default; any other saved Omni preference changes behaviour."""
    changed = {name: value for name, value in prefs.items()
               if not (name.startswith("Omni.L10n.Locale_") and value == "")}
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


def expected_without_camera(proof):
    """Scenes whose Standard Editor capture found no active Game camera (for example loaders)."""
    return sorted(scene["path"] for scene in read(Path(proof) / "installed.json")["scenes"]
                  if not scene.get("captures") and any(note.startswith(NO_CAMERA_NOTE)
                                                       for note in scene.get("captureNotes", [])))


def inspect_player(result, step, without_camera):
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
    if read(output / "process.json")["exitCode"] != 0:
        return "Failed", "Player exited with a non-zero code"
    if not (output / "completed.json").is_file():
        return "Unavailable", "Player did not report completion"
    completed = read(output / "completed.json")
    if completed["sceneCount"] != len(scenes) or completed["failedScenes"]:
        return "Failed", "Player scene count differs or scenes failed"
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
    return "Passed", f"{len(scenes)} scene(s) loaded; {len(without_camera)} without a camera by design"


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


def verify_restored_materials(installed, restored):
    """Require the same scene material observations after an untouched round trip."""
    from collections import Counter
    def scenes(report):
        result = {}
        for scene in report["scenes"]:
            path = scene["path"]
            if path in result:
                raise ValueError(f"Duplicate scene observation: {path}")
            result[path] = Counter(scene["materials"])
        return result
    before, after = scenes(installed), scenes(restored)
    if before.keys() != after.keys():
        raise RuntimeError("Restored scene set differs from installed observations")
    for path in before:
        missing = before[path] - after[path]
        extra = after[path] - before[path]
        if missing or extra:
            raise RuntimeError(f"Restored materials differ in {path}: missing={list(missing.elements())[:3]}, extra={list(extra.elements())[:3]}")


def paths(config_path):
    config = read(config_path)
    result = {}
    for key in CONFIG_PATHS:
        if not isinstance(config.get(key), str) or not config[key].strip():
            raise ValueError(f"Missing external setting: {key}")
        path = Path(config[key])
        if not path.is_absolute():
            raise ValueError(f"Expected an absolute path for {key}: {path}")
        result[key] = path.resolve()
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
    env.update(BGO_STATE=str(config["bgoState"]), BGO_TRANSPORT=config["transport"],
               TEMP=str(config["temp"]), TMP=str(config["temp"]))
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


def verify_unity_isolation(receipt, process_id, expected_job, process_start):
    if (not isinstance(process_id, int) or process_id <= 0 or receipt.get("pid") != process_id or
            not isinstance(process_start, int) or isinstance(process_start, bool) or process_start <= 0 or
            receipt.get("processStartFileTimeUtc") != process_start or
            not isinstance(receipt.get("threadId"), int) or receipt["threadId"] <= 0 or
            not expected_job or receipt.get("jobName") != expected_job or receipt.get("inExpectedJob") is not True or
            not isinstance(receipt.get("threadDesktop"), str) or
            not receipt["threadDesktop"].startswith("BgoRender_") or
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


def preflight(config, profile, args):
    require_default_editor_prefs(omni_editor_prefs())
    for key in ("package", "editor", "licenseEvidence", "bgo", "memoryGuard"):
        if not config[key].is_file():
            raise ValueError(f"Missing {key}: {config[key]}")
    for key in ("corpus", "bgoState", "mailbox", "temp", "results", "urpContents"):
        if not config[key].is_dir():
            raise ValueError(f"Missing {key}: {config[key]}")
    if config["package"].suffix != ".tgz" or harness.sha(config["package"]) != args.sha256:
        raise ValueError("Core .tgz SHA-256 mismatch")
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


def identity(config, profile, args, sources, requested):
    return {
        "profile": args.profile, "environment": profile,
        "packageSha256": args.sha256, "unityExeSha256": harness.sha(config["editor"]),
        "urpSha256": digest_tree(config["urpContents"]),
        "harness": {name: harness.sha(HERE / name) for name in (
            "accept.py", "profiles.json", "run.py", "SampleAcceptance.cs",
            "SamplePlayerAcceptance.cs", "RepresentativeAcceptance.cs",
            "sample_visual.py", "visual-policy.json")},
        "catalogSha256": harness.sha(config["corpus"] / "_maintenance/samples.json"),
        "corpusProfilesSha256": harness.sha(config["corpus"] / "_maintenance/profiles.json"),
        "sampleRunner": {name: harness.sha(maintenance_path(config) / name)
                         for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py")},
        "sources": {name: {"path": str(path), "sha256": digest_tree(path, INPUT_DIRS)}
                    for name, path in sources.items()},
        "requested": requested, "full": args.full, "withPlayer": getattr(args, "with_player", False),
        "editorPrefs": omni_editor_prefs(), "python": sys.version,
        "imageDependency": image_dependency_identity(),
        "firstSamples": getattr(args, "first_samples", []) or [],
    }


def evaluate(report, requested, run_stage, save):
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
        save()
        if report["stages"][stage]["status"] != "Passed":
            return 1
    return 0


def guard_call(config, *args):
    result = subprocess.check_output([sys.executable, "-B", str(config["memoryGuard"]), *args],
                                     encoding="utf-8", env=broker_env(config))
    return json.loads(result)


def memory_ready(config):
    status = guard_call(config, "--status")
    if (not status.get("healthy") or not status.get("lastStatus", {}).get("codingActive")
            or status.get("currentUsedPercent", 100) >= 80):
        raise RuntimeError("MemoryGuard must be healthy and codingActive with memory below 80%")


@contextlib.contextmanager
def activity(config):
    token = guard_call(config, "--activity-start")["token"]
    stopped = threading.Event()

    def refresh():
        while not stopped.wait(20):
            try:
                guard_call(config, "--activity-refresh", token)
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                print(f"MemoryGuard refresh failed: {type(error).__name__}", file=sys.stderr)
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
        yield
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

    def new_project(self, run, name):
        frozen = run / "harness"
        project = create_project(self.sources[name], self.temp / run.name / name,
                                 self.inputs["sources"][name]["sha256"], frozen if frozen.is_dir() else HERE)
        harness.normalize_owned_sample(project, run, name, source=self.sources[name])
        return project

    def unity(self, run, name, project, step, method=None, extra=()):
        memory_ready(self.config)
        result = harness.unity(run, name, project, step, method, extra,
                               temp_root=self.temp, editor=self.config["editor"])
        log = Path(result["log"]).read_text(encoding="utf-8", errors="replace")
        if (result["exitCode"] != 0 or result["compileErrors"]
                or result["lastCompileError"] >= 0
                or (step == "import" and result["lastTundraSuccess"] < 0)):
            raise RuntimeError(f"{name}/{step} failed: {result['log']}")
        if method:
            isolation = run / 'results' / name / (step + '-isolation.json')
            verify_unity_isolation(read(isolation), result.get('processId'), os.environ.get('OMNI_ACCEPT_BGO_JOB'), result.get('processStartFileTimeUtc'))
        signature = self.profile["unity"] + " (" + self.profile["revision"] + ")"
        if signature not in log:
            raise RuntimeError(f"Expected Editor {signature}: {result['log']}")

    def install(self, run, name, project, representative=False):
        harness.install_core(project, self.package)
        if representative:
            shutil.copyfile(HERE / "RepresentativeAcceptance.cs",
                            project / "Assets/OmniAcceptance/Editor/RepresentativeAcceptance.cs")
        self.unity(run, name, project, "import")

    def inspect_identity(self, directory, step):
        observed = read(directory / (step + ".json"))
        if observed["unity"] != self.profile["unity"] or observed["urp"] != self.profile["urp"]:
            raise RuntimeError(f"Unexpected resolved environment: {directory / (step + '.json')}")
        actual = Path(observed["urpPath"]).resolve()
        if digest_tree(actual) != self.inputs["urpSha256"]:
            raise RuntimeError(f"Resolved URP contents differ from the expected package: {actual}")
        return observed

    def sample(self, run, name):
        project = self.new_project(run, name)
        steps = (("baseline", "Baseline"), ("installed", "Installed"), ("convert", "Convert"),
                 ("repeat", "Convert"), ("restore", "Restore"), ("reenter", "Convert"))
        directory = run / "results" / name
        # The baseline step rewrites the scene list; keep the verified authored copy for the Player build.
        build_settings = snapshot_build_settings(project, directory)
        for step, method in steps:
            if step == "installed":
                self.install(run, name, project)
            if name == "grass" and step == "convert":
                self.unity(run, name, project, "grass-lifecycle", "GrassLifecycle")
            elif name != "grass" or step in ("baseline", "installed"):
                self.unity(run, name, project, step, method)
            if name == "grass" and step in ("baseline", "installed"):
                self.sample_runner.record_grass_material(project, directory, step)
            if self.sample_runner.inspect_stage(directory, step, self.profile) != "Passed":
                raise RuntimeError(f"Failed acceptance observations: {directory / (step + '.json')}")
            if step == "restore":
                verify_restored_materials(read(directory / "installed.json"), read(directory / "restore.json"))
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
        parity = sample_visual.inspect(directory, name, sample_visual.load_policy())
        harness.write(directory / "visual-parity.json", parity)
        visual = combine_visual(fixture, parity)
        harness.write(directory / "visual-check.json", visual)
        if visual["outcome"] != "Passed":
            return visual
        harness.write(directory / "player-input.json", {"path": str(project), "sha256": digest_tree(project, INPUT_DIRS),
                                                         "buildSettings": build_settings})
        return visual

    def build_player(self, run, name, project, without_camera=()):
        self.unity(run, name, project, "build", "Build", ("-acceptanceBuildOrder", "authored"))
        memory_ready(self.config)
        # The Player inherits this environment; only scenes the Editor saw without a Game camera are listed.
        previous = os.environ.get(NO_CAMERA_VARIABLE)
        os.environ[NO_CAMERA_VARIABLE] = ";".join(sorted(without_camera))
        try:
            harness.player(run, name, project, "build", temp_root=self.temp)
        finally:
            if previous is None:
                os.environ.pop(NO_CAMERA_VARIABLE, None)
            else:
                os.environ[NO_CAMERA_VARIABLE] = previous
        directory = run / "results" / name
        player = directory / "build-player"
        process = read(player / "process.json")
        verify_unity_isolation(read(player / "player-isolation.json"), process.get("processId"), os.environ.get("OMNI_ACCEPT_BGO_JOB"), process.get("processStartFileTimeUtc"))
        outcome, reason = inspect_player(directory, "build", set(without_camera))
        harness.write(directory / "player-check.json", {"outcome": outcome, "reason": reason,
                                                        "expectedWithoutCamera": sorted(without_camera)})
        if outcome != "Passed":
            raise RuntimeError(f"Player evidence is {outcome} ({reason}): {directory}")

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
            self.unity(run, name, project, stage, "RepresentativeAcceptance." + method)
            observed = self.inspect_identity(directory, stage)
            if not observed["passed"]:
                raise RuntimeError(f"Representative {stage} failed: {directory}")
            if stage == "environment" and self.profile["compatibility"]:
                if not observed["isolatedConverter"]:
                    raise RuntimeError("Converter compile isolation is absent")
                raise RuntimeError("Zero/multiple/unsupported converter cases have no product probe contract")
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
        first = getattr(getattr(self, "args", None), "first_samples", []) or []
        for name in self.names:
            if name not in first and any(key in first for key in (*failures, *unavailable_visual)):
                not_run.append(name)
                continue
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
                        save_sample_checkpoint(self.run, stage, name, run / "results" / name, Path(saved["path"]))
                        evidence_by_sample[name] = str(run / "results" / name)
                else:
                    proof = Path(read(self.run / "report.json")["stages"]["samples"]["evidence"])
                    manifest = proof / "sample-evidence.json"
                    sample_proof = Path(read(manifest)[name]) if manifest.is_file() else proof / "results" / name
                    saved = read(sample_proof / "player-input.json")
                    source = inside(Path(saved["path"]).resolve(), self.temp)
                    if digest_tree(source, INPUT_DIRS) != saved["sha256"]:
                        raise RuntimeError(f"Player input changed after the sample gate: {source}")
                    project = self.temp / run.name / name
                    for folder in INPUT_DIRS:
                        shutil.copytree(filesystem_path(source / folder), filesystem_path(project / folder))
                    restore_build_settings(saved, sample_proof, project)
                    self.build_player(run, name, project, expected_without_camera(sample_proof))
                    save_sample_checkpoint(self.run, stage, name, run / "results" / name)
                    evidence_by_sample[name] = str(run / "results" / name)
            except Exception as error:
                # One sample's unexpected error must not discard the other samples' results.
                failures[name] = f"{type(error).__name__}: {error}"
            outcome = ("Failed" if name in failures else "Unavailable" if name in unavailable_visual
                       else "Passed")
            record_sample_attempt(self.run, stage, name, outcome,
                                  failures.get(name) or (unavailable_visual.get(name) or {}).get("reason", ""),
                                  run / "results" / name)
        harness.write(run / "sample-evidence.json", evidence_by_sample)
        if failures:
            result = {"status": "Failed", "evidence": str(run), "failures": failures}
            if not_run:
                result["notRun"] = not_run
            if unavailable_visual:
                result["visual"] = unavailable_visual
            return result
        if unavailable_visual:
            return {"status": "Unavailable", "evidence": str(run), "visual": unavailable_visual, "notRun": not_run}
        return self.passed(run)

    @staticmethod
    def passed(run):
        return {"status": "Passed", "evidence": str(run), "sha256": digest_tree(run)}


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
    return entry


def execution_plan(inputs, run, temp, names, requested):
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
                row.update(action="Reuse", reason="Input identity and evidence fingerprint match")
            if stage in ("samples", "player"):
                row["samples"] = {name: "Reuse" if load_sample_checkpoint(run, stage, name, temp) else "Execute" for name in names}
        rows.append(row)
    return {"matchingIdentity": matching, "stages": rows, "unityStarted": False}


def maintenance_path(config):
    frozen = HERE.parents[1] / "corpus" / "_maintenance"
    return frozen if frozen.is_dir() else config["corpus"] / "_maintenance"


def freeze_runtime(run, config):
    """Keep the executable harness, not just receipts, with each accepted candidate."""
    root = run / "runtime"
    root.mkdir()
    mapping = {}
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
    with activity(config):
        inputs = identity(config, profile, args, sources, names)
        report_path = run / "report.json"
        if args.resume:
            report = read(report_path)
            if inputs != report["inputs"]:
                raise RuntimeError("Inputs changed. Use a new Run ID.")
            for entry in report["stages"].values():
                if entry["status"] == "Passed":
                    proof = inside(Path(entry["evidence"]).resolve(), run)
                    if not proof.is_dir() or digest_tree(proof) != entry["sha256"]:
                        raise RuntimeError(f"Passed evidence changed: {proof}")
        else:
            report = {"inputs": inputs, "stages": {stage: {"status": "NotRun"} for stage in STAGES}}
        harness.write(report_path, report)
        package = run / "Omni.tgz"
        if not args.resume:
            shutil.copyfile(config["package"], package)
        if harness.sha(package) != args.sha256:
            raise RuntimeError("Frozen Core archive changed")
        execution = Execution(config, profile, args, sources, names, run, package, inputs)
        if args.resume:
            for stage in ("samples", "player"):
                for name in names:
                    load_sample_checkpoint(run, stage, name, execution.temp)
        selected = selected_stages(args.full, bool(names), args.stop_after, args.with_player)
        return evaluate(report, selected, execution.stage, lambda: harness.write(report_path, report))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", choices=tuple(read(HERE / "profiles.json")))
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--sha256", required=True, type=str.lower)
    parser.add_argument("--samples", nargs="+")
    parser.add_argument("--first-samples", nargs="+", default=[])
    parser.add_argument("--full", action="store_true")
    parser.add_argument("--resume", action="store_true")
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--stop-after", choices=STAGES)
    parser.add_argument("--with-player", action="store_true")
    parser.add_argument("--worker", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,70}", args.run_id):
        parser.error("Invalid Run ID")
    if not re.fullmatch(r"[a-f0-9]{64}", args.sha256) or (args.full and args.samples):
        parser.error("Provide a SHA-256 and choose either --samples or --full")
    try:
        selected_stages(args.full, bool(args.samples), args.stop_after, args.with_player)
    except ValueError as error:
        parser.error(str(error))
    args.config = args.config.resolve()
    config = paths(args.config)
    profile = read(HERE / "profiles.json")[args.profile]
    sources, names = preflight(config, profile, args)
    run = inside((config["results"] / args.run_id).resolve(), config["results"])
    if args.plan_only:
        if args.worker:
            parser.error("Plan-only cannot run as a worker")
        inputs = identity(config, profile, args, sources, names)
        plan = execution_plan(inputs, run, config["temp"] / ("omni-accept-" + args.run_id), names,
                              selected_stages(args.full, bool(names), args.stop_after, args.with_player))
        print(json.dumps(plan, ensure_ascii=False, indent=2))
        return 0
    if args.worker:
        task = require_isolated_worker(broker_status(config), args.run_id, os.getpid())
        os.environ["OMNI_ACCEPT_BGO_JOB"] = task["jobName"]
        os.environ["OMNI_ACCEPT_ISOLATION_REQUIRED"] = "1"
        return worker(config, profile, args, sources, names, run)
    env = broker_env(config)
    require_isolated_broker(broker_status(config))
    if not guard_call(config, "--status").get("healthy"):
        raise RuntimeError("MemoryGuard is unavailable")
    if args.preflight:
        print(json.dumps({"status": "Ready", "environment": profile, "run": str(run),
                          "packageSha256": args.sha256, "samples": names}, ensure_ascii=False))
        return 0
    if args.resume:
        if not (run / "report.json").is_file():
            raise RuntimeError("No report exists for this Run ID")
    else:
        run.mkdir()
        freeze_runtime(run, config)
    worker_args = worker_arguments(args)
    if (run / "runtime-manifest.json").is_file():
        worker_args[1] = str(verify_runtime(run))
    spec_path = run / ("spec-" + os.urandom(5).hex() + ".json")
    harness.write(spec_path, acceptance_spec(config, args.run_id, run, worker_args))
    result = subprocess.run(broker_command(config, "run", "--spec", str(spec_path)),
                            env=env, capture_output=True, encoding="utf-8")
    try:
        reply = json.loads(result.stdout)
        task = reply.get("task") or {}
        harness.write(run / "broker-result.json", {
            "exitCode": result.returncode, "error": reply.get("error"),
            "task": {key: task.get(key) for key in
                     ("id", "status", "reason", "submittedAt", "startedAt", "endedAt", "artifactDirectory")},
        })
    except ValueError:
        harness.write(run / "broker-result.json", {"exitCode": result.returncode, "error": "Invalid BGO response"})
    if result.stderr:
        print(result.stderr, file=sys.stderr, end="")
    print("BGO result: " + str(run / "broker-result.json"))
    return result.returncode


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, RuntimeError, KeyError, subprocess.SubprocessError) as error:
        print(f"Acceptance unavailable: {error}", file=sys.stderr)
        sys.exit(2)

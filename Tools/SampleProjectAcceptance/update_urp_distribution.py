"""Update the Core URP bundle or manufacture independent candidates from installed Editors."""

import argparse
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
from uuid import uuid4

import accept
from urp_manufacturing_support import clone_project, host_config

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "Packaging"))
import urp_profile_layers as layers


SOURCE = REPO / "Assets/Omni/Core/VersionedUrp~"
GENERATED_SHADER_FIXTURE = Path("Assets/Developer/Verification/Core/Shaders/FacePlaneNearestVertex")
URP = "com.unity.render-pipelines.universal"
DEPENDENCIES = (URP, "com.unity.render-pipelines.core", URP + "-config", "com.unity.shadergraph")
EDITOR_NAME = re.compile(r"[0-9]{4}\.\d+\.\d+[abfp]\d+")


def write_tree(root, files):
    root.mkdir()
    for relative, data in files.items():
        path = root / relative
        if not path.resolve().is_relative_to(root.resolve()):
            raise ValueError(f"Output path escapes the candidate: {relative}")
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)


def observe_tree(root, *, strict=True):
    if root.is_symlink() or root.is_junction():
        raise ValueError(f"URP bundle root cannot be a link: {root}")
    files = layers.read_tree(root)
    for prefix in layers.LAYERS if strict else ():
        group = root / prefix
        if not group.is_dir():
            continue
        for folder in group.iterdir():
            if not folder.is_dir() or "manifest.json" not in {p.name for p in folder.iterdir() if p.is_file()}:
                raise ValueError(f"Expected a generated URP layer with a manifest: {folder}")
    return files


def records(files):
    return {path: json.loads(data) for path, data in files.items()
            if path.startswith("Compatibility/") and path.endswith(".json")}


def complete_candidate(files):
    layers.validate(files, require_profiles=True)
    inventories = layers.inventories(files)
    profiles = set(inventories["Converter"])
    if len(profiles) != 1:
        raise ValueError("A complete candidate must contain exactly one Unity/URP folder pair")
    profile = next(iter(profiles))
    for prefix, payloads in inventories.items():
        manifest = layers.read_manifest(profile, layers.LAYERS[prefix], payloads[profile])
        if manifest["mode"] != "full":
            raise ValueError(f"Expected complete candidate for {profile}")
    return profile


def replace_candidate(files, candidate, *, replacing=False):
    profile = complete_candidate(candidate)
    if not replacing and profile in layers.inventories(files)["Converter"]:
        raise ValueError(f"Candidate already exists in the distribution: {profile}")
    leading = tuple(f"{prefix}/{profile}/" for prefix in layers.LAYERS)
    old_records = records(files)
    output = {path: data for path, data in files.items() if not path.startswith(leading)
              and not (path in old_records and old_records[path]["profileId"].split("@", 1)[0] == profile)}
    output.update({path: data for path, data in candidate.items()
                   if path.startswith(leading) or path.startswith("Compatibility/")})
    return output


def identities(record):
    result = {}
    for entry in record["dependencies"]:
        name, version, digest = entry["name"], entry["version"], entry["contentSha256"]
        if name not in DEPENDENCIES or name in result or not re.fullmatch(r"[0-9a-f]{64}", digest):
            raise ValueError(f"Invalid package identity in {record['profileId']}: {name}")
        result[name] = version, digest
    if set(result) != set(DEPENDENCIES):
        raise ValueError(f"Missing render dependencies in {record['profileId']}")
    return result


def installed_editors(root):
    if not root.is_dir():
        return {}
    return {folder.name: folder / "Editor/Unity.exe" for folder in sorted(root.iterdir())
            if EDITOR_NAME.fullmatch(folder.name) and (folder / "Editor/Unity.exe").is_file()}


def update_plan(files, editors, rebuild_all=False):
    if rebuild_all:
        if not editors:
            raise ValueError("No Unity Editors were found in the requested Hub folder")
        return {unity: [] for unity in editors}
    catalogue = records(files).values()
    plan = {}
    for profile in layers.missing_parents(files):
        unity = profile.split("-URP", 1)[0]
        if unity not in editors:
            raise ValueError(f"Install Unity {unity} to regenerate {profile}")
        expected = [item for item in catalogue if item["profileId"].split("@", 1)[0] == profile]
        if not expected:
            raise ValueError(f"Missing dependency identities for {profile}")
        plan.setdefault(unity, []).extend(expected)
    return plan


def selected_editor_plan(files, editors, unity):
    if unity not in editors:
        raise ValueError(f"Unity {unity} is not installed under the specified Hub folder")
    return {unity: [record for record in records(files).values() if record["unityVersion"] == unity]}


def candidate_changes(original, output):
    changes = {
        "added": sorted(output.keys() - original.keys()),
        "changed": sorted(path for path in original.keys() & output.keys() if original[path] != output[path]),
        "removed": sorted(original.keys() - output.keys()),
    }
    token = layers.digest(layers.json_bytes([layers.resolved_hash(original), layers.resolved_hash(output)]))
    return {**changes, "planToken": token}


def package_fingerprint(root):
    paths = []
    for path in root.rglob("*"):
        if path.is_symlink() or path.is_junction():
            raise ValueError(f"Package contains a link: {path}")
        if path.is_file():
            paths.append(path.relative_to(root).as_posix())
    result = hashlib.sha256()
    for name in sorted(paths, key=lambda value: ([part.lower() for part in value.split("/")], value)):
        with (root / name).open("rb") as stream:
            result.update(name.encode() + b"\0" + hashlib.file_digest(stream, "sha256").digest())
    return result.hexdigest()


def package_sources(editor, expected, extra_roots):
    builtin = editor.parent / "Data/Resources/PackageManager/BuiltInPackages"
    roots = [builtin, *extra_roots, REPO / "Packages", REPO / "Library/PackageCache"]
    selected = {}
    for name in DEPENDENCIES:
        for root in roots if expected else [builtin]:
            if not root.is_dir():
                continue
            candidates = [root / name, *sorted(root.glob(name + "@*"))]
            if root.name == name or root.name.startswith(name + "@"):
                candidates.insert(0, root)
            for candidate in candidates:
                package = candidate / "package.json"
                if not package.is_file():
                    continue
                info = accept.read(package)
                if info["name"] != name:
                    continue
                if expected and (info["version"] != expected[name][0]
                                 or package_fingerprint(candidate) != expected[name][1]):
                    continue
                selected[name] = candidate
                break
            if name in selected:
                break
        if name not in selected:
            raise ValueError(f"Missing exact package {name} for {editor}; supply its containing folder with -PackageRoot")
    return selected


def shader_metadata(files):
    result = {}
    guids = {}
    prefix = "Shaders/URP/"
    for location, data in files.items():
        if not location.startswith(prefix) or not location.endswith(".meta"):
            continue
        profile, separator, path = location[len(prefix):].partition("/")
        if not separator:
            continue
        layers.profile_key(profile)
        layers.validate_tree([path])
        match = re.search(rb"(?m)^guid:\s*([0-9a-fA-F]{32})\s*$", data)
        if not match:
            raise ValueError(f"No GUID for published shader metadata: {path}")
        guid = match[1].lower()
        if guids.setdefault(path, guid) != guid:
            raise ValueError(f"Conflicting published shader GUIDs: {path}")
        result[path] = data
    return result


def retain_new_metadata(directory, files):
    # Further builds must reuse GUIDs assigned during the first successful manufacture.
    for path, data in shader_metadata(files).items():
        target = directory / path
        if target.exists():
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)


def manufacture(config, run, label, editor, package_paths, metadata, expected):
    accept.memory_ready(config)
    work = run / label
    work.mkdir()
    project = work / "project"
    # This verification-only shader imports generated Radial sidecars before manufacture can create them.
    clone_project(REPO, project, work,
                  extra_excluded=(SOURCE, REPO / "Assets/Radial", REPO / GENERATED_SHADER_FIXTURE),
                  include_package_cache=False)
    Path(str(project / GENERATED_SHADER_FIXTURE) + ".meta").unlink(missing_ok=True)
    project_version = project / "ProjectSettings/ProjectVersion.txt"
    unity = editor.parent.parent.name
    if not EDITOR_NAME.fullmatch(unity):
        raise ValueError(f"Cannot identify Unity from {editor}")
    project_version.write_text(f"m_EditorVersion: {unity}\n", encoding="utf-8")
    manifest_path = project / "Packages/manifest.json"
    manifest = accept.read(manifest_path)
    for name, package in package_paths.items():
        destination = project / "Packages" / name
        if destination.exists():
            # Keep the cloned embedded copy out of the Unity project before installing the selected one.
            destination.rename(work / (name + ".previous"))
        shutil.copytree(accept.filesystem_path(package), accept.filesystem_path(destination))
        manifest["dependencies"][name] = accept.read(package / "package.json")["version"]
    manifest_path.write_bytes(layers.json_bytes(manifest))
    (project / "Packages/packages-lock.json").unlink(missing_ok=True)
    candidate = work / "candidate"
    accept.memory_ready(config)
    process = accept.harness.unity(run, label, project, "manufacture",
        "RepresentativeAcceptance.ManufactureLocalProfile",
        ("-acceptanceLocalProfile", "-omniUrpCandidateOutput", str(candidate),
         "-omniUrpCandidateForDistribution", "-omniUrpPublishedShaderMetadata", str(metadata)),
        temp_root=work / "temp", editor=editor)
    result = run / "results" / label
    log = Path(process["log"]).read_text(encoding="utf-8", errors="replace")
    failed = (process["exitCode"] != 0 or process["lastTundraSuccess"] <= process["lastCompileError"]
              or bool(re.search(r"^\s*Shader error\b", log, re.IGNORECASE | re.MULTILINE)))
    accept.check_process_isolation(result / "manufacture-isolation.json",
                                   result / "manufacture-isolation-error.txt", process, failed)
    if failed or accept.read(result / "manufacture.json").get("passed") is not True:
        raise RuntimeError(f"Unity candidate generation failed: {process['log']}")
    if not re.search(r"^Initialize engine version: " + re.escape(unity) + r" \(", log, re.MULTILINE):
        raise RuntimeError(f"Candidate ran with a different Unity Editor: {process['log']}")
    files = layers.read_tree(candidate)
    profile = complete_candidate(files)
    observed = records(files)[f"Compatibility/{profile}.json"]
    if observed["unityVersion"] != unity or (expected and identities(observed) != expected):
        raise ValueError(f"Candidate dependencies do not match the generation request: {profile}")
    return files


def combine_environment_candidates(primary, alternate, identity):
    first = complete_candidate(primary)
    second = complete_candidate(alternate)
    if first != second or identity.split("@", 1)[0] != first:
        raise ValueError(f"Candidate profile identity differs: {identity}")
    path = f"Compatibility/{first}.json"
    record = records(alternate)[path]
    main = next(iter(records(primary).values()))
    for key in ("converterResolvedHash", "shadersResolvedHash", "injectionSha256",
                "runtimeContract", "controllerInterfaceVersion"):
        if main[key] != record[key]:
            raise ValueError(f"Dependency variants need distinct payloads for {identity}: {key}")
    record["profileId"] = identity
    return {**primary, f"Compatibility/{identity}.json": layers.json_bytes(record)}


def run_worker(config, run, job, lease):
    metadata = run / "metadata"
    snapshot = layers.read_tree(run / "input")
    write_tree(metadata, shader_metadata(snapshot))
    results = []
    editors = job["editors"]
    for unity, requested in job["editorsToGenerate"].items():
        editor = Path(editors[unity])
        roots = [Path(path) for path in job["packageRoots"]]
        variants = {}
        try:
            environments = sorted(requested, key=lambda record: record["profileId"]) if requested else [None]
            for number, record in enumerate(environments, start=1):
                lease.check()
                accept.memory_ready(config)
                expected = identities(record) if record else None
                package_paths = package_sources(editor, expected, roots)
                generated = manufacture(config, run, f"{unity}-{number}", editor, package_paths, metadata, expected)
                lease.check()
                profile = complete_candidate(generated)
                identity = record["profileId"] if record else profile
                if profile != identity.split("@", 1)[0]:
                    raise ValueError(f"Unexpected generated profile: {profile}; expected {identity}")
                retain_new_metadata(metadata, generated)
                variants.setdefault(profile, []).append((identity, generated))
            prepared = {}
            for profile, versions in variants.items():
                main = next((files for identity, files in versions if identity == profile), None)
                if main is None:
                    main = {key: data for key, data in versions[0][1].items() if not key.startswith("Compatibility/")}
                    first_id, first_files = versions[0]
                    alias = records(first_files)[f"Compatibility/{profile}.json"]
                    alias["profileId"] = first_id
                    main[f"Compatibility/{first_id}.json"] = layers.json_bytes(alias)
                for identity, version in versions:
                    if identity != profile:
                        main = combine_environment_candidates(main, version, identity)
                prepared[profile] = main
            for profile, files in prepared.items():
                write_tree(run / profile, files)
            results.append({"unity": unity, "status": "Passed", "profiles": list(prepared)})
        except (OSError, ValueError, RuntimeError, KeyError, subprocess.SubprocessError) as error:
            results.append({"unity": unity, "status": "Failed", "reason": str(error)})
            print(f"{unity}: {error}", file=sys.stderr)
    (run / "generation.json").write_bytes(layers.json_bytes(results))
    return int(any(entry["status"] != "Passed" for entry in results))


def broker_config(run):
    config = host_config()
    config["temp"] = run
    config["corpus"] = REPO
    return config


def launch_manufacturing(run, files, requested, editors, package_roots):
    write_tree(run / "input", files)
    job = {"editors": {version: str(path) for version, path in editors.items()},
           "editorsToGenerate": requested, "packageRoots": [str(path) for path in package_roots]}
    (run / "request.json").write_bytes(layers.json_bytes(job))
    config = broker_config(run)
    accept.require_isolated_broker(accept.broker_status(config))
    arguments = ["-B", str(Path(__file__).resolve()), "--worker", str(run)]
    spec = accept.acceptance_spec(config, run.name, run, arguments)
    spec["resources"] = list({(item["id"], item["mode"]): item for item in spec["resources"]}.values())
    spec_path = run / "broker-spec.json"
    spec_path.write_bytes(layers.json_bytes(spec))
    process = subprocess.run(accept.broker_command(config, "run", "--spec", str(spec_path)),
                             env=accept.broker_env(config), capture_output=True, encoding="utf-8")
    code, receipt = accept.broker_result(process.returncode, process.stdout)
    (run / "broker-result.json").write_bytes(layers.json_bytes(receipt))
    if not (run / "generation.json").is_file():
        raise RuntimeError(f"Unity generation did not finish; see {run}")
    return code != 0


@contextmanager
def update_lock(path):
    fd = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
    os.close(fd)
    try:
        yield
    finally:
        path.unlink()


def publish(source, original, candidate, run, output):
    layers.validate(output, require_profiles=True)
    if output == original:
        return
    write_tree(candidate, output)
    if observe_tree(candidate) != output:
        raise RuntimeError("URP candidate changed during staging")
    if observe_tree(source) != original:
        raise RuntimeError("URP distribution changed during the update; reopen the current folders and try again")
    previous = run / "previous"
    had_source = source.exists()
    if had_source:
        source.rename(previous)
    try:
        rename_into_vacated_path(candidate, source)
    except BaseException as error:
        if had_source:
            try:
                rename_into_vacated_path(previous, source)
            except OSError as restore_error:
                raise RuntimeError(f"URP publication failed ({error}); the original bundle is at {previous}, "
                                   f"and Windows prevented restoring it to {source}") from restore_error
        raise


def rename_into_vacated_path(source, target):
    # Windows may briefly deny reuse of the directory name just moved to the backup.
    for delay in (0.02, 0.1, 0.3, None):
        try:
            return source.rename(target)
        except OSError as error:
            if (delay is None or getattr(error, "winerror", None) not in (5, 32)
                    or not source.is_dir() or target.exists()):
                raise
            time.sleep(delay)


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--editor-root", type=Path, default=Path(r"C:\Program Files\Unity\Hub\Editor"))
    parser.add_argument("--package-root", type=Path, action="append", default=[])
    parser.add_argument("--candidate", type=Path, action="append", default=[])
    parser.add_argument("--plan-only", action="store_true")
    parser.add_argument("--rebuild-all", action="store_true")
    parser.add_argument("--unity", help="Build only this installed Unity Editor")
    parser.add_argument("--replace", action="store_true", help="Replace an existing complete profile")
    parser.add_argument("--require-plan", help="Require the same source and output as the confirmed plan")
    parser.add_argument("--worker", type=Path)
    args = parser.parse_args()
    if args.worker:
        run = args.worker.resolve()
        config = broker_config(run)
        task = accept.require_isolated_worker(accept.broker_status(config), run.name, os.getpid())
        os.environ.update(OMNI_ACCEPT_BGO_JOB=task["jobName"], OMNI_ACCEPT_ISOLATION_REQUIRED="1",
                          UNITY_MCP_DISABLE_BATCH="1", DOTNET_PROCESSOR_COUNT="2")
        with accept.activity(config) as lease:
            return run_worker(config, run, accept.read(run / "request.json"), lease)
    if args.rebuild_all and args.candidate:
        parser.error("--rebuild-all examines installed Editors; apply complete candidates through normal update")
    if args.unity and not args.rebuild_all:
        parser.error("--unity requires --rebuild-all")
    if args.replace and not args.candidate:
        parser.error("--replace requires a complete --candidate")

    editors = installed_editors(args.editor_root.resolve())
    package_roots = [path.resolve(strict=True) for path in args.package_root]
    # Standard sample copies provide the exact alternate URP Config for the corresponding Editor.
    corpus = REPO.parent / "SampleProjects/source"
    if corpus.is_dir():
        package_roots.extend(sorted(corpus.glob("*/base/Packages")))
    original = observe_tree(SOURCE, strict=not args.rebuild_all)
    files = original
    for path in args.candidate:
        candidate = observe_tree(path.resolve(strict=True))
        if args.replace:
            profile = complete_candidate(candidate)
            retained = {record["profileId"] for record in records(files).values()
                        if record["profileId"].split("@", 1)[0] == profile}
            replacement = {record["profileId"] for record in records(candidate).values()}
            if retained - replacement:
                raise ValueError(f"Candidate omits existing environments: {sorted(retained - replacement)}")
        files = replace_candidate(files, candidate, replacing=args.replace)
    requested = (selected_editor_plan(files, editors, args.unity) if args.unity
                 else update_plan(files, editors, args.rebuild_all))
    baseline = {} if args.rebuild_all else layers.bases_for(layers.inventories(files)["Converter"])
    if not args.rebuild_all and not baseline:
        parser.error("No profile folders remain; use -RebuildAll to manufacture fresh candidates")
    output = None if requested else layers.build_layers(files)
    changes = {}
    if output is not None:
        layers.validate(output, require_profiles=True)
        changes = candidate_changes(original, output)
    if args.require_plan and changes.get("planToken") != args.require_plan:
        raise ValueError("URP distribution or candidate changed after preview. Preview the changes again.")
    print(json.dumps({"baselines": baseline, "manufacture": list(requested), **changes},
                     ensure_ascii=False), flush=True)
    if args.plan_only:
        return 0
    run = REPO / "TestResults/UrpDistribution" / uuid4().hex
    run.mkdir(parents=True)
    with update_lock(run.parent / "update.lock"):
        if observe_tree(SOURCE, strict=not args.rebuild_all) != original:
            raise RuntimeError("URP distribution changed before the update started")
        if requested:
            failed = launch_manufacturing(run, files, requested, editors, package_roots)
            print(f"Generation receipts: {run}", flush=True)
            if args.rebuild_all:
                if args.unity and not failed:
                    for entry in json.loads((run / "generation.json").read_text(encoding="utf-8")):
                        for profile in entry["profiles"]:
                            print(f"Generated candidate: {run / profile}", flush=True)
                return int(failed)
            if failed:
                return 1
            for profile in layers.missing_parents(files):
                files = replace_candidate(files, observe_tree(run / profile), replacing=True)
            output = layers.build_layers(files)
        publish(SOURCE, original, run / "candidate", run, output)
    print(f"URP distribution verified. Work directory: {run}")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, RuntimeError, KeyError, subprocess.SubprocessError) as error:
        print(f"URP distribution update failed: {error}", file=sys.stderr)
        raise SystemExit(2) from error

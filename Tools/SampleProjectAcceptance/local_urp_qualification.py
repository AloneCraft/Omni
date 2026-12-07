"""Qualify the development project's exact local URP payload on an isolated desktop."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from uuid import uuid4

import accept
import qualify_record
import verdict
from urp_manufacturing_support import CANDIDATES, HOST_SETTINGS, clone_project, host_config, write_json


INJECTION = Path("Assets/Omni/Core/Runtime/Sharders")
URP = "com.unity.render-pipelines.universal"
LAYER_KEYS = ("converter", "shaders")


def publish_record(path, baseline, profile, record):
    observed = path.read_bytes() if path.exists() else None
    if observed != baseline:
        raise ValueError(f"The local candidate changed during qualification: {path}")
    write_json(path, {**profile, "verification": [*(profile.get("verification") or []), record]})


def dependencies(profile):
    return {item["name"]: (item["version"], item["contentSha256"]) for item in profile["dependencies"]}


def matches(profile, request):
    keys = ("unityVersion", "runtimeContract", "controllerInterfaceVersion", "injectionSha256")
    return all(profile[key] == request[key] for key in keys) and dependencies(profile) == dependencies(request)


def profile_path(root, profile_id):
    if not re.fullmatch(r"[0-9]{4}\.[0-9]+\.[0-9]+[abfp][0-9]+-URP[0-9A-Za-z.+-]+(?:@[0-9a-f]{64})?", profile_id):
        raise ValueError(f"Invalid local profile ID: {profile_id}")
    return root / "Compatibility" / (profile_id + ".json")


def check_catalogue(root, request):
    expected = {item["path"]: item["hash"] for item in request["catalogue"]}
    observed = {path.name: accept.harness.sha(path) for path in (root / "Compatibility").glob("*.json")}
    if observed != expected:
        raise ValueError("The local profile catalogue changed. Run the Unity menu again.")


def layer_directory(root, profile, kind):
    prefix = Path("Converter") if kind == "converter" else Path("Shaders/URP")
    relative = prefix / profile["profileId"] / "manifest.json"
    if profile[kind + "Manifest"] != relative.as_posix():
        raise ValueError(f"Unexpected local {kind} manifest path")
    return root / relative.parent


def check_payload(root, profile):
    for kind in LAYER_KEYS:
        layer = layer_directory(root, profile, kind)
        manifest = accept.read(layer / "manifest.json")
        if (manifest["mode"] != "full" or manifest["profileId"] != profile["profileId"]
                or manifest["kind"] != kind or manifest["parent"] or manifest["deletes"]):
            raise ValueError(f"Expected a complete local {kind} manifest")
        digest = hashlib.sha256()
        for entry in sorted(manifest["overrides"], key=lambda entry: entry["path"]):
            relative = entry["path"]
            path = accept.inside((layer / relative).resolve(), layer.resolve())
            content = accept.harness.sha(accept.filesystem_path(path))
            if content != entry["hash"]:
                raise ValueError(f"Local candidate file changed: {path}")
            digest.update(relative.encode() + b"\0" + bytes.fromhex(content))
        if digest.hexdigest() != manifest["resolvedHash"] or manifest["resolvedHash"] != profile[kind + "ResolvedHash"]:
            raise ValueError(f"Local candidate manifest changed: {layer}")


def unique_profile(root, profile, run_id):
    """Keep earlier Unity/dependency combinations addressable in the local store."""
    suffix = hashlib.sha256((run_id + profile["injectionSha256"]).encode()).hexdigest()
    staged = {**profile, "profileId": profile["profileId"] + "@" + suffix}
    for kind in LAYER_KEYS:
        before = layer_directory(root, profile, kind)
        after = before.with_name(staged["profileId"])
        before.rename(after)
        manifest = accept.read(after / "manifest.json")
        write_json(after / "manifest.json", {**manifest, "profileId": staged["profileId"]})
        staged[kind + "Manifest"] = (after.relative_to(root) / "manifest.json").as_posix()
    profile_path(root, profile["profileId"]).unlink()
    write_json(profile_path(root, staged["profileId"]), staged)
    return staged


def stage(config, run, project, output, request, step, method, extra=()):
    accept.memory_ready(config)
    result = accept.harness.unity(run, "local", project, step, "RepresentativeAcceptance." + method,
                                  ("-acceptanceLocalProfile", *extra), temp_root=project.parent / "temp",
                                  editor=Path(request["editor"]))
    log = Path(result["log"]).read_text(encoding="utf-8", errors="replace")
    failed = (result["exitCode"] != 0 or result["lastCompileError"] >= 0
              or bool(re.search(r"^\s*Shader error\b", log, re.IGNORECASE | re.MULTILINE)))
    accept.check_process_isolation(output / f"{step}-isolation.json",
                                   output / f"{step}-isolation-error.txt", result, failed)
    if failed:
        raise QualificationFailed(f"{step} failed; see {result['log']}")
    signature = f"Initialize engine version: {request['unityVersion']} ({request['unityRevision']})"
    if signature not in log.splitlines():
        raise QualificationFailed(f"{step} ran with a different Unity Editor; see {result['log']}")
    report = accept.read(output / f"{step}.json")
    expected = dependencies(request)
    if (report.get("passed") is not True or report.get("errors") != []
            or report.get("unity") != request["unityVersion"] or report.get("urp") != expected[URP][0]
            or report.get("graphicsApi") != "Direct3D12" or not report.get("gpu")):
        raise QualificationFailed(f"{step} did not produce a clean observation in the nominated environment")
    observed = [*report["resolvedRenderDependencies"],
                {"name": URP, "version": report["urp"], "path": report["urpPath"]}]
    accept.verify_render_dependencies({name: {"version": version, "sha256": digest}
                                       for name, (version, digest) in expected.items()}, observed)
    return report


class QualificationFailed(RuntimeError):
    """A representative stage ran and failed."""


def qualify(config, run, request, lease):
    source = accept.harness.REPO
    project = config["temp"] / ("omni-accept-" + run.name) / "project"
    local = source / CANDIDATES
    staged = project / CANDIDATES
    output = run / "results/local"
    output.mkdir(parents=True)
    if project.exists():
        raise ValueError(f"Isolated project already exists: {project}")
    check_catalogue(local, request)
    clone_project(source, project, run)
    if accept.digest_tree(project / INJECTION) != request["injectionSha256"]:
        raise ValueError("Omni runtime inputs changed while copying the project")

    profile_id = request.get("existingProfile")
    baseline = None
    if profile_id:
        original = profile_path(local, profile_id)
        baseline = original.read_bytes()
        profile = json.loads(baseline)
        if not matches(profile, request):
            raise ValueError("The selected profile no longer matches the current environment")
        for kind in LAYER_KEYS:
            shutil.copytree(accept.filesystem_path(layer_directory(local, profile, kind)),
                            accept.filesystem_path(layer_directory(staged, profile, kind)))
        write_json(profile_path(staged, profile_id), profile)
    else:
        lease.check()
        stage(config, run, project, output, request, "manufacture", "ManufactureLocalProfile",
              ("-omniUrpCandidateOutput", str(staged)))
        profile_id = request["unityVersion"] + "-URP" + dependencies(request)[URP][0]
        profile = accept.read(profile_path(staged, profile_id))
        if not matches(profile, request):
            raise ValueError("The manufactured profile does not match the requesting Editor")
        profile = unique_profile(staged, profile, run.name)
        profile_id = profile["profileId"]
    check_payload(staged, profile)

    arguments = ("-acceptanceConverterProfile", profile_id)
    graphics = set()
    for step, method in (("prepare-converter", "PrepareConverter"), ("environment", "EnvironmentProbe"),
                         ("shaders", "Shaders"), ("render", "Render")):
        lease.check()
        report = stage(config, run, project, output, request, step, method,
                       arguments + (("-acceptanceQualification",) if step == "prepare-converter" else ()))
        accept.verify_converter_deployment(profile_id, report)
        graphics.add((report["graphicsApi"], report["gpu"]))
    try:
        verdict.verify_representative_images(output)
    except (OSError, ValueError) as error:
        raise QualificationFailed(f"Representative render proof failed: {error}") from error
    if len(graphics) != 1:
        raise QualificationFailed("Representative stages used different graphics devices")
    api, gpu = graphics.pop()
    lease.check()
    check_payload(staged, profile)
    if accept.digest_tree(project / INJECTION) != profile["injectionSha256"]:
        raise ValueError("The isolated runtime inputs changed during qualification")
    if accept.digest_tree(source / INJECTION) != profile["injectionSha256"]:
        raise ValueError("The open project's runtime inputs changed during qualification")

    record = qualify_record.rendered_record(profile, request["unityRevision"], run.name, api, gpu)
    write_json(run / "verification.json", record)
    check_catalogue(local, request)
    if baseline is None:
        for kind in LAYER_KEYS:
            shutil.copytree(accept.filesystem_path(layer_directory(staged, profile, kind)),
                            accept.filesystem_path(layer_directory(local, profile, kind)))
    check_payload(local, profile)
    lease.check()
    publish_record(profile_path(local, profile_id), baseline, profile, record)
    write_json(run / "result.json", {"status": "Passed", "profile": profile_id})
    return 0


def run_qualification(run, worker):
    config = host_config()
    try:
        status = accept.broker_status(config)
    except subprocess.CalledProcessError as error:
        try:
            reason = json.loads(error.output).get("error")
        except (TypeError, ValueError):
            reason = None
        raise RuntimeError(f"共有 BackgroundOps を利用できません。{reason or error}") from error
    accept.require_isolated_broker(status)
    if worker:
        task = accept.require_isolated_worker(status, run.name, os.getpid())
        os.environ.update(OMNI_ACCEPT_BGO_JOB=task["jobName"], OMNI_ACCEPT_ISOLATION_REQUIRED="1",
                          UNITY_MCP_DISABLE_BATCH="1", DOTNET_PROCESSOR_COUNT="2")
        with accept.activity(config) as lease:
            return qualify(config, run, accept.read(run / "request.json"), lease)

    arguments = ["-B", str(Path(__file__).resolve()), "--run", str(run), "--worker"]
    config["corpus"] = accept.harness.REPO
    spec = accept.acceptance_spec(config, run.name, run, arguments)
    # The worker publishes one local compatibility record to the checkout after all checks succeed.
    spec["resources"] = [resource for resource in spec["resources"]
                         if not resource["id"].startswith("workspace:")]
    spec["resources"].append({"id": "workspace:" + str(accept.harness.REPO), "mode": "X"})
    path = run / "broker-spec.json"
    write_json(path, spec)
    result = subprocess.run(accept.broker_command(config, "run", "--spec", str(path)),
                            env=accept.broker_env(config), capture_output=True, encoding="utf-8")
    code, record = accept.broker_result(result.returncode, result.stdout)
    write_json(run / "broker-result.json", {**record, "stderr": result.stderr})
    if code != 0 and not (run / "result.json").exists():
        raise RuntimeError(record.get("error") or record.get("task", {}).get("reason") or "Isolated worker did not finish")
    if not (run / "result.json").exists():
        raise RuntimeError("The isolated worker returned without a qualification result")
    return code


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run", type=Path, required=True)
    parser.add_argument("--worker", action="store_true")
    options = parser.parse_args()
    results_root = accept.harness.REPO / "TestResults/LocalUrpQualification"
    run = options.run.resolve()
    if run.parent != results_root.resolve() or not (run / "request.json").is_file():
        parser.error("Expected a request created by the Unity development menu")
    try:
        return run_qualification(run, options.worker)
    except (OSError, ValueError, RuntimeError, KeyError, subprocess.SubprocessError) as error:
        failed = isinstance(error, QualificationFailed)
        write_json(run / "result.json", {"status": "Failed" if failed else "Unavailable", "reason": str(error)})
        print(str(error), file=sys.stderr)
        return 1 if failed else 2


if __name__ == "__main__":
    sys.exit(main())

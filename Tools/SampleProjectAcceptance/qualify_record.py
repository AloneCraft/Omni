"""Draft a profile's rendering record from one completed provisional GPU qualification Run."""
import argparse
import json
from pathlib import Path
import tarfile

import accept
import verdict


def rendered_record(descriptor, revision, run_id, api, gpu):
    """Bind the representative rendering result to the exact converter and shader payload."""
    record = {key: descriptor[key] for key in ("unityVersion", "dependencies", "converterResolvedHash",
                                               "shadersResolvedHash", "runtimeContract", "injectionSha256",
                                               "controllerInterfaceVersion")}
    record.update(unityRevision=revision, status="rendered", runId=run_id,
                  testedCases=["representative shader and material lifecycle", "near and 100m standard comparison",
                               "1e21 projection", "visible subject, shadow and fog controls"],
                  untestedCases=["formal sample corpus", "Windows D3D12 Player", "Manager OS input"],
                  graphicsApi=api, gpu=gpu)
    return record


def draft(run):
    run = run.resolve()
    report_path = run / "report.json"
    if not report_path.is_file():
        raise ValueError(f"Qualification Run has no report yet: {run}")
    report = accept.read(report_path)
    inputs, stages = report["inputs"], report["stages"]
    if inputs.get("runPurpose") != "qualify-converter" or inputs.get("full") is not False:
        raise ValueError("A separate provisional converter qualification Run is required")
    frozen = accept.verify_runtime(run)
    profile = inputs["environment"]
    definitions = accept.read(frozen.parent / "profiles.json")
    selected = accept.select_profile(definitions, inputs["profile"], profile["environment"])
    if profile.get("replaceLegacyUrpConfig") is True and selected.get("replaceLegacyUrpConfig") is not True:
        selected = accept.standard_urp_profile(selected)
    if profile != selected:
        raise ValueError("The recorded environment differs from the frozen profile definition")
    name = profile["representative"]
    expected = profile["converterProfile"]
    package = run / "Omni.tgz"
    if accept.harness.sha(package) != inputs["packageSha256"]:
        raise ValueError("The qualification Core differs from the frozen candidate")
    with tarfile.open(package, "r:gz") as archive:
        accept.require_candidate_converter_profile(archive, profile, require_rendered=False)
        member = f"package/VersionedUrp~/Compatibility/{expected}.json"
        descriptor = json.load(archive.extractfile(member))
    expected_dependencies = {key: (value["version"], value["sha256"])
                             for key, value in profile["renderDependencies"].items()}
    declared_dependencies = {item["name"]: (item["version"], item["contentSha256"])
                             for item in descriptor["dependencies"]}
    declared_urp = "com.unity.render-pipelines.universal"
    if declared_dependencies != {**expected_dependencies, declared_urp: (profile["urp"], inputs["urpSha256"])}:
        raise ValueError("Candidate dependencies differ from the pinned qualification environment")
    if any(stages[stage]["status"] != "NotRun" for stage in ("samples", "player")):
        raise ValueError("A qualification Run must only contain representative stages")

    observed_hardware = set()
    for stage in ("environment", "shaders", "render"):
        result = stages[stage]
        if result["status"] != "Passed":
            raise ValueError(f"The qualification {stage} stage did not pass")
        proof = accept.inside(Path(result["evidence"]).resolve(), run)
        if accept.digest_tree(proof) != result["sha256"]:
            raise ValueError(f"The qualification {stage} evidence changed")
        evidence = proof / "results" / name
        observed = accept.read(evidence / (stage + ".json"))
        if (observed.get("passed") is not True or observed.get("errors") != []
                or (observed.get("unity"), observed.get("urp")) != (profile["unity"], profile["urp"])):
            raise ValueError(f"Unexpected observed environment in {stage}")
        accept.verify_converter_deployment(expected, observed)
        process = accept.read(evidence / (stage + ".process.json"))
        revision = f"Initialize engine version: {profile['unity']} ({profile['revision']})"
        log = (evidence / (stage + ".log")).read_text(encoding="utf-8", errors="replace")
        if process.get("exitCode") != 0 or process.get("compileErrors") != [] or revision not in log.splitlines():
            raise ValueError(f"Unexpected Editor revision, exit status or compiler output in {stage}")
        packages = accept.read(evidence / "render-dependency-identity.json")
        if {key: (item["version"], item["sha256"]) for key, item in packages.items()} != expected_dependencies:
            raise ValueError(f"Resolved rendering dependencies differ in {stage}")
        if stage == "environment" and accept.read(evidence / "environment-identity.json")["urpSha256"] != inputs["urpSha256"]:
            raise ValueError("The resolved URP fingerprint differs from the qualification input")
        observed_hardware.add((observed["graphicsApi"], observed["gpu"]))
        if stage == "render":
            verdict.verify_representative_images(evidence)

    if len(observed_hardware) != 1:
        raise ValueError("The representative stages used different graphics environments")
    (api, gpu), = observed_hardware
    if api != "Direct3D12" or not isinstance(gpu, str) or not gpu.strip():
        raise ValueError("Converter qualification requires the observed Direct3D12 graphics device")
    record = rendered_record(descriptor, profile["revision"], run.name, api, gpu)
    return {"profileId": expected, "qualificationPackageSha256": inputs["packageSha256"], "verification": record}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("output", type=Path)
    options = parser.parse_args()
    try:
        result = draft(options.run)
    except (OSError, ValueError, RuntimeError, KeyError) as error:
        parser.exit(2, f"Qualification record unavailable: {error}\n")
    with options.output.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, ensure_ascii=False, indent=2)
        stream.write("\n")

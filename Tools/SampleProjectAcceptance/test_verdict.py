"""Control tests for the release verdict and the candidate receipt (synthetic evidence, no Unity)."""
import io
import json
from pathlib import Path
import struct
import tarfile
import tempfile
import unittest
from unittest import mock
import zlib

import accept
import provenance
import sample_visual
import verdict

SAMPLES = ["base", "grass"]
RELEASE_ENVIRONMENT = accept.read(accept.HERE / "profiles.json")["OmniRelease"]
PLAYER_ENVIRONMENT = {"platform": "WindowsPlayer", "architecture": "X64", "scriptingBackend": "Mono",
                      "graphicsApi": "Direct3D12", "unity": "6000.6.8f1"}


def write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data), encoding="utf-8")


def archive(path, revision="abc", attestations=(("package/.attestation.p7m", b"test attestation"),)):
    body = json.dumps({"name": "com.alonecraft.omni", "version": "0.1.0",
                       "repository": {"revision": revision}}).encode()
    with tarfile.open(path, "w:gz") as tar:
        for name, content in (("package/package.json", body), *attestations):
            info = tarfile.TarInfo(name)
            info.size = len(content)
            tar.addfile(info, io.BytesIO(content))


def write_player(folder, scenes, step="build", radial=None):
    write(folder / (step + ".json"), {"scenes": scenes, "result": "Succeeded", "errors": 0,
                                      "radialPreparation": radial, "target": "StandaloneWindows64",
                                      "unity": PLAYER_ENVIRONMENT["unity"]})
    write(folder / (step + ".process.json"), {"exitCode": 0, "compileErrors": []})
    output = folder / (step + "-player")
    write(output / "process.json", {"exitCode": 0})
    write(output / "completed.json", {"sceneCount": len(scenes), "failedScenes": 0,
                                      "environment": PLAYER_ENVIRONMENT})
    for index, scene in enumerate(scenes):
        write(output / f"scene-{index}.camera.json", {"scene": scene, "camera": "Main Camera"})
        (output / f"scene-{index}.errors.txt").write_bytes(b"")
        (output / f"scene-{index}.png").write_bytes(b"synthetic capture receipt")
    check = "player-check.json" if step == "build" else "standard-player-check.json"
    write(folder / check, {"outcome": "Passed", "expectedWithoutCamera": []})
    if radial is not None:
        write_grass_controls(output, scenes[0], radial)


def write_grass_controls(output, scene, radial):
    write(output / "scene-0.camera.json", {"scene": scene, "camera": "Main Camera"})
    for view, position in (("grass", [1, 2, 3]), ("grass-near", [1, 0.8, 3])):
        prefix = f"scene-0.{view}-"
        write(output / (prefix + "controls.json"), {
            "scene": scene, "camera": "Main Camera", "captureState": position,
            "radialCamera": radial, "restored": True, "captured": True,
            "readyDraws": 4, "depthWidth": 1280, "generatedBindings": 4 if radial else 0,
        })
        for phase, value in (("on", 200), ("repeat", 200), ("shadow-off", 100),
                             ("grass-off", 0), ("return", 200)):
            write_pixel_png(output / (prefix + phase + ".png"), value)


def write_pixel_png(path, value, size=1):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    row = b"\0" + bytes((value,)) * (size * 3)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(row * size)) + chunk(b"IEND", b""))


class Fixture:
    def __init__(self, root):
        self.root = Path(root)
        self.results = self.root / "results"
        self.archive = self.root / "Omni.tgz"
        archive(self.archive)
        self.sha = provenance.sha(self.archive)
        self.catalog = self.root / "samples.json"
        write(self.catalog, {"samples": [{"name": n, "role": "convert"} for n in SAMPLES]
                             + [{"name": "hdrp", "role": "exclude"}]})
        self.receipt = self.root / "receipt.json"
        self.manifest = self.root / "Omni-0.1.0.package-manifest.json"
        write(self.manifest, {"signed": True, "packageSha256": self.sha, "packageBytes": self.archive.stat().st_size,
                              "productVersion": "0.1.0", "unityVersion": "6000.6.8f1"})
        write(self.receipt, {"packageSha256": self.sha, "signed": True, "sourceClean": True,
                             "packageRevision": "abc", "commit": "abc", "version": "0.1.0",
                             "unityVersion": "6000.6.8f1", "manifestSha256": verdict.sha_file(self.manifest)})
        self.inventory = self.root / "scope-inventory.json"
        write(self.inventory, {"samples": [
            {"name": n, "scenes": [
                {"path": f"Assets/{n}.unity", "staticHarnessSceneSelected": True},
                {"path": f"Assets/{n}-review.unity", "staticHarnessSceneSelected": True,
                 "pipelineScope": "HistoricalPipelineExclusionRequiresReview"},
                {"path": f"Assets/{n}-excluded.unity", "staticHarnessSceneSelected": False}
            ] + ([{"path": sample_visual.SHIP_SETUP_SCENE, "staticHarnessSceneSelected": True}]
                 if n == "base" else [])} for n in SAMPLES
        ]})
        self.run = self.make_run("formal")
        evidence = self.root / "manual.txt"
        evidence.write_text("ok", encoding="utf-8")
        manual = {key: {"evidence": str(evidence), "sha256": verdict.sha_file(evidence),
                        "recordedBy": "user", "recordedAt": "2026-11-07"} for key in verdict.MANUAL}
        feature_proof = self.root / "features.json"
        features = {}
        for name in ("Terrain", "SpeedTree", "Grass"):
            measurement = self.root / f"{name}-measurement.json"
            write(measurement, {"syntheticMeasurement": name})
            features[name] = {"status": "Passed", "artifacts": [
                {"path": measurement.name, "sha256": verdict.sha_file(measurement)}]}
        write(feature_proof, {"candidateSha256": self.sha, "features": features})
        manual["R7"] = {**manual["R7"], "evidence": str(feature_proof),
                        "sha256": verdict.sha_file(feature_proof)}
        self.scope = {"receipt": str(self.receipt), "archive": str(self.archive),
                      "exportManifest": str(self.manifest), "formalRun": str(self.run),
                      "sceneInventory": {"path": str(self.inventory), "sha256": verdict.sha_file(self.inventory)},
                      "runs": [], "classifiedFailures": [], "manual": manual}

    def make_run(self, name, attempts=()):
        run = self.results / name
        run.mkdir(parents=True)
        (run / "Omni.tgz").write_bytes(self.archive.read_bytes())
        stages = {}
        deployment = {"isolatedConverter": True, "converterDeploymentCommitted": True, "activeConverterMvid": "1" * 32,
                      "activeConverterProfile": RELEASE_ENVIRONMENT["converterProfile"]}
        for stage in accept.STAGES:
            proof = run / (stage + "-1")
            if stage == "environment":
                folder = proof / "results" / RELEASE_ENVIRONMENT["representative"]
                write(folder / "environment-identity.json", {"urpSha256": RELEASE_ENVIRONMENT["urpContentSha256"]})
                write(folder / "render-dependency-identity.json", RELEASE_ENVIRONMENT["renderDependencies"])
                write(folder / "environment.process.json", {"exitCode": 0, "compileErrors": [], "lastCompileError": -1})
                write(folder / "environment.json", {"unity": RELEASE_ENVIRONMENT["unity"], "urp": RELEASE_ENVIRONMENT["urp"],
                      **deployment,
                      "passed": True, "errors": [], "selectedUrpRule": RELEASE_ENVIRONMENT["urpRule"], "selectedUrpMatch": "InRange"})
                (folder / "environment.log").write_text(
                    f"Initialize engine version: {RELEASE_ENVIRONMENT['unity']} ({RELEASE_ENVIRONMENT['revision']})\n",
                    encoding="utf-8")
            elif stage == "samples":
                for sample in SAMPLES:
                    folder = proof / "results" / sample
                    for step in verdict.EDITOR_SCENE_STEPS:
                        scene = {"exclusion": "", "exception": "", "missingScripts": 0, "shaderErrors": [],
                                 "materials": ["Assets/Original.mat|Original|Assets/Original.shader"],
                                 "materialBindings": ["renderer|original"]}
                        write(folder / (step + ".process.json"),
                              {"exitCode": 0, "compileErrors": [], "lastCompileError": -1})
                        observed = deployment if step not in ("baseline", "installed") else {}
                        write(folder / (step + ".json"), {"step": step, "errors": [], **observed, "scenes": [
                            {**scene, "path": f"Assets/{sample}.unity"},
                            {**scene, "path": f"Assets/{sample}-review.unity"},
                            {"path": "Assets/OmniAcceptance/fixture.unity", "exclusion": "verification/generated asset",
                             "materials": []},
                        ] + ([{**scene, "path": sample_visual.SHIP_SETUP_SCENE,
                               "captures": ["ShipSetup-0.png"]}] if sample == "base" else [])})
                        if sample == "base":
                            for suffix, value in (("", 200), ("-worm-hidden", 0), ("-worm-restored", 200)):
                                image = folder / "captures" / (step + suffix) / "ShipSetup-0.png"
                                image.parent.mkdir(parents=True, exist_ok=True)
                                write_pixel_png(image, value)
                    visual = {"outcome": "Passed"}
                    if sample == "base":
                        visual["shipSetupWorm"] = sample_visual.subject_presence(folder, sample, sample_visual.load_policy())
                    if sample == "grass":
                        for mode in ("standard", "radial"):
                            step = f"grass-editor-{mode}"
                            write(folder / (step + ".process.json"),
                                  {"exitCode": 0, "compileErrors": [], "lastCompileError": -1})
                            write_grass_controls(folder / (step + "-captures"), sample_visual.GRASS_SCENE, mode == "radial")
                        write(folder / "grass-editor-pair.json",
                              accept.inspect_grass_editor_pair(folder, sample_visual.GRASS_SCENE))
                    write(folder / "visual-parity.json", visual)
            elif stage == "player":
                for sample in SAMPLES:
                    player_scenes = [f"Assets/{sample}-review.unity", f"Assets/{sample}.unity"]
                    if sample == "base":
                        player_scenes.append(sample_visual.SHIP_SETUP_SCENE)
                    write_player(proof / "results" / sample, player_scenes,
                                 radial=True if sample == "grass" else None)
                grass = proof / "results/grass"
                write_player(grass, ["Assets/grass-review.unity", "Assets/grass.unity"], "build-standard", radial=False)
                write(grass / "grass-player-pair.json", {"outcome": "Passed"})
                write(grass / "grass-near-player-pair.json", {"outcome": "Passed"})
            elif stage == "shaders":
                write(proof / "results/grass/shaders.json", {"passed": True, "errors": [], **deployment})
            elif stage == "render":
                folder = proof / "results/grass"
                write(folder / "render.json", {"passed": True, "errors": [], **deployment})
                for name in ("01-standard-near", "reference-standard-100m", "02-omni-near",
                             "03-omni-100m", "04-omni-1e21"):
                    write_pixel_png(folder / (name + ".png"), 200, size=256)
                    write_pixel_png(folder / (name + "-target-off.png"), 0, size=256)
                for name in ("01-standard-near-shadow-off", "02-omni-near-shadow-off",
                             "reference-standard-100m-fog-off", "03-omni-100m-fog-off"):
                    write_pixel_png(folder / (name + ".png"), 100, size=256)
            else:
                write(proof / "ok.json", {})
            stages[stage] = {"status": "Passed", "evidence": str(proof), "sha256": accept.digest_tree(proof)}
        inputs = {"packageSha256": self.sha, "full": True, "requested": SAMPLES, "editorPrefs": {},
                  "profile": "OmniRelease", "environment": RELEASE_ENVIRONMENT,
                  "urpSha256": RELEASE_ENVIRONMENT["urpContentSha256"],
                  "catalogSha256": verdict.sha_file(self.catalog),
                  "harness": {n: verdict.sha_file(verdict.HERE / n) for n in verdict.HARNESS}}
        write(run / "report.json", {"inputs": inputs, "stages": stages})
        write(run / "sample-attempts.json", list(attempts))
        return run

    def judge(self):
        with mock.patch.object(verdict, "harness_committed", return_value=[]):
            return verdict.evaluate(self.scope, self.results, self.catalog)


class VerdictTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.fixture = Fixture(self.folder.name)

    def tearDown(self):
        self.folder.cleanup()

    def failed(self, result):
        return sorted(k for k, v in result["requirements"].items() if v["outcome"] != "Passed")

    def test_complete_evidence_is_releasable(self):
        result = self.fixture.judge()
        self.assertTrue(result["releasable"], result["requirements"])
        self.assertEqual(len(result["requirements"]), 12)

    def test_export_manifest_must_exist_match_receipt_and_identify_archive(self):
        f = self.fixture
        manifest_path = f.scope.pop("exportManifest")
        self.assertIn("R1", self.failed(f.judge()))
        f.scope["exportManifest"] = manifest_path
        manifest = accept.read(f.manifest)
        manifest["packageBytes"] += 1
        write(f.manifest, manifest)
        self.assertIn("R1", self.failed(f.judge()))
        receipt = accept.read(f.receipt)
        receipt["manifestSha256"] = verdict.sha_file(f.manifest)
        write(f.receipt, receipt)
        result = f.judge()["requirements"]["R1"]
        self.assertEqual(result["outcome"], "Failed")
        self.assertIn("does not identify", str(result["detail"]))

    def test_environment_rejects_missing_or_wrong_observation_despite_valid_tree_hash(self):
        run = self.fixture.run
        report = accept.read(run / "report.json")
        stage = report["stages"]["environment"]
        proof = Path(stage["evidence"])
        folder = proof / "results" / RELEASE_ENVIRONMENT["representative"]
        observed = accept.read(folder / "environment.json")
        for name, text in (
            ("environment-identity.json", None),
            ("environment-identity.json", json.dumps({"urpSha256": "0" * 64})),
            ("render-dependency-identity.json", None),
            ("render-dependency-identity.json", "{}"),
            ("environment.log", f"Initialize engine version: {RELEASE_ENVIRONMENT['unity']} (000000000000)\n"),
            ("environment.json", json.dumps({"passed": True, "errors": [], "urp": "17.7.0"})),
            ("environment.json", json.dumps({**observed, "activeConverterMvid": ""})),
            ("environment.json", json.dumps({**observed, "activeConverterProfile":
                                              RELEASE_ENVIRONMENT["converterProfile"].split("@")[0]})),
        ):
            with self.subTest(name=name, text=text):
                path = folder / name
                original = path.read_bytes()
                if text is None:
                    path.unlink()
                else:
                    path.write_text(text, encoding="utf-8")
                try:
                    stage["sha256"] = accept.digest_tree(proof)
                    write(run / "report.json", report)
                    self.assertIn("R2", self.failed(self.fixture.judge()))
                finally:
                    path.write_bytes(original)

    def test_feature_evidence_must_cover_the_candidate_and_every_feature(self):
        entry = self.fixture.scope["manual"]["R7"]
        proof = Path(entry["evidence"])
        evidence = accept.read(proof)
        for candidate, grass_status, expected in (
            (self.fixture.sha, "Passed", "Passed"),
            ("0" * 64, "Passed", "Failed"),
            (self.fixture.sha, "NotRun", "Failed"),
            (self.fixture.sha, "Unavailable", "Failed"),
            (self.fixture.sha, "Failed", "Failed"),
        ):
            with self.subTest(candidate=candidate, grass_status=grass_status):
                evidence["candidateSha256"] = candidate
                evidence["features"]["Grass"]["status"] = grass_status
                write(proof, evidence)
                entry["sha256"] = verdict.sha_file(proof)
                self.assertEqual(self.fixture.judge()["requirements"]["R7"]["outcome"], expected)

    def test_feature_limitation_must_reference_the_scope_agreement(self):
        entry = self.fixture.scope["manual"]["R7"]
        proof = Path(entry["evidence"])
        evidence = accept.read(proof)
        grass = {"status": "AgreedLimitation", "reason": "Agreed fixture limitation"}
        evidence["features"]["Grass"] = grass
        for agreement_sha, expected in ((None, "Failed"), ("0" * 64, "Failed"),
                                        (self.fixture.scope["manual"]["R9"]["sha256"], "Passed")):
            grass["scopeAgreementSha256"] = agreement_sha
            write(proof, evidence)
            entry["sha256"] = verdict.sha_file(proof)
            self.assertEqual(self.fixture.judge()["requirements"]["R7"]["outcome"], expected)

    def test_feature_pass_requires_an_intact_measurement_artifact(self):
        entry = self.fixture.scope["manual"]["R7"]
        proof = Path(entry["evidence"])
        evidence = accept.read(proof)
        grass = evidence["features"]["Grass"]
        artifact = grass.pop("artifacts")[0]
        empty = proof.parent / "empty.txt"
        empty.write_bytes(b"")
        for artifacts in (None, [], [{}], [{**artifact, "path": "missing.json"}],
                          [{"path": empty.name, "sha256": verdict.sha_file(empty)}],
                          [{**artifact, "sha256": "0" * 64}]):
            with self.subTest(artifacts=artifacts):
                grass["artifacts"] = artifacts
                write(proof, evidence)
                entry["sha256"] = verdict.sha_file(proof)
                result = self.fixture.judge()
                self.assertEqual(result["requirements"]["R7"]["outcome"], "Failed")
                self.assertFalse(result["releasable"])

    def test_earlier_run_of_same_candidate_cannot_be_hidden(self):
        self.fixture.make_run("earlier", attempts=[{"stage": "samples", "sample": "base", "outcome": "Failed"}])
        self.assertIn("R5", self.failed(self.fixture.judge()))
        self.fixture.scope["runs"] = [str(self.fixture.results / "earlier")]
        self.assertIn("R5", self.failed(self.fixture.judge()))  # listed, but the failure is unclassified
        self.fixture.scope["classifiedFailures"] = [{"run": "earlier", "sample": "base", "stage": "samples",
                                                     "kind": "environment", "reason": "disk full"}]
        self.assertTrue(self.fixture.judge()["releasable"])
        self.fixture.scope["classifiedFailures"][0]["kind"] = "product"
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_representative_failure_before_a_resumed_pass_must_be_classified(self):
        # render が一度 Failed になり、同じ Run の再開で Passed になる。report.json には Passed だけが残る。
        run, sample = self.fixture.run, RELEASE_ENVIRONMENT["representative"]
        report = accept.read(run / "report.json")
        passed = report["stages"]["render"]
        report["stages"]["render"] = {"status": "NotRun"}
        outcomes = iter([{"status": "Failed", "reason": "Representative render failed"}, passed])

        def worker():
            return accept.evaluate(report, ("render",), lambda stage: next(outcomes),
                                   lambda: write(run / "report.json", report),
                                   accept.representative_attempts(run, sample))

        self.assertEqual([worker(), worker()], [1, 0])
        self.assertEqual(accept.read(run / "report.json")["stages"]["render"]["status"], "Passed")
        result = self.fixture.judge()
        self.assertIn("R5", self.failed(result))
        self.assertEqual([(a["run"], a["stage"], a["sample"], a["outcome"]) for a in result["failedAttempts"]],
                         [("formal", "render", sample, "Failed")])
        self.fixture.scope["classifiedFailures"] = [{"run": "formal", "sample": sample, "stage": "render",
                                                     "kind": "harness", "reason": "capture script bug"}]
        self.assertTrue(self.fixture.judge()["releasable"])
        self.fixture.scope["classifiedFailures"][0]["kind"] = "product"
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_changed_evidence_fails(self):
        (self.fixture.run / "render-1" / "results/grass/render.json").write_text("{\"x\":1}", encoding="utf-8")
        self.assertIn("R4", self.failed(self.fixture.judge()))

    def test_representative_results_cannot_reuse_only_the_environment_converter_proof(self):
        run = self.fixture.run
        receipt = accept.read(run / "report.json")
        for stage, criterion in (("shaders", "R3"), ("render", "R4")):
            with self.subTest(stage=stage):
                entry = receipt["stages"][stage]
                directory = Path(entry["evidence"])
                path = directory / "results" / RELEASE_ENVIRONMENT["representative"] / (stage + ".json")
                original = accept.read(path)
                prior_hash = entry["sha256"]
                try:
                    write(path, {**original, "converterDeploymentCommitted": False})
                    entry["sha256"] = accept.digest_tree(directory)
                    write(run / "report.json", receipt)
                    self.assertIn(criterion, self.failed(self.fixture.judge()))
                finally:
                    write(path, original)
                    entry["sha256"] = prior_hash
                    write(run / "report.json", receipt)

    def test_sample_pass_summary_requires_restored_material_evidence(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        restored_path = evidence / "results/base/restore.json"
        restored = accept.read(restored_path)
        restored["scenes"][0]["materials"] = ["Assets/Generated.mat|Generated|Assets/Generated.shader"]
        write(restored_path, restored)
        report = accept.read(run / "report.json")
        report["stages"]["samples"]["sha256"] = accept.digest_tree(evidence)
        write(run / "report.json", report)
        requirement = self.fixture.judge()["requirements"]["R5"]
        self.assertEqual(requirement["outcome"], "Failed")
        self.assertIn("Restored materials differ", " ".join(requirement["detail"]))

    def test_editor_requires_pipeline_exclusion_rows_and_reasons(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        scene, reason = next(iter(verdict.UNSUPPORTED_SAMPLE_SCENES.items()))
        pin = {"path": str(self.fixture.inventory), "sha256": verdict.sha_file(self.fixture.inventory)}
        selected, excluded = verdict.expected_release_scenes(pin, SAMPLES)
        excluded["base"][scene] = reason
        problems, _ = verdict.editor_evidence_problems(run, evidence, SAMPLES, selected, expected_exclusions=excluded)
        self.assertIn("Out-of-scope Editor Scene scope differs", " ".join(problems))
        path = evidence / "results/base/baseline.json"
        report = accept.read(path)
        report["scenes"].append({"path": scene, "exclusion": "unrelated reason"})
        write(path, report)
        problems, _ = verdict.editor_evidence_problems(run, evidence, SAMPLES, selected, expected_exclusions=excluded)
        self.assertIn("missing its pipeline exclusion reason", " ".join(problems))

    def test_sample_repeat_requires_the_actual_loaded_converter(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        path = evidence / "results/base/repeat.json"
        observed = accept.read(path)
        observed["activeConverterProfile"] = RELEASE_ENVIRONMENT["converterProfile"].split("@")[0]
        write(path, observed)
        report = accept.read(run / "report.json")
        report["stages"]["samples"]["sha256"] = accept.digest_tree(evidence)
        write(run / "report.json", report)
        requirement = self.fixture.judge()["requirements"]["R5"]
        self.assertEqual(requirement["outcome"], "Failed")
        self.assertIn("base/repeat: Expected a committed, loaded converter", " ".join(requirement["detail"]))

    def test_representative_pass_summary_requires_originals_and_controls(self):
        run = self.fixture.run
        proof = run / "render-1"
        folder = proof / "results/grass"

        def judge():
            report = accept.read(run / "report.json")
            report["stages"]["render"]["sha256"] = accept.digest_tree(proof)
            write(run / "report.json", report)
            return self.fixture.judge()["requirements"]["R4"]

        self.assertEqual(judge()["outcome"], "Passed")
        (folder / "reference-standard-100m.png").unlink()
        self.assertEqual(judge()["outcome"], "Failed")
        write_pixel_png(folder / "reference-standard-100m.png", 200, size=256)
        write_pixel_png(folder / "04-omni-1e21-target-off.png", 200, size=256)
        self.assertEqual(judge()["outcome"], "Failed")
        write_pixel_png(folder / "04-omni-1e21-target-off.png", 0, size=256)
        write_pixel_png(folder / "03-omni-100m-fog-off.png", 200, size=256)
        self.assertEqual(judge()["outcome"], "Failed")
        write_pixel_png(folder / "03-omni-100m-fog-off.png", 100, size=256)
        write_pixel_png(folder / "03-omni-100m.png", 250, size=256)
        self.assertEqual(judge()["outcome"], "Failed")

    def test_visual_unavailable_and_player_failure_block(self):
        write(self.fixture.run / "samples-1/results/grass/visual-parity.json", {"outcome": "Unavailable"})
        write(self.fixture.run / "player-1/results/base/player-check.json", {"outcome": "Failed"})
        failed = self.failed(self.fixture.judge())
        self.assertIn("R6", failed)
        self.assertIn("R8", failed)

    def test_player_pass_summary_requires_raw_execution_receipts(self):
        run = self.fixture.run
        evidence = run / "player-1"
        proof = evidence / "results/base"
        self.assertEqual(accept.read(proof / "player-check.json")["outcome"], "Passed")
        (proof / "build-player/completed.json").unlink()
        report = accept.read(run / "report.json")
        report["stages"]["player"]["sha256"] = accept.digest_tree(evidence)
        write(run / "report.json", report)
        requirement = self.fixture.judge()["requirements"]["R8"]
        self.assertEqual(requirement["outcome"], "Failed")
        self.assertTrue(any("did not report completion" in reason for reason in requirement["detail"]))

    def test_grass_editor_verdict_rechecks_actual_near_view_captures(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        grass = evidence / "results/grass"
        self.assertEqual(self.fixture.judge()["requirements"]["R6"]["outcome"], "Passed")
        self.assertEqual(accept.read(grass / "grass-editor-pair.json")["outcome"], "Passed")
        write_pixel_png(grass / "grass-editor-radial-captures/scene-0.grass-near-shadow-off.png", 0)
        report = accept.read(run / "report.json")
        report["stages"]["samples"]["sha256"] = accept.digest_tree(evidence)
        write(run / "report.json", report)
        requirement = self.fixture.judge()["requirements"]["R6"]
        self.assertEqual(requirement["outcome"], "Failed")
        self.assertIn("Grass body or shadow has no proven contribution", " ".join(requirement["detail"]))

    def test_grass_player_pass_summary_requires_raw_controls_and_matching_pair(self):
        run = self.fixture.run
        evidence = run / "player-1"
        radial = evidence / "results/grass/build-player"
        controls = radial / "scene-0.grass-controls.json"
        receipt = accept.read(controls)

        def judge():
            report = accept.read(run / "report.json")
            report["stages"]["player"]["sha256"] = accept.digest_tree(evidence)
            write(run / "report.json", report)
            return self.fixture.judge()["requirements"]["R8"]

        self.assertEqual(judge()["outcome"], "Passed")
        controls.unlink()
        self.assertIn("No Grass Player control evidence", " ".join(judge()["detail"]))
        write(controls, {**receipt, "restored": False})
        self.assertIn("Grass settings were not restored", " ".join(judge()["detail"]))
        write(controls, receipt)
        for phase in ("on", "repeat", "return"):
            write_pixel_png(radial / f"scene-0.grass-{phase}.png", 250)
        self.assertIn("Grass Player images differ", " ".join(judge()["detail"]))

    def test_grass_near_pair_is_required_and_rechecked_for_release(self):
        run = self.fixture.run
        evidence = run / "player-1"
        grass = evidence / "results/grass"
        pair = grass / "grass-near-player-pair.json"

        def release_player_outcome():
            report = accept.read(run / "report.json")
            report["stages"]["player"]["sha256"] = accept.digest_tree(evidence)
            write(run / "report.json", report)
            return self.fixture.judge()["requirements"]["R8"]["outcome"]

        self.assertEqual(release_player_outcome(), "Passed")
        pair.unlink()
        self.assertEqual(release_player_outcome(), "Failed")
        write(pair, {"outcome": "Passed"})
        for phase in ("on", "repeat", "return"):
            write_pixel_png(grass / "build-player" / f"scene-0.grass-near-{phase}.png", 250)
        self.assertEqual(release_player_outcome(), "Failed")

    def test_fog_player_release_rechecks_both_builds_and_the_scene_pair(self):
        run = self.fixture.run
        scenes = [sample_visual.URP_FOG_SAMPLE_SCENE, "Assets/URPFog/Scenes/TransparentScene.unity"]
        editor = run / "samples-1"
        player = run / "player-1"
        proof = player / "results/urpfog"
        write(editor / "results/urpfog/installed.json", {"scenes": [{"path": scene} for scene in scenes]})
        write_player(proof, scenes)

        def problems():
            return verdict.player_evidence_problems(run, player, editor, ["urpfog"], {"urpfog": set(scenes)},
                                                    PLAYER_ENVIRONMENT["unity"])

        self.assertIn("build-standard.json", " ".join(problems()))
        write_player(proof, scenes, "build-standard")
        self.assertIn("fog-player-pair.json", " ".join(problems()))
        result = {"outcome": "Passed", "rows": [{"scene": scene, "passed": True, "differentPixels": 0}
                                                for scene in scenes]}
        receipt = proof / "fog-player-pair.json"
        write(receipt, result)
        with mock.patch.object(accept, "compare_fog_player_pair", return_value=result) as compare:
            self.assertEqual(problems(), [])
            compare.assert_called_once_with(proof)
            write(receipt, {**result, "rows": result["rows"][:1]})
            self.assertIn("Fog Player pair differs from the captured evidence", " ".join(problems()))
            write(receipt, result)
            compare.return_value = {"outcome": "Unavailable", "reason": "Overlay evidence is missing"}
            self.assertIn("Overlay evidence is missing", " ".join(problems()))

    def test_player_camera_exception_requires_editor_observation(self):
        run = self.fixture.run
        editor = run / "samples-1/results/base/installed.json"
        player = run / "player-1/results/base"
        scene = "Assets/base-review.unity"
        write(player / "player-check.json", {"outcome": "Passed", "expectedWithoutCamera": [scene]})
        write(player / "build-player/scene-0.camera.json", {"scene": scene, "camera": "", "expectedNoCamera": True})
        (player / "build-player/scene-0.png").unlink()
        report = accept.read(run / "report.json")
        report["stages"]["player"]["sha256"] = accept.digest_tree(run / "player-1")
        write(run / "report.json", report)
        requirement = self.fixture.judge()["requirements"]["R8"]
        self.assertEqual(requirement["outcome"], "Failed")
        self.assertTrue(any("camera exceptions differ" in reason for reason in requirement["detail"]))

        installed = accept.read(editor)
        next(item for item in installed["scenes"] if item["path"] == scene)["captureNotes"] = [accept.NO_CAMERA_NOTE]
        write(editor, installed)
        report["stages"]["samples"]["sha256"] = accept.digest_tree(run / "samples-1")
        write(run / "report.json", report)
        self.assertEqual(self.fixture.judge()["requirements"]["R8"]["outcome"], "Passed")

    def test_player_resume_resolves_and_revalidates_reused_evidence(self):
        run = self.fixture.run
        previous = run / "player-1/results/base"
        current = run / "player-2"
        fresh = current / "results/grass"
        scenes = ["Assets/grass.unity", "Assets/grass-review.unity"]
        write_player(fresh, scenes, radial=True)
        write_player(fresh, scenes, "build-standard", radial=False)
        write(fresh / "grass-player-pair.json", {"outcome": "Passed"})
        write(fresh / "grass-near-player-pair.json", {"outcome": "Passed"})
        mapping = {"base": str(previous), "grass": str(fresh)}
        reuse = {"status": "Passed", "evidence": str(previous), "sha256": accept.digest_tree(previous)}
        write(current / "reused/base.json", reuse)

        def judge(mapping):
            write(current / "sample-evidence.json", mapping)
            report = accept.read(run / "report.json")
            report["stages"]["player"] = {"status": "Passed", "evidence": str(current),
                                          "sha256": accept.digest_tree(current)}
            write(run / "report.json", report)
            return self.fixture.judge()["requirements"]["R8"]["outcome"]

        self.assertEqual(judge(mapping), "Passed")
        write(fresh / "grass-player-pair.json", {"outcome": "Unavailable"})
        self.assertEqual(judge(mapping), "Failed")
        write(fresh / "grass-player-pair.json", {"outcome": "Passed"})
        self.assertEqual(judge({"base": str(previous)}), "Failed")
        self.assertEqual(judge({**mapping, "base": str(self.fixture.root)}), "Failed")
        write(current / "reused/base.json", {**reuse, "evidence": str(fresh)})
        self.assertEqual(judge(mapping), "Failed")
        write(current / "reused/base.json", reuse)
        write(previous / "player-check.json", {"outcome": "Passed", "changed": True})
        self.assertEqual(judge(mapping), "Failed")

    def test_player_scene_inventory_checks_membership_and_duplicates(self):
        run = self.fixture.run
        proof = run / "player-1"
        base_proof = proof / "results/base"
        base = "Assets/base.unity"
        review = "Assets/base-review.unity"
        ship = sample_visual.SHIP_SETUP_SCENE
        for scenes, outcome in (([base, review, ship], "Passed"), ([review, ship, base], "Passed"),
                                ([base, review], "Failed"),
                                ([base], "Failed"), ([base, review, ship, "Assets/extra.unity"], "Failed"),
                                ([base, review, ship, base], "Failed")):
            with self.subTest(scenes=scenes):
                write_player(base_proof, scenes)
                report = accept.read(run / "report.json")
                report["stages"]["player"]["sha256"] = accept.digest_tree(proof)
                write(run / "report.json", report)
                self.assertEqual(self.fixture.judge()["requirements"]["R8"]["outcome"], outcome)
        write_player(base_proof, [base, review, ship])
        report = accept.read(run / "report.json")
        report["stages"]["player"]["sha256"] = accept.digest_tree(proof)
        write(run / "report.json", report)
        self.fixture.inventory.write_text("{}", encoding="utf-8")
        self.assertIn("R8", self.failed(self.fixture.judge()))

    def test_unsigned_or_dirty_candidate_blocks(self):
        write(self.fixture.receipt, {"packageSha256": self.fixture.sha, "signed": False, "sourceClean": False,
                                     "packageRevision": "abc", "commit": "def"})
        self.assertIn("R1", self.failed(self.fixture.judge()))

    def test_reduced_scope_and_partial_run_block(self):
        report = accept.read(self.fixture.run / "report.json")
        report["inputs"]["requested"] = ["base"]
        report["inputs"]["full"] = False
        write(self.fixture.run / "report.json", report)
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_editor_scene_inventory_checks_every_phase(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        proof = evidence / "results/base"
        base = {"path": "Assets/base.unity"}
        review = {"path": "Assets/base-review.unity"}
        for step in verdict.EDITOR_SCENE_STEPS:
            for scenes in ([base], [base, review, base], [base, review, {"path": "Assets/extra.unity"}],
                           [base, {**review, "exclusion": "historical exclusion"}]):
                with self.subTest(step=step, scenes=scenes):
                    path = proof / (step + ".json")
                    original = path.read_bytes()
                    write(path, {"scenes": scenes})
                    report = accept.read(run / "report.json")
                    report["stages"]["samples"]["sha256"] = accept.digest_tree(evidence)
                    write(run / "report.json", report)
                    requirements = self.fixture.judge()["requirements"]
                    self.assertEqual(requirements["R5"]["outcome"], "Failed")
                    self.assertTrue(any(f"base/{step}:" in detail for detail in requirements["R5"]["detail"]))
                    self.assertEqual(requirements["R8"]["outcome"], "Passed")
                    path.write_bytes(original)

    def test_editor_scene_paths_cannot_replace_clean_execution_receipts(self):
        run = self.fixture.run
        evidence = run / "samples-1"
        proof = evidence / "results/base"
        report_path = proof / "convert.json"
        process_path = proof / "convert.process.json"
        for path, mutate in (
            (process_path, lambda item: item.update(exitCode=1)),
            (process_path, lambda item: item.update(compileErrors=["error CS1002"])),
            (report_path, lambda item: item.update(errors=["Unity exception"])),
            (report_path, lambda item: item.update(step="baseline")),
            (report_path, lambda item: item["scenes"][0].update(exception="Scene open failed")),
            (report_path, lambda item: item["scenes"][0].pop("missingScripts")),
        ):
            with self.subTest(path=path.name, mutate=mutate):
                original = path.read_bytes()
                try:
                    item = accept.read(path)
                    mutate(item)
                    write(path, item)
                    report = accept.read(run / "report.json")
                    report["stages"]["samples"]["sha256"] = accept.digest_tree(evidence)
                    write(run / "report.json", report)
                    self.assertIn("R5", self.failed(self.fixture.judge()))
                finally:
                    path.write_bytes(original)

    def test_editor_scene_inventory_checks_reused_proof(self):
        run = self.fixture.run
        previous = run / "samples-1/results/base"
        evidence = run / "samples-2"
        grass = run / "samples-1/results/grass"
        mapping = {"base": str(previous), "grass": str(grass)}
        write(evidence / "sample-evidence.json", mapping)
        for name, proof in (("base", previous), ("grass", grass)):
            write(evidence / "reused" / (name + ".json"), {
                "status": "Passed", "evidence": str(proof), "sha256": accept.digest_tree(proof)})
        report = accept.read(run / "report.json")
        report["stages"]["samples"] = {"status": "Passed", "evidence": str(evidence),
                                       "sha256": accept.digest_tree(evidence)}
        write(run / "report.json", report)
        self.assertTrue(self.fixture.judge()["releasable"])
        write(previous / "restore.json", {"scenes": [{"path": "Assets/base.unity"}]})
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_different_harness_blocks(self):
        report = accept.read(self.fixture.run / "report.json")
        report["inputs"]["harness"]["visual-policy.json"] = "0" * 64
        write(self.fixture.run / "report.json", report)
        self.assertIn("R2", self.failed(self.fixture.judge()))

    def test_missing_manual_evidence_blocks(self):
        del self.fixture.scope["manual"]["R10"]
        self.assertIn("R10", self.failed(self.fixture.judge()))


class ReceiptTests(unittest.TestCase):
    def test_release_requires_one_nonempty_archive_attestation(self):
        attestation = "package/.attestation.p7m"
        invalid = ((), ((attestation, b""),), ((attestation, b"one"), (attestation, b"two")),
                   (("package/Runtime/.attestation.p7m", b"misplaced"),))
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "a.tgz"
            manifest = Path(folder) / "m.json"
            for entries in invalid:
                with self.subTest(entries=entries):
                    archive(path, attestations=entries)
                    receipt = {"packageSha256": provenance.sha(path), "signed": True, "sourceClean": True,
                               "packageRevision": "abc", "commit": "abc"}
                    self.assertEqual(provenance.verify(receipt, path), [])
                    self.assertTrue(any(".attestation.p7m" in problem
                                        for problem in provenance.verify(receipt, path, release=True)))
                    write(manifest, receipt)
                    with self.assertRaisesRegex(ValueError, r"\.attestation\.p7m"):
                        provenance.make(path, manifest)

    def test_receipt_requires_matching_archive(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "a.tgz"
            archive(path, revision="r")
            receipt = {"packageSha256": provenance.sha(path), "signed": True, "sourceClean": True,
                       "packageRevision": "r", "commit": "r"}
            self.assertEqual(provenance.verify(receipt, path, release=True), [])
            archive(path, revision="other")
            self.assertTrue(provenance.verify(receipt, path))
            receipt["packageSha256"] = provenance.sha(path)
            self.assertEqual(provenance.verify(receipt, path), [])
            self.assertIn("Archive package.json revision does not match the receipt",
                          provenance.verify(receipt, path, release=True))
            path.write_bytes(b"invalid archive")
            receipt["packageSha256"] = provenance.sha(path)
            problems = provenance.verify(receipt, path, release=True)
            self.assertTrue(any(problem.startswith("Cannot read archive package.json:") for problem in problems))

    def test_make_rejects_manifest_for_another_archive(self):
        with tempfile.TemporaryDirectory() as folder:
            path, manifest = Path(folder) / "a.tgz", Path(folder) / "m.json"
            archive(path)
            write(manifest, {"packageSha256": "0" * 64, "signed": True})
            with self.assertRaises(ValueError):
                provenance.make(path, manifest)


class ProgressTests(unittest.TestCase):
    def test_counts_finished_running_and_remaining_from_receipts(self):
        import progress
        with tempfile.TemporaryDirectory() as folder:
            run = Path(folder)
            write(run / "report.json", {"inputs": {"requested": ["a", "b", "c"], "packageSha256": "x"},
                                        "stages": {"samples": {"status": "NotRun"}}})
            results = run / "samples-1" / "results"
            for step in progress.STEPS:
                write(results / "a" / (step + ".process.json"),
                      {"started": "2026-11-07T00:00:00+00:00", "ended": "2026-11-07T00:01:00+00:00"})
            write(results / "b" / "baseline.process.json",
                  {"started": "2026-11-07T00:00:00+00:00", "ended": "2026-11-07T00:01:00+00:00"})
            write(run / "sample-attempts.json", [{"stage": "samples", "sample": "a", "outcome": "Failed", "reason": "r"}])
            report = progress.summarize(run)
            self.assertEqual((report["progress"]["failed"], report["progress"]["running"], report["progress"]["notRun"]),
                             (1, "b", 1))
            self.assertEqual(report["remaining"]["execution"], 14)  # 7 min per sample x 2 left
            self.assertEqual(report["remaining"]["unmeasured"], ["player"])


if __name__ == "__main__":
    unittest.main()

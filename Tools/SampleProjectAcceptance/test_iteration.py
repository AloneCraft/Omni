"""Acceptance control regressions; no Unity or broker is started."""
import copy
import tempfile
from pathlib import Path
import unittest
from types import SimpleNamespace
from unittest import mock

import accept
import workflow


class TimingTests(unittest.TestCase):
    def case(self):
        return {"id": "release", "chatStarted": "2026-11-03T21:31:00+09:00",
                "acceptanceStarted": "2026-11-05T08:23:00+09:00", "scope": {"samples": 29, "player": True}, "runs": []}

    def test_elapsed_case_does_not_claim_completion_or_tenfold(self):
        result = workflow.report_case(self.case(), Path("."), "2026-11-07T08:23:00+09:00")
        self.assertEqual(172800, result["timing"]["C"]["elapsedSeconds"])
        self.assertFalse(result["timing"]["C"]["complete"])
        self.assertEqual(172800, result["timing"]["C"]["unclassifiedSeconds"])
        self.assertEqual("Unmeasured", result["tenfold"]["status"])

    def test_overlapping_processes_are_not_counted_twice(self):
        parse = workflow.timestamp
        intervals = [(parse("2026-11-05T00:00:00Z"), parse("2026-11-05T00:10:00Z")),
                     (parse("2026-11-05T00:05:00Z"), parse("2026-11-05T00:15:00Z"))]
        self.assertEqual(900, workflow.union_seconds(intervals))

    def test_scope_mismatch_never_reports_tenfold(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder)
            case = self.case()
            baseline = copy.deepcopy(case)
            baseline["scope"]["samples"] = 28
            accept.harness.write(root / "baseline.json", baseline)
            case["baseline"] = "baseline.json"
            self.assertEqual("Scope mismatch", workflow.report_case(case, root)["tenfold"]["reason"])

    def test_reproduction_failure_is_expected_but_regression_failure_is_not(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder)
            path = root / "failed.xml"
            path.write_text('<test-run total="1" result="Failed" failed="1"/>')
            ref = {"path": path.name, "sha256": workflow.evidence(path)["sha256"], "expected": "Failed"}
            issue = {"id": "restore", "evidence": {"reproduction": [ref], "regression": [dict(ref, expected="Passed")]}}
            plan = workflow.plan_issue(issue, root)
            self.assertEqual("Passed", plan["steps"]["reproduction"]["status"])
            self.assertEqual("regression", plan["next"])
            path.write_text('<test-run total="1" result="Passed" failed="0"/>')
            self.assertEqual("Unavailable", workflow.plan_issue(issue, root)["steps"]["reproduction"]["status"])

    def test_reproduction_rejects_empty_runs_and_aborted_processes(self):
        # DevelopmentDocs/Verification.md: 0 件の実行と前提が崩れた観測は Unavailable で、再現の証拠にしない。
        unavailable = {
            "empty.xml": '<test-run total="0" passed="0" failed="0" result="Failed"/>',
            "skipped.xml": '<test-run total="2" passed="0" failed="0" skipped="2" result="Skipped"/>',
            "inconclusive.xml": '<test-run total="1" passed="0" failed="0" inconclusive="1" result="Inconclusive"/>',
            "crash.process.json": '{"exitCode": 1, "compileErrors": []}',
            "compile.process.json": '{"exitCode": 0, "compileErrors": ["Assets/A.cs(1,1): error CS1002"]}',
            "passed-after-crash.json": '{"exitCode": 3, "outcome": "Passed"}',
        }
        failed = {
            "failed.xml": '<test-run total="2" passed="1" failed="1" result="Failed"/>',
            "verdict.json": '{"exitCode": 1, "compileErrors": [], "outcome": "Failed"}',
        }
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder)
            for cases, expected_status, expected_step in ((unavailable, "Unavailable", "Unavailable"),
                                                          (failed, "Failed", "Passed")):
                for name, text in cases.items():
                    with self.subTest(name=name):
                        path = root / name
                        path.write_text(text, encoding="utf-8")
                        self.assertEqual(expected_status, workflow.evidence(path)["status"])
                        ref = {"path": name, "sha256": workflow.evidence(path)["sha256"], "expected": "Failed"}
                        plan = workflow.plan_issue({"id": "repro", "evidence": {"reproduction": [ref]}}, root)
                        self.assertEqual(expected_step, plan["steps"]["reproduction"]["status"])

    def test_conflicting_restoration_is_failed(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            path = Path(folder) / "restoration.json"
            accept.harness.write(path, {"sourceRestored": True, "packageRestored": True, "changed": ["material"]})
            self.assertEqual("Failed", workflow.evidence(path)["status"])


class ImageTests(unittest.TestCase):
    def test_exact_difference_and_missing_subject_are_separated(self):
        from PIL import Image
        import image_report
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder)
            for name, color in (("ref", "red"), ("actual", "blue")):
                Image.new("RGB", (4, 4), color).save(root / (name + ".png"))
            a = workflow.evidence(root / "ref.png")["sha256"]
            b = workflow.evidence(root / "actual.png")["sha256"]
            accept.harness.write(root / "visibility.json", {"referenceSha256": a, "actualSha256": b,
                                  "referenceSubjectPixels": 16, "actualSubjectPixels": 16})
            pair = {"id": "different", "reference": "ref.png", "actual": "actual.png", "referenceSha256": a,
                    "actualSha256": b, "visibility": "visibility.json", "visibilitySha256": workflow.evidence(root / "visibility.json")["sha256"],
                    "invariantOutcome": "Passed"}
            accept.harness.write(root / "exact-visibility.json", {"referenceSha256": a, "actualSha256": a,
                                  "referenceSubjectPixels": 16, "actualSubjectPixels": 16})
            exact = dict(pair, id="exact", actual="ref.png", actualSha256=a, visibility="exact-visibility.json",
                         visibilitySha256=workflow.evidence(root / "exact-visibility.json")["sha256"])
            missing = dict(pair, id="missing", visibilitySha256="invalid")
            report = image_report.generate({"pairs": [pair, exact, missing]}, root, root / "out")
            self.assertEqual({"Passed": 1, "Failed": 1, "Unavailable": 1}, report["counts"])
            self.assertTrue((root / "out/10_failed_10pct_plus/different/difference.png").is_file())
            self.assertTrue((root / "out/99_passed_exact/exact/actual.png").is_file())


class SampleCheckpointTests(unittest.TestCase):
    def test_frozen_runtime_is_self_contained_and_tampering_is_rejected(self):
        import subprocess
        import sys
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            maintenance = root / "corpus/_maintenance"
            maintenance.mkdir(parents=True)
            for name in ("run_conversion.py", "corpus.py", "visual_checks.py", "converter_catalog.py"):
                (maintenance / name).write_text("# frozen dependency\n", encoding="utf-8")
            run = root / "run"
            run.mkdir()
            entry = accept.freeze_runtime(run, {"corpus": root / "corpus"})
            self.assertEqual(entry, accept.verify_runtime(run))
            result = subprocess.run([sys.executable, "-B", str(entry), "--help"], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            entry.write_text("changed", encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "Frozen runtime changed"):
                accept.verify_runtime(run)

    def test_candidate_or_scope_change_requires_new_run(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            accept.harness.write(root / "report.json", {"inputs": {"candidate": "old"}})
            plan = accept.execution_plan({"candidate": "new"}, root, root / "temp", ["grass"], ["samples"])
            self.assertEqual("NewRunRequired", plan["stages"][0]["action"])
            self.assertFalse(plan["unityStarted"])

    def test_explicit_first_gate_keeps_remaining_samples_unrun(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            instance = object.__new__(accept.Execution)
            instance.run = root / "run"
            instance.run.mkdir()
            instance.temp = root / "temp"
            instance.args = SimpleNamespace(first_samples=["grass"])
            instance.names = ["grass", "terrain"]
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            calls = []
            def sample(run, name):
                calls.append(name)
                raise RuntimeError("representative failed")
            instance.sample = sample
            report = instance.sample_stage("samples")
            self.assertEqual(["grass"], calls)
            self.assertEqual(["terrain"], report["notRun"])
            self.assertEqual("Failed", report["status"])

    def test_failed_sample_retries_without_repeating_successful_sample(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            instance = object.__new__(accept.Execution)
            instance.run = root / "run"; instance.run.mkdir()
            instance.temp = root / "temp"; instance.temp.mkdir()
            instance.names = ["good", "bad"]
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            calls = []
            def sample(run, name):
                calls.append(name)
                if name == "bad" and calls.count("bad") == 1:
                    raise RuntimeError("reproduced failure")
                project = instance.temp / name
                for directory in accept.INPUT_DIRS:
                    (project / directory).mkdir(parents=True, exist_ok=True)
                accept.harness.write(run / "results" / name / "player-input.json", {"path": str(project)})
                return {"outcome": "Passed"}
            instance.sample = sample
            self.assertEqual("Failed", instance.sample_stage("samples")["status"])
            passed = instance.sample_stage("samples")
            self.assertEqual("Passed", passed["status"])
            self.assertEqual(["good", "bad", "bad"], calls)
            table = accept.read(Path(passed["evidence"]) / "sample-evidence.json")
            self.assertEqual({"good", "bad"}, set(table))

    def test_matching_pass_is_reused_but_changed_project_is_rejected(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            run, project = root / "run", root / "temp" / "project"
            run.mkdir(); project.mkdir(parents=True)
            proof = run / "attempt"; proof.mkdir()
            (proof / "capture.png").write_bytes(b"image")
            for name in accept.INPUT_DIRS:
                (project / name).mkdir()
                (project / name / "file").write_bytes(b"source")
            standard = project.with_name(project.name + "-standard")
            for name in accept.INPUT_DIRS:
                (standard / name).mkdir(parents=True)
                (standard / name / "file").write_bytes(b"standard")
            player_input = {"path": str(project), "standard": {"path": str(standard), "phase": "restore",
                            "sha256": accept.digest_tree(standard, accept.INPUT_DIRS)}}
            accept.harness.write(proof / "player-input.json", player_input)
            accept.save_sample_checkpoint(run, "samples", "grass", proof, project)
            saved = accept.load_sample_checkpoint(run, "samples", "grass", root / "temp")
            self.assertEqual(proof, Path(saved["evidence"]))
            standard_asset = standard / "Assets/file"
            standard_asset.write_bytes(b"changed")
            with self.assertRaisesRegex(RuntimeError, "Grass standard Player input changed"):
                accept.load_sample_checkpoint(run, "samples", "grass", root / "temp")
            standard_asset.write_bytes(b"standard")
            (project / "Assets/file").write_bytes(b"changed")
            with self.assertRaisesRegex(RuntimeError, "input changed"):
                accept.load_sample_checkpoint(run, "samples", "grass", root / "temp")

    def test_grass_resume_rejects_a_checkpoint_without_the_standard_snapshot(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            run, project = root / "run", root / "temp" / "grass"
            project.mkdir(parents=True)
            proof = run / "attempt"; proof.mkdir(parents=True)
            accept.harness.write(proof / "player-input.json", {"path": str(project)})
            accept.save_sample_checkpoint(run, "samples", "grass", proof, project)
            with self.assertRaisesRegex(RuntimeError, "Grass standard Player input is missing"):
                accept.load_sample_checkpoint(run, "samples", "grass", root / "temp")

    def test_grass_player_builds_restored_and_reentered_inputs_separately(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            executor = object.__new__(accept.Execution)
            executor.temp = root / "temp"
            source = executor.temp / "samples/grass"
            proof = root / "proof"
            for project, value in ((source, "radial"), (source.with_name("grass-standard"), "standard")):
                for name in accept.INPUT_DIRS:
                    (project / name).mkdir(parents=True)
                (project / "Assets/mode").write_text(value, encoding="utf-8")
            accept.harness.write(proof / "player-input.json", {
                "path": str(source), "sha256": accept.digest_tree(source, accept.INPUT_DIRS),
                "standard": accept.grass_standard_player_input(source), "buildSettings": None})
            accept.harness.write(proof / "installed.json", {"scenes": []})
            attempts = []
            def build(run, name, project, without_camera, step):
                attempts.append((step, (project / "Assets/mode").read_text(encoding="utf-8")))
                return "Passed", "build complete"
            executor.build_player = build
            with mock.patch.object(accept, "compare_grass_player_pair", return_value={"outcome": "Failed", "reason": "image difference"}):
                self.assertEqual(executor.player_sample(root / "player", "grass", proof), ("Failed", "image difference"))
            self.assertEqual(attempts, [("build-standard", "standard"), ("build", "radial")])

    def test_evidence_tampering_and_missing_proof_are_rejected(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve(); proof = root / "proof"; proof.mkdir()
            (proof / "data").write_bytes(b"original")
            accept.save_sample_checkpoint(root, "player", "grass", proof)
            (proof / "data").write_bytes(b"altered")
            with self.assertRaisesRegex(RuntimeError, "evidence changed"):
                accept.load_sample_checkpoint(root, "player", "grass", root / "temp")


if __name__ == "__main__":
    unittest.main()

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
    def test_synchronized_webp_replays_the_full_standard_and_radial_clips_four_times(self):
        from PIL import Image
        from comparison_animation import write_synchronized_playback

        timeline = (30, 35, 40)
        standard_colors = [(10, 0, 0), (20, 0, 0), (30, 0, 0)]
        radial_colors = [(0, 10, 0), (0, 20, 0), (0, 30, 0)]
        standard = {frame: (2, 2, bytes(color) * 4) for frame, color in zip(timeline, standard_colors)}
        radial = {frame: (2, 2, bytes(color) * 4) for frame, color in zip(timeline, radial_colors)}
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            output = Path(folder) / "synchronized.webp"
            write_synchronized_playback(output, timeline, standard, radial, pitch=5, pairs=4)
            with Image.open(output) as image:
                self.assertEqual(image.n_frames, 24)
                observed = []
                durations = []
                for index in range(image.n_frames):
                    image.seek(index)
                    observed.append(image.getpixel((0, 0)))
                    durations.append(image.info["duration"])
                self.assertEqual(observed, (standard_colors + radial_colors) * 4)
                self.assertEqual(durations, [83, 84, 83] * 8)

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
            failed = root / "out/10_failed_10pct_plus/different/comparison-不合格.webp"
            passed = root / "out/99_passed_exact/exact/comparison.webp"
            for path in (failed, passed):
                with Image.open(path) as animation:
                    self.assertEqual(animation.n_frames, 6)
                self.assertEqual(list(path.parent.glob("*.png")), [])

    def test_gallery_keeps_unique_captures_and_preserves_per_sample_decisions(self):
        import os
        import comparison_animation
        import image_report

        work = Path(tempfile.gettempdir()).resolve()
        with tempfile.TemporaryDirectory(dir=accept.filesystem_path(work)) as folder:
            root = work / Path(folder).name
            if os.name == "nt" and len(str(root)) < 155:
                root /= "x" * (155 - len(str(root)))
            gallery = root / "WebP"
            scene = "Assets/DistortTunnel.unity"
            first = "a-DistortTunnel-3758c1a34c-0-標準から対数を再適用.webp"
            duplicate = "b-DistortTunnel-3758c1a34c-0-標準から対数を再適用.webp"
            distinct = "b-DistortTunnel-3758c1a34c-1-標準から対数を再適用.webp"
            failed = "b-DistortTunnel-3758c1a34c-0-標準から対数を再適用-不合格.webp"
            standard = (640, 360, bytes(640 * 360 * 3))
            changed = (640, 360, bytes((17, 0, 0)) + standard[2][3:])
            for name, observed in ((first, changed), (duplicate, changed), (distinct, standard), (failed, changed)):
                comparison_animation.write_rgb_pair(gallery / name, standard, observed, 16, None, None, title=name)
            index = root / "webp-index.json"
            coverage = root / "webp-251-coverage.json"
            accept.harness.write(index, [{"file": name, "scene": scene} for name in (first, duplicate, distinct, failed)])
            accept.harness.write(coverage, {"scenes": [
                {"sample": "a", "scene": scene, "formalStatus": "合格", "published": [first]},
                {"sample": "b", "scene": scene, "formalStatus": "未実行", "published": [duplicate, distinct]},
            ]})
            digest = workflow.evidence(gallery / duplicate)["sha256"]
            preview = image_report.deduplicate_webp_gallery(root, dry_run=True)
            self.assertEqual(preview["replacements"], {duplicate: first})
            self.assertTrue((gallery / duplicate).exists())
            self.assertEqual(image_report.deduplicate_webp_gallery(root), preview)
            self.assertEqual({path.name for path in gallery.glob("*.webp")}, {first, distinct, failed})
            row = workflow.read(coverage)["scenes"][1]
            self.assertEqual((row["formalStatus"], row["published"]), ("未実行", [first, distinct]))
            archive = workflow.read(root / "webp-duplicate-aliases.json")["versions"][duplicate][digest]["archive"]
            archive_file = accept.filesystem_path(root / archive)
            self.assertEqual(workflow.evidence(archive_file)["sha256"], digest)
            self.assertEqual(image_report.deduplicate_webp_gallery(root)["archived"], 0)

            (gallery / duplicate).write_bytes(archive_file.read_bytes())
            accept.harness.write(index, [*workflow.read(index), {"file": duplicate}])
            self.assertEqual(image_report.deduplicate_webp_gallery(root)["replacements"], {duplicate: first})
            self.assertFalse((gallery / duplicate).exists())

    def test_vfx_gallery_uses_capture_evidence_instead_of_review_labels(self):
        import os
        from PIL import Image
        import image_report

        work = Path(tempfile.gettempdir()).resolve()
        with tempfile.TemporaryDirectory(dir=accept.filesystem_path(work)) as folder:
            parent = work / Path(folder).name
            root = parent / "Review"
            gallery = root / "WebP"
            gallery.mkdir(parents=True)
            scene = "Assets/VFX.unity"
            records = []

            def comparison(slot, frames, *, camera_x=0, radial_fill=120, small_delta=False):
                run_id = f"sample-{slot}"
                run = parent / "RawReview103-668" / run_id
                captured = run / "results/vfx/frames"
                phases = ("installed", "reenter")
                paths = []
                for phase in phases:
                    frame_path = captured / "captures" / phase / "picture.png"
                    frame_path.parent.mkdir(parents=True)
                    shade = 120 if phase == "installed" else radial_fill
                    frame = Image.new("RGB", (64, 64), (shade,) * 3)
                    if small_delta:
                        frame.putpixel((2, 2), (138, shade, shade))
                    frame.save(frame_path)
                    os.utime(frame_path, (1000 + slot, 1000 + slot))
                    paths.append(frame_path)
                    view = {"position": {"x": camera_x, "y": 0, "z": 0},
                            "rotation": {"x": 0, "y": 0, "z": 0, "w": 1}, "lensShift": {"x": 0, "y": 0},
                            "orthographic": False, "near": 0.3, "logicalNear": 0.3, "authoredNear": 0.3,
                            "fieldOfView": 40, "orthographicSize": 5}
                    accept.harness.write(captured / f"{phase}-vfx.json", {
                        "scene": scene, "camera": "Camera", "targetSeed": 7, "simulationFrames": frames,
                        "targetId": "effect", "visualEffectAssetPath": "Assets/Example.vfx", "radial": phase == "reenter",
                        "frozenSceneClock": True, "frameViews": [view]})
                accept.harness.write(run / "input-proof.json", {"candidate": "a" * 64})
                name = f"vfx-example-{frames}frames-{slot}-{'approved' if slot == 1 else 'fail'}.webp"
                Image.new("RGB", (64, 64)).save(gallery / name, format="WEBP", lossless=True)
                records.append({"file": name, "sha256": accept.harness.sha(gallery / name), "runId": run_id,
                                "comparisonContext": {"effect": "Example", "scene": scene, "camera": "Camera", "seed": 7,
                                                      "stage": "reenter", "simulationFrames": frames},
                                "humanReview": "Approved" if slot == 1 else "Rejected",
                                "sources": [str(path) for path in paths], "sourceSha256": [accept.harness.sha(path) for path in paths]})
                return name

            older = comparison(1, 60)
            equivalent = comparison(2, 61, small_delta=True)
            different_time = comparison(3, 120, radial_fill=210)
            different_camera = comparison(4, 61, camera_x=1, small_delta=True)
            accept.harness.write(root / "webp-index.json", records)
            accept.harness.write(root / "webp-251-coverage.json", {"scenes": [{"scene": scene, "published": [
                older, equivalent, different_time, different_camera]}]})

            result = image_report.deduplicate_webp_gallery(root, vfx_effect="Example")
            self.assertEqual(result["replacements"], {older: equivalent})
            self.assertEqual({file.name for file in gallery.glob("*.webp")}, {equivalent, different_time, different_camera})
            entry = workflow.read(root / "webp-duplicate-aliases.json")["versions"][older][records[0]["sha256"]]
            self.assertEqual(entry["vfxEquivalence"]["standard"]["differentPixels"], 1)
            self.assertTrue(accept.filesystem_path(root / entry["archive"]).is_file())

    def test_gallery_user_review_marks_only_the_requested_file_and_keeps_links(self):
        import image_report
        from PIL import Image

        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder)
            gallery = root / "WebP" / "いくつかの手法"
            gallery.mkdir(parents=True)
            name = "いくつかの手法/Terrain-説明板あり-不合格.webp"
            pending = "いくつかの手法/Terrain-説明板あり-不合格-ユーザー判定待ち.webp"
            author = "Terrain-作者視点-目視合格.webp"
            Image.new("RGB", (3, 2)).save(root / "WebP" / name, lossless=True)
            Image.new("RGB", (3, 2)).save(root / "WebP" / author, lossless=True)
            digest = workflow.evidence(root / "WebP" / name)["sha256"]
            index = root / "webp-index.json"
            coverage = root / "webp-251-coverage.json"
            publication = root / "webp-formal-publication.json"
            accept.harness.write(index, [{"file": name, "sha256": digest, "assessmentOutcome": "Failed"},
                                         {"file": author, "humanReview": "OK"}])
            accept.harness.write(coverage, {"scenes": [{"published": [name, author]}]})
            accept.harness.write(publication, {"scenes": [{"files": [name]}]})
            image_report.set_gallery_user_review_pending(root, name, dry_run=True)
            self.assertTrue((root / "WebP" / name).exists())
            self.assertFalse((root / "WebP" / pending).exists())

            image_report.set_gallery_user_review_pending(root, name)
            image_report.set_gallery_user_review_pending(root, name)
            self.assertFalse((root / "WebP" / name).exists())
            self.assertEqual(workflow.evidence(root / "WebP" / pending)["sha256"], digest)
            self.assertEqual(workflow.read(coverage)["scenes"][0]["published"], [pending, author])
            self.assertEqual(workflow.read(publication)["scenes"][0]["files"], [pending])
            self.assertEqual(workflow.read(index), [
                {"file": pending, "sha256": digest, "assessmentOutcome": "Failed", "userReviewPending": True},
                {"file": author, "humanReview": "OK"},
            ])
            image_report.set_gallery_user_review_pending(root, pending, pending=False)
            self.assertEqual(workflow.read(coverage)["scenes"][0]["published"], [name, author])
            self.assertEqual(workflow.evidence(root / "WebP" / name)["sha256"], digest)
            self.assertFalse((root / "WebP" / pending).exists())
            self.assertNotIn("userReviewPending", workflow.read(index)[0])


class SamplePreparationTests(unittest.TestCase):
    def test_prepares_sample_resources_in_a_separate_launch_before_baseline(self):
        run = Path("attempt")
        project = Path("sample-copy")
        for name, step, method in (("water", "prepare-water-baseline", "PrepareWaterBaseline"),
                                  ("fantasy", "prepare-loader-pipeline", "PrepareFantasyLoaderPipeline")):
            with self.subTest(sample=name):
                execution = SimpleNamespace(new_project=mock.Mock(return_value=project), profile={},
                                            unity=mock.Mock(side_effect=(None, RuntimeError("stop after baseline launch"))))
                with mock.patch.object(accept, "snapshot_build_settings"), self.assertRaisesRegex(RuntimeError, "stop after baseline launch"):
                    accept.Execution.sample(execution, run, name)
                self.assertEqual(execution.unity.call_args_list, [
                    mock.call(run, name, project, step, method),
                    mock.call(run, name, project, "baseline", "Baseline", ()),
                ])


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
            result = subprocess.run([sys.executable, "-X", "utf8", "-B", str(entry), "--help"],
                                    capture_output=True, encoding="utf-8")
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

    def test_batch_defers_without_passing_and_resumes_only_missing_samples(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            instance = object.__new__(accept.Execution)
            instance.run = root / "run"; instance.run.mkdir()
            instance.temp = root / "temp"; instance.temp.mkdir()
            instance.names = ["a", "held", "b", "c"]
            instance.args = SimpleNamespace(first_samples=["a"], sample_batch=["a", "b", "c"])
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            calls = []

            def sample(run, name):
                calls.append(name)
                if name == "b" and calls.count(name) == 1:
                    raise RuntimeError("stop this batch")
                project = instance.temp / name
                for directory in accept.INPUT_DIRS:
                    (project / directory).mkdir(parents=True)
                accept.harness.write(run / "results" / name / "player-input.json", {"path": str(project)})
                return {"outcome": "Passed"}

            instance.sample = sample
            failed = instance.sample_stage("samples")
            self.assertEqual("Failed", failed["status"])
            self.assertEqual(["held", "c"], failed["notRun"])
            self.assertEqual(["a", "b"], calls)
            partial = instance.sample_stage("samples")
            self.assertEqual("Unavailable", partial["status"])
            self.assertEqual(["held"], partial["notRun"])
            self.assertEqual(["a", "b", "b", "c"], calls)
            instance.args.sample_batch = None
            complete = instance.sample_stage("samples")
            self.assertEqual("Passed", complete["status"])
            self.assertEqual(["a", "b", "b", "c", "held"], calls)
            self.assertEqual(set(instance.names), set(accept.read(Path(complete["evidence"]) / "sample-evidence.json")))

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

    def test_completed_visual_failure_is_preserved_when_resuming_an_interrupted_corpus(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            instance = object.__new__(accept.Execution)
            instance.run = root / "run"; instance.run.mkdir()
            instance.temp = root / "temp"; instance.temp.mkdir()
            instance.names = ["visual-failure", "interrupted"]
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            calls = []

            def sample(run, name):
                calls.append(name)
                proof = run / "results" / name
                if name == "visual-failure":
                    result = {"outcome": "Failed", "reason": "Measured color mismatch"}
                    accept.harness.write(proof / "visual-check.json", result)
                    return result
                if calls.count(name) == 1:
                    raise accept.SharedInfrastructureError("Memory threshold")
                project = instance.temp / name
                for directory in accept.INPUT_DIRS:
                    (project / directory).mkdir(parents=True)
                accept.harness.write(proof / "player-input.json", {"path": str(project)})
                return {"outcome": "Passed"}

            instance.sample = sample
            interrupted = instance.sample_stage("samples")
            inputs = {"candidate": "unchanged"}
            accept.harness.write(instance.run / "report.json", {"inputs": inputs, "stages": {"samples": interrupted}})
            preview = accept.execution_plan(inputs, instance.run, instance.temp, instance.names, ["samples"])["stages"][0]
            self.assertEqual({"visual-failure": "Reuse", "interrupted": "Execute"}, preview["samples"])
            self.assertEqual({"visual-failure": "Failed"}, preview["sampleOutcomes"])
            resumed = instance.sample_stage("samples")
            self.assertEqual("Memory threshold", interrupted["infrastructureFailure"])
            self.assertEqual(["visual-failure", "interrupted", "interrupted"], calls)
            self.assertEqual("Failed", resumed["status"])
            self.assertEqual({"visual-failure": "Sample visual gate failed: Measured color mismatch"}, resumed["failures"])
            self.assertEqual({"interrupted"}, set(accept.read(Path(resumed["evidence"]) / "sample-evidence.json")))
            cached = accept.load_sample_checkpoint(instance.run, "samples", "visual-failure", instance.temp)
            self.assertEqual("Failed", cached["status"])
            (Path(cached["evidence"]) / "visual-check.json").write_text("{}", encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "Sample evidence changed"):
                accept.load_sample_checkpoint(instance.run, "samples", "visual-failure", instance.temp)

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
            executor.inputs = {}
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

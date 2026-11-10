import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile
import unittest
from unittest import mock
from types import SimpleNamespace

import accept
import progress
import run


GRASS_PROFILE = {"unity": "6000.6.8f1", "revision": "237b6593792b", "urp": "17.6.0"}
GRASS_URP_SHA = "a" * 64
QUALIFIED_GRASS = {"id": "6000.6-urp17.6", "qualified": True, "editorVersion": GRASS_PROFILE["unity"],
                   "editorFullVersion": "6000.6.8f1 (237b6593792b)", "urpVersion": GRASS_PROFILE["urp"],
                   "urpContentSha256": GRASS_URP_SHA}


def write_grass_profile_archive(package, entries):
    body = json.dumps({"schema": "grass-environment-v1", "profiles": entries}).encode()
    member = tarfile.TarInfo("package/Editor/Manager/NativeDraw/Grass/Data~/environment-profiles.json")
    member.size = len(body)
    with tarfile.open(package, "w:gz") as archive:
        archive.addfile(member, io.BytesIO(body))


class GrassQualificationTests(unittest.TestCase):
    def test_frozen_core_requires_one_matching_qualified_profile_before_grass_launch(self):
        qualified = QUALIFIED_GRASS
        with tempfile.TemporaryDirectory() as directory:
            package = Path(directory) / "Omni.tgz"
            worker = SimpleNamespace(package=package, profile=GRASS_PROFILE, inputs={"urpSha256": GRASS_URP_SHA},
                                     new_project=mock.Mock())
            for entries, count in (([], 0), ([{**qualified, "qualified": False}], 0),
                                   ([{**qualified, "urpContentSha256": "b" * 64}], 0),
                                   ([qualified, {**qualified, "id": "another"}], 2)):
                with self.subTest(entries=entries):
                    write_grass_profile_archive(package, entries)
                    with self.assertRaisesRegex(ValueError, f"{count} qualified Grass profiles"):
                        accept.Execution.sample(worker, Path(directory), "grass")
                    worker.new_project.assert_not_called()
            write_grass_profile_archive(package, [qualified])
            accept.require_grass_environment_profile(package, GRASS_PROFILE, GRASS_URP_SHA)


    def test_malformed_grass_catalog_is_rejected_before_project_creation(self):
        qualified = QUALIFIED_GRASS
        missing_id = {key: value for key, value in qualified.items() if key != "id"}
        invalid_entries = (
            [missing_id],
            [qualified, {**qualified, "qualified": False}],
            [qualified, {**qualified, "id": "invalid-sha", "qualified": False, "urpContentSha256": "Z" * 64}],
            [qualified, {**qualified, "id": "invalid-revision", "editorFullVersion": "6000.6.8f1"}],
        )
        with tempfile.TemporaryDirectory() as directory:
            package = Path(directory) / "Omni.tgz"
            worker = SimpleNamespace(package=package, profile=GRASS_PROFILE, inputs={"urpSha256": GRASS_URP_SHA},
                                     new_project=mock.Mock())
            for entries in invalid_entries:
                with self.subTest(entries=entries):
                    write_grass_profile_archive(package, entries)
                    with self.assertRaisesRegex(ValueError, "Grass environment profile is"):
                        accept.Execution.sample(worker, Path(directory), "grass")
                    worker.new_project.assert_not_called()


class ImageDependencyIdentityTests(unittest.TestCase):
    def test_dependency_change_changes_identity_but_cache_does_not(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "PIL"
            root.mkdir()
            init = root / "__init__.py"
            init.write_text("package", encoding="utf-8")
            image = root / "Image.py"
            image.write_text("first", encoding="utf-8")
            fake = SimpleNamespace(__file__=str(init), __version__="test", Image=object())
            with mock.patch.dict(sys.modules, {"PIL": fake}):
                original = accept.image_dependency_identity()
                cache = root / "__pycache__"
                cache.mkdir()
                (cache / "Image.pyc").write_bytes(b"cache")
                self.assertEqual(original, accept.image_dependency_identity())
                image.write_text("second", encoding="utf-8")
                self.assertNotEqual(original, accept.image_dependency_identity())
                self.assertEqual(original["status"], "Available")

    def test_missing_pillow_is_recorded_as_unavailable(self):
        original_import = __import__

        def missing(name, *args, **kwargs):
            if name == "PIL":
                raise ModuleNotFoundError("No module named 'PIL'", name="PIL")
            return original_import(name, *args, **kwargs)

        with mock.patch("builtins.__import__", side_effect=missing):
            self.assertEqual(accept.image_dependency_identity(), {"status": "Unavailable"})


class StageTests(unittest.TestCase):
    def setUp(self):
        self.report = {"stages": {name: {"status": "NotRun"} for name in accept.STAGES}}
        self.called = []
        self.saved = []

    def run_stages(self, failure=None, requested=accept.STAGES):
        def run_stage(stage):
            self.called.append(stage)
            if stage == failure:
                raise RuntimeError("representative regression")
            return {"status": "Passed"}

        return accept.evaluate(self.report, requested, run_stage,
                               lambda: self.saved.append(tuple(self.called)))

    def test_representative_failure_blocks_render_samples_and_player(self):
        self.assertEqual(self.run_stages("shaders"), 1)
        self.assertEqual(self.called, ["environment", "shaders"])
        self.assertEqual(self.report["stages"]["shaders"]["status"], "Failed")
        self.assertTrue(all(self.report["stages"][stage]["status"] == "NotRun"
                            for stage in ("render", "samples", "player")))
        self.assertEqual(self.saved[-1], ("environment", "shaders"))

    def test_unsupported_environment_blocks_all_rendering(self):
        self.assertEqual(self.run_stages("environment"), 1)
        self.assertEqual(self.called, ["environment"])
        self.assertEqual(self.report["stages"]["shaders"]["status"], "NotRun")

    def test_retry_skips_verified_pass_and_retries_failure(self):
        self.run_stages("shaders")
        self.called.clear()
        self.assertEqual(self.run_stages(), 0)
        self.assertEqual(self.called, list(accept.STAGES[1:]))

    def test_representative_only_leaves_full_and_player_unrun(self):
        self.assertEqual(self.run_stages(requested=accept.STAGES[:3]), 0)
        self.assertEqual(self.report["stages"]["samples"]["status"], "NotRun")
        self.assertEqual(self.report["stages"]["player"]["status"], "NotRun")

    def test_stop_after_shaders_then_resume_reuses_prior_results(self):
        selected = accept.selected_stages(True, False, "shaders")
        self.assertEqual(self.run_stages(requested=selected), 0)
        self.assertEqual(self.called, ["environment", "shaders"])
        self.assertTrue(all(self.report["stages"][stage]["status"] == "NotRun"
                            for stage in ("render", "samples", "player")))
        self.called.clear()
        self.assertEqual(self.run_stages(requested=accept.selected_stages(True, False)), 0)
        self.assertEqual(self.called, ["render", "samples", "player"])

    def test_stop_after_rejects_stage_outside_scope(self):
        with self.assertRaises(ValueError):
            accept.selected_stages(False, False, "samples")
        with self.assertRaises(ValueError):
            accept.selected_stages(False, True, "player")
        self.assertEqual(accept.selected_stages(False, True, "samples"), accept.STAGES[:4])

    def test_worker_receives_stop_and_resume(self):
        args = SimpleNamespace(profile="OmniRelease", config=Path("config.json"), run_id="run-1",
                               sha256="a" * 64, samples=None, full=True, resume=True, stop_after="shaders")
        worker = accept.worker_arguments(args)
        self.assertIn("--resume", worker)
        self.assertIn("--full", worker)
        self.assertEqual(worker[worker.index("--stop-after") + 1], "shaders")



class MaterialRestorationTests(unittest.TestCase):
    def test_unchanged_observations_pass_with_different_order(self):
        a = {"scenes": [{"path": "scene", "materials": ["a", "b", "a"]}]}
        b = {"scenes": [{"path": "scene", "materials": ["a", "a", "b"]}]}
        accept.verify_restored_materials(a, b)

    def test_lost_keyword_or_duplicate_is_rejected(self):
        a = {"scenes": [{"path": "scene", "materials": ["mat|keywords=_EMISSION", "other", "other"]}]}
        for materials in (["mat|keywords=", "other", "other"], ["mat|keywords=_EMISSION", "other"]):
            with self.subTest(materials=materials), self.assertRaises(RuntimeError):
                accept.verify_restored_materials(a, {"scenes": [{"path": "scene", "materials": materials}]})

    def test_missing_or_duplicate_scene_is_rejected(self):
        a = {"scenes": [{"path": "scene", "materials": []}]}
        with self.assertRaises(RuntimeError):
            accept.verify_restored_materials(a, {"scenes": []})
        with self.assertRaises(ValueError):
            accept.verify_restored_materials(a, {"scenes": a["scenes"] * 2})


class GrassLifecycleTests(unittest.TestCase):
    def executor(self, name, outcome, recorded):
        instance = object.__new__(accept.Execution)
        instance.config = {"corpus": Path("corpus")}
        instance.profile = GRASS_PROFILE
        if name == "grass":
            folder = tempfile.TemporaryDirectory()
            self.addCleanup(folder.cleanup)
            instance.package = Path(folder.name) / "Omni.tgz"
            instance.inputs = {"urpSha256": GRASS_URP_SHA}
            write_grass_profile_archive(instance.package, [QUALIFIED_GRASS])
        instance.new_project = lambda run, sample: Path("owned-project")
        instance.install = lambda *args: None
        instance.unity = mock.Mock(return_value={"exitCode": 0, "compileErrors": [], "processId": 17})
        instance.inspect_identity = mock.Mock(side_effect=lambda directory, step: {"step": step, "urp": "17.6.0"})
        def record(project, directory, step):
            recorded.append(step)
        def inspect(directory):
            if name != "grass":
                raise AssertionError("Grass gate was called for another sample")
            return outcome
        instance.sample_runner = SimpleNamespace(inspect_stage=lambda *args: "Passed",
            record_grass_material=record, inspect_grass_material=inspect,
            inspect_visual=lambda *args: {"outcome": "Unavailable"})
        def read(path):
            if path.name == "samples.json":
                return {"samples": [{"name": name}]}
            return {"scenes": [{"path": "scene", "materials": []}]}
        return instance, read

    def test_grass_records_each_phase_and_requires_complete_receipts(self):
        recorded = []
        instance, read = self.executor("grass", "Passed", recorded)
        directory = Path("run/results/grass")
        receipts = {}
        def inspect_stage(folder, step, profile):
            if step in ("baseline", "installed"):
                return "Passed" if profile is instance.profile else "Failed"
            receipt = receipts.get(folder / (step + ".process.json"), {})
            if (receipt.get("processReceipt") != "grass-lifecycle.process.json" or
                    receipt.get("processId") != 17 or profile is not None):
                return "Failed"
            return "Passed"
        instance.sample_runner.inspect_stage = inspect_stage
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write", side_effect=receipts.__setitem__), mock.patch.object(accept, "digest_tree", return_value="hash"):
            instance.sample(Path("run"), "grass")
        self.assertEqual(recorded, ["baseline", "installed"])
        self.assertEqual([call.args[3:5] for call in instance.unity.call_args_list],
                         [("baseline", "Baseline"), ("installed", "Installed"), ("grass-lifecycle", "GrassLifecycle")])
        self.assertEqual(("-acceptanceGrassStandardSnapshot", "1"), instance.unity.call_args.args[5])
        self.assertEqual([call.args for call in instance.inspect_identity.call_args_list],
                         [(directory, step) for step in ("baseline", "installed", "convert", "repeat", "restore", "reenter")])

    def test_wrong_grass_phase_report_cannot_use_shared_receipt(self):
        instance, read = self.executor("grass", "Passed", [])
        instance.inspect_identity.side_effect = lambda directory, step: {"step": "restore"}
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write") as write:
            with self.assertRaisesRegex(RuntimeError, "Grass lifecycle report does not match convert"):
                instance.sample(Path("run"), "grass")
            write.assert_not_called()

    def test_missing_grass_receipt_stops_before_player_input(self):
        recorded = []
        instance, read = self.executor("grass", "Unavailable", recorded)
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write") as write, mock.patch.object(accept, "digest_tree", return_value="hash"):
            with self.assertRaisesRegex(RuntimeError, "Grass material lifecycle is Unavailable"):
                instance.sample(Path("run"), "grass")
            self.assertNotIn("player-input.json", [call.args[0].name for call in write.call_args_list])
        self.assertEqual(recorded, ["baseline", "installed"])

    def test_other_samples_do_not_enter_grass_gate(self):
        recorded = []
        instance, read = self.executor("base", "Failed", recorded)
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write"), mock.patch.object(accept, "digest_tree", return_value="hash"):
            instance.sample(Path("run"), "base")
        self.assertEqual(recorded, [])

    def test_progress_counts_one_grass_lifecycle_process(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            directory = root / "samples-fixture/results/grass"
            run.write(root / "report.json", {"inputs": {"requested": ["grass"]}, "stages": {}})
            receipt = {"started": "2026-11-09T00:00:00+00:00", "ended": "2026-11-09T00:00:10+00:00"}
            for step in ("baseline", "import", "installed"):
                run.write(directory / (step + ".process.json"), receipt)
            run.write(directory / "grass-lifecycle.process.json", receipt)
            for step in ("convert", "repeat", "restore", "reenter"):
                run.write(directory / (step + ".process.json"),
                          {**receipt, "processReceipt": "grass-lifecycle.process.json"})
            self.assertEqual(progress.summarize(root)["remaining"]["medianSampleSeconds"], 40.0)


class WithPlayerTests(unittest.TestCase):
    def test_subset_can_include_player_but_needs_samples(self):
        self.assertEqual(accept.selected_stages(False, True, with_player=True), accept.STAGES)
        self.assertEqual(accept.selected_stages(False, True), accept.STAGES[:4])
        with self.assertRaises(ValueError):
            accept.selected_stages(False, False, with_player=True)

    def test_worker_receives_with_player_and_identity_records_it(self):
        args = SimpleNamespace(profile="OmniRelease", config=Path("c.json"), run_id="r", sha256="a" * 64,
                               samples=["base"], full=False, resume=False, stop_after=None,
                               first_samples=[], with_player=True)
        self.assertIn("--with-player", accept.worker_arguments(args))
        args.with_player = False
        self.assertNotIn("--with-player", accept.worker_arguments(args))


class BuildSettingsSnapshotTests(unittest.TestCase):
    def test_player_restores_the_authored_snapshot_not_the_live_corpus(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            project, proof, player = root / "project", root / "proof", root / "player"
            for path in (project, player):
                (path / "ProjectSettings").mkdir(parents=True)
            (project / accept.BUILD_SETTINGS).write_text("authored", encoding="utf-8")
            entry = accept.snapshot_build_settings(project, proof)
            (project / accept.BUILD_SETTINGS).write_text("rewritten by baseline", encoding="utf-8")
            (player / accept.BUILD_SETTINGS).write_text("converted copy", encoding="utf-8")
            accept.restore_build_settings({"buildSettings": entry}, proof, player)
            self.assertEqual((player / accept.BUILD_SETTINGS).read_text(encoding="utf-8"), "authored")
            (proof / entry["file"]).write_text("tampered", encoding="utf-8")
            with self.assertRaisesRegex(RuntimeError, "snapshot changed"):
                accept.restore_build_settings({"buildSettings": entry}, proof, player)
            with self.assertRaisesRegex(RuntimeError, "no authored build settings"):
                accept.restore_build_settings({}, proof, player)

    def test_project_without_build_settings_records_none(self):
        with tempfile.TemporaryDirectory() as folder:
            self.assertIsNone(accept.snapshot_build_settings(Path(folder), Path(folder) / "proof"))


class PlayerInspectionTests(unittest.TestCase):
    def player(self, folder, scenes, cameras, errors=None, expected=()):
        result = Path(folder)
        output = result / "build-player"
        output.mkdir(parents=True)
        accept.harness.write(result / "build.process.json", {"exitCode": 0, "compileErrors": 0})
        accept.harness.write(result / "build.json", {"result": "Succeeded", "errors": 0, "scenes": scenes})
        accept.harness.write(output / "process.json", {"exitCode": 0})
        accept.harness.write(output / "completed.json", {"sceneCount": len(scenes), "failedScenes": 0})
        for index, scene in enumerate(scenes):
            camera = cameras[index]
            accept.harness.write(output / f"scene-{index}.camera.json",
                                 {"scene": scene, "camera": camera, "expectedNoCamera": not camera and scene in expected})
            (output / f"scene-{index}.errors.txt").write_text((errors or {}).get(scene, ""), encoding="utf-8")
            if camera:
                (output / f"scene-{index}.png").write_bytes(b"png")
        return accept.inspect_player(result, "build", set(expected))

    def test_grass_requires_visible_body_shadow_and_restored_state(self):
        scene = "Assets/Grass.unity"
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertEqual(self.player(folder, [scene], ["Main Camera"])[0], "Passed")
            def inspect():
                return accept.inspect_player(root, "build", set(), require_grass=True)[0]
            self.assertEqual(inspect(), "Unavailable")
            path = root / "build-player/scene-0.grass-controls.json"
            receipt = {"scene": scene, "camera": "Main Camera", "restored": True,
                       "captured": True, "readyDraws": 4, "depthWidth": 1280, "generatedBindings": 4}
            run.write(path, receipt)
            def pixels(body=100, shadow=50, repeat=50, returned=50):
                return [(1, 1, bytes((value,) * 3)) for value in (shadow, repeat, body, 0, returned)]
            for images, outcome in ((pixels(), "Passed"), (pixels(body=0), "Unavailable"),
                                    (pixels(body=50), "Unavailable"), (pixels(repeat=0), "Unavailable"),
                                    (pixels(returned=0), "Unavailable")):
                with mock.patch.object(accept.sample_visual, "decode_png", side_effect=images):
                    self.assertEqual(inspect(), outcome)
            run.write(path, {**receipt, "restored": False})
            self.assertEqual(inspect(), "Failed")

    def test_grass_player_pair_reports_image_difference_and_rejects_mismatched_camera(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = "Assets/Grass.unity"
            for step, radial in (("build-standard", False), ("build", True)):
                run.write(root / (step + ".json"), {"scenes": [scene], "radialPreparation": radial})
                run.write(root / (step + "-player") / "scene-0.grass-controls.json",
                          {"scene": scene, "camera": "Main Camera", "captureState": [1, 2, 3]})
            black = (1, 1, bytes(3))
            white = (1, 1, bytes([255] * 3))
            with mock.patch.object(accept.sample_visual, "decode_png", return_value=black):
                self.assertEqual(accept.compare_grass_player_pair(root)["outcome"], "Passed")
            def pixels(path):
                return white if path.parent.name == "build-player" and path.name.endswith("-on.png") else black
            with mock.patch.object(accept.sample_visual, "decode_png", side_effect=pixels):
                result = accept.compare_grass_player_pair(root)
                self.assertEqual(result["outcome"], "Failed")
                self.assertEqual(result["differentFractions"], {"on": 1.0, "shadow-off": 0.0, "grass-off": 0.0})
            run.write(root / "build-player/scene-0.grass-controls.json",
                      {"scene": scene, "camera": "Main Camera", "captureState": [1, 2, 4]})
            self.assertEqual(accept.compare_grass_player_pair(root)["outcome"], "Unavailable")

    def test_camera_less_loader_passes_only_when_editor_expected_it(self):
        scenes = ["Assets/Loader.unity", "Assets/Main.unity"]
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(self.player(folder, scenes, ["", "Main Camera"], expected={"Assets/Loader.unity"})[0], "Passed")
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(self.player(folder, scenes, ["", "Main Camera"])[0], "Failed")

    def test_camera_less_scene_still_needs_zero_errors(self):
        scenes = ["Assets/Loader.unity"]
        with tempfile.TemporaryDirectory() as folder:
            outcome = self.player(folder, scenes, [""], errors={"Assets/Loader.unity": "boom"},
                                  expected={"Assets/Loader.unity"})
            self.assertEqual(outcome[0], "Failed")

    def test_expected_scene_missing_from_build_fails(self):
        with tempfile.TemporaryDirectory() as folder:
            outcome = self.player(folder, ["Assets/Main.unity"], ["Main Camera"], expected={"Assets/Gone.unity"})
            self.assertEqual(outcome[0], "Failed")

    def test_expected_scenes_come_from_standard_capture_notes(self):
        with tempfile.TemporaryDirectory() as folder:
            accept.harness.write(Path(folder) / "installed.json", {"scenes": [
                {"path": "Assets/Loader.unity", "captures": [], "captureNotes": ["Unavailable: no active Game camera"]},
                {"path": "Assets/Odd.unity", "captures": [], "captureNotes": ["Failed: exception"]},
                {"path": "Assets/Main.unity", "captures": ["x.png"], "captureNotes": []}]})
            self.assertEqual(accept.expected_without_camera(folder), ["Assets/Loader.unity"])


class EditorPrefsTests(unittest.TestCase):
    def test_manager_layout_is_excluded_but_product_preferences_are_retained(self):
        for field in "xywhz":
            self.assertFalse(accept.is_acceptance_editor_pref(
                f"Omni.Editor.Manager.OmniManagerWindow{field}_h2324818654"))
        for name in ("Omni.L10n.Locale_h1", "Omni.RenderingModeAutoApply.Enabled_h2",
                     "Omni.Editor.Manager.OmniManagerWindowMode_h3",
                     "Omni.Editor.Manager.OmniManagerWindowx_h3_suffix"):
            self.assertTrue(accept.is_acceptance_editor_pref(name))

    def test_only_the_automatic_locale_is_default(self):
        accept.require_default_editor_prefs({})
        accept.require_default_editor_prefs({"Omni.L10n.Locale_h1": ""})
        for prefs in ({"Omni.L10n.Locale_h1": "en"}, {"Omni.RenderingModeAutoApply.Enabled_h2": 1}):
            with self.assertRaises(ValueError):
                accept.require_default_editor_prefs(prefs)


class SampleIsolationTests(unittest.TestCase):
    def test_memory_increase_after_first_check_stops_before_launch(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.config = {"editor": Path("Unity.exe")}
            instance.names = ["grass", "base"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda *_: None)
            instance.sample = lambda stage, name: instance.unity(stage, name, instance.temp, "baseline", "Baseline")

            with mock.patch.object(accept, "memory_ready") as ready, mock.patch.object(run, "memory_load", return_value=80), \
                    mock.patch.object(run.subprocess, "Popen") as launch:
                result = instance.sample_stage("samples")

            ready.assert_called_once()
            launch.assert_not_called()
            self.assertEqual(result["notRun"], ["base"])
            self.assertIn("80% >= 80%", result["infrastructureFailure"])

    def test_editor_nonzero_isolation_failure_stops_later_samples(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.config = {"editor": Path("Unity.exe")}
            instance.names = ["grass", "base"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda *_: None)
            instance.sample = lambda stage, name: instance.unity(stage, name, instance.temp, "baseline", "Baseline")
            log = instance.run / "unity.log"
            log.write_text("", encoding="utf-8")

            def editor(stage, name, *_args, **_kwargs):
                output = stage / "results" / name
                output.mkdir(parents=True)
                (output / "baseline-isolation-error.txt").write_text("Input desktop access denied", encoding="utf-8")
                return {"exitCode": 1, "log": str(log), "compileErrors": [], "lastCompileError": -1}

            with mock.patch.object(accept, "memory_ready"), mock.patch.object(run, "unity", side_effect=editor) as launch:
                result = instance.sample_stage("samples")

            launch.assert_called_once()
            self.assertEqual(result["notRun"], ["base"])
            self.assertIn("baseline-isolation-error.txt", result["infrastructureFailure"])

    def test_editor_compile_failure_without_isolation_observation_is_sample_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.config = {"editor": Path("Unity.exe")}
            log = instance.run / "unity.log"
            log.write_text("error CS0001", encoding="utf-8")
            result = {"exitCode": 1, "log": str(log), "compileErrors": ["error CS0001"], "lastCompileError": 0}
            with mock.patch.object(accept, "memory_ready"), mock.patch.object(run, "unity", return_value=result):
                with self.assertRaises(RuntimeError) as raised:
                    instance.unity(instance.run, "grass", instance.temp, "baseline", "Baseline")
            self.assertNotIsInstance(raised.exception, accept.SharedInfrastructureError)

    def test_progress_distinguishes_cancelled_sample_and_new_attempt(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            samples = root / "samples-active"
            report = {"inputs": {"requested": ["grass", "base"]},
                      "stages": {"samples": {"status": "NotRun"}}}
            run.write(root / "report.json", report)
            run.write(samples / "corpus-execution.json",
                      {"stage": "samples", "activeSample": "grass", "notRun": ["base"]})
            broker = root / "broker-result.json"
            run.write(broker, {"task": {"status": "Cancelled", "reason": "memory pressure",
                                        "startedAt": "2001-01-01T00:00:00+00:00",
                                        "endedAt": "2099-01-01T00:00:00+00:00"}})

            cancelled = progress.summarize(root)
            self.assertEqual(cancelled["progress"]["interrupted"], "grass")
            self.assertIsNone(cancelled["progress"]["running"])
            self.assertEqual(cancelled["progress"]["notRun"], 1)
            self.assertEqual(cancelled["interruption"]["reason"], "memory pressure")
            self.assertIsNone(cancelled["remaining"]["execution"])

            run.write(broker, {"task": {"status": "Cancelled", "reason": "older attempt",
                                        "startedAt": "1999-01-01T00:00:00+00:00",
                                        "endedAt": "2000-01-01T00:00:00+00:00"}})
            active = progress.summarize(root)
            self.assertIsNone(active["progress"]["interrupted"])
            self.assertEqual(active["progress"]["running"], "grass")

    def test_unexpected_error_fails_one_sample_and_history_keeps_every_attempt(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = object.__new__(accept.Execution)
            instance.run, instance.temp = Path(folder), Path(folder) / "temp"
            instance.names = ["crashes", "later"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            def sample(run, name):
                if name == "crashes":
                    raise TypeError("unexpected")
                return {"outcome": "Unavailable", "reason": "not judged"}
            instance.sample = sample
            result = instance.sample_stage("samples")
            self.assertEqual(result["status"], "Failed")
            self.assertIn("TypeError", result["failures"]["crashes"])
            self.assertEqual(result["visual"]["later"]["outcome"], "Unavailable")
            history = accept.read(Path(folder) / "sample-attempts.json")
            self.assertEqual([(row["sample"], row["outcome"]) for row in history],
                             [("crashes", "Failed"), ("later", "Unavailable")])

    def test_shared_failure_stops_corpus_and_records_remaining_samples(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.names = ["grass", "base"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda *_: None)
            instance.sample = mock.Mock(side_effect=accept.SharedInfrastructureError("isolation missing"))

            result = instance.sample_stage("samples")

            instance.sample.assert_called_once()
            self.assertEqual("Failed", result["status"])
            self.assertEqual(["base"], result["notRun"])
            self.assertIn("isolation missing", result["infrastructureFailure"])
            progress_record = accept.read(Path(result["evidence"]) / "corpus-execution.json")
            self.assertEqual(["base"], progress_record["notRun"])

    def test_interrupted_worker_leaves_active_sample_and_unstarted_tail(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.names = ["grass", "base"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda *_: None)
            instance.sample = mock.Mock(side_effect=SystemExit(2))

            with self.assertRaises(SystemExit):
                instance.sample_stage("samples")

            progress_path = next(instance.run.glob("samples-*/corpus-execution.json"))
            self.assertEqual({"stage": "samples", "activeSample": "grass", "notRun": ["base"]},
                             accept.read(progress_path))
            self.assertFalse((instance.run / "sample-attempts.json").exists())

    def test_non_object_isolation_inputs_are_shared_infrastructure_failures(self):
        with tempfile.TemporaryDirectory() as folder:
            receipt = Path(folder) / "isolation.json"
            for value in (None, []):
                with self.subTest(value=value):
                    run.write(receipt, value)
                    with self.assertRaises(accept.SharedInfrastructureError):
                        accept.require_process_isolation(receipt, {})
                    run.write(receipt, {})
                    with self.assertRaises(accept.SharedInfrastructureError):
                        accept.require_process_isolation(receipt, value)

    def test_malformed_memory_guard_status_is_shared_infrastructure_failure(self):
        valid = {"healthy": True, "lastStatus": {"codingActive": True}, "currentUsedPercent": 50}
        invalid = (None, [], {**valid, "lastStatus": None}, {**valid, "lastStatus": []},
                   {**valid, "currentUsedPercent": None}, {**valid, "currentUsedPercent": "50"},
                   {**valid, "currentUsedPercent": True}, {**valid, "currentUsedPercent": -1})
        for value in invalid:
            with self.subTest(value=value), mock.patch.object(accept, "guard_call", return_value=value):
                with self.assertRaises(accept.SharedInfrastructureError):
                    accept.memory_ready({})
        with mock.patch.object(accept, "guard_call", return_value=valid):
            accept.memory_ready({})

    def test_missing_isolation_receipt_is_shared_infrastructure_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            receipt = Path(folder) / "missing-isolation.json"
            with self.assertRaisesRegex(accept.SharedInfrastructureError, "missing-isolation"):
                accept.require_process_isolation(receipt, {})

    def test_unexpected_stage_error_is_recorded_as_failed(self):
        report = {"stages": {name: {"status": "NotRun"} for name in accept.STAGES}}
        def run_stage(stage):
            raise ImportError("missing module")
        self.assertEqual(accept.evaluate(report, ("environment",), run_stage, lambda: None), 1)
        self.assertEqual(report["stages"]["environment"]["status"], "Failed")
        self.assertIn("ImportError", report["stages"]["environment"]["reason"])


class FingerprintTests(unittest.TestCase):
    @unittest.skipUnless(os.name == "nt", "Windows extended paths")
    def test_long_package_paths_are_hashed(self):
        workspace = accept.filesystem_path(Path(__file__).resolve().parent)
        with tempfile.TemporaryDirectory(prefix="accept-fingerprint-", dir=workspace) as temp:
            root = Path(temp)
            short = root / "short"
            long = root / ("x" * 100) / ("y" * 100)
            relative = Path("Shaders") / ("shader-" + "z" * 60 + ".hlsl")
            for package in (short, long):
                target = package / relative
                target.parent.mkdir(parents=True)
                target.write_bytes(b"original")
            self.assertGreater(len(str(long / relative)), 260)
            self.assertEqual(accept.digest_tree(short), accept.digest_tree(long))
            (long / relative).write_bytes(b"changed")
            self.assertNotEqual(accept.digest_tree(short), accept.digest_tree(long))


class BrokerIsolationTests(unittest.TestCase):
    @unittest.skipUnless(os.name == 'nt', 'Windows process creation time')
    def test_process_creation_time_matches_dotnet(self):
        process = subprocess.Popen(
            ['powershell.exe', '-NoProfile', '-NonInteractive', '-Command',
             '[Console]::Out.WriteLine([Diagnostics.Process]::GetCurrentProcess().StartTime.ToUniversalTime().ToFileTimeUtc()); [Console]::Out.Flush(); [Console]::In.ReadLine() | Out-Null'],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            actual = run.process_start_filetime(process)
            observed = int(process.stdout.readline().strip())
            self.assertEqual(observed, actual)
        finally:
            if process.poll() is None:
                process.kill()
            process.communicate(timeout=10)

    def test_spec_declares_gui_gpu_and_pressure_cancellation(self):
        config = {'corpus': Path('corpus'), 'temp': Path('temp')}
        spec = accept.acceptance_spec(config, 'run-1', Path('output'), ['worker'])
        self.assertEqual(('C', 'isolated-desktop', True, True),
                         (spec['classification'], spec['method'], spec['mayActivateWindow'], spec['memoryPressureCancel']))
        self.assertIn({'id': 'gpu:primary', 'mode': 'X'}, spec['resources'])

    def test_worker_requires_matching_isolation_lease(self):
        task = {'operation': 'omni-accept-run-1', 'status': 'Running', 'childPid': 123,
                'method': 'isolated-desktop', 'isolationGuardHeld': True,
                'jobName': 'Global\\BgoJob-' + 'a' * 32,
                'resources': [{'id': 'HOST/gpu:PRIMARY', 'mode': 'X'}]}
        status = {'isolatedRenderProtocol': 1, 'tasks': [task]}
        accept.require_isolated_worker(status, 'run-1', 123)
        for field, value in (('method', 'cli'), ('isolationGuardHeld', False), ('childPid', 124),
                             ('resources', [{'id': 'HOST/gpu:PRIMARY', 'mode': 'S'}]), ('jobName', 'unknown')):
            changed = dict(task, **{field: value})
            with self.subTest(field=field), self.assertRaises(RuntimeError):
                accept.require_isolated_worker({'isolatedRenderProtocol': 1, 'tasks': [changed]}, 'run-1', 123)
        with self.assertRaises(RuntimeError):
            accept.require_isolated_worker({'isolatedRenderProtocol': 0, 'tasks': [task]}, 'run-1', 123)
        with self.assertRaises(RuntimeError):
            accept.require_isolated_worker({'isolatedRenderProtocol': 1, 'tasks': [task, task]}, 'run-1', 123)

    def test_unity_receipt_requires_expected_pid_job_and_desktop(self):
        job = 'Global\\BgoJob-' + 'a' * 32
        receipt = {'pid': 123, 'processStartFileTimeUtc': 133000000000000000, 'threadId': 7, 'jobName': job, 'inExpectedJob': True,
                   'threadDesktop': 'BgoRender_test', 'inputDesktop': 'Default'}
        accept.verify_unity_isolation(receipt, 123, job, 133000000000000000)
        for key, value in (('pid', 124), ('processStartFileTimeUtc', 133000000000000001), ('threadId', 0), ('jobName', 'other'),
                           ('inExpectedJob', False), ('threadDesktop', 'Default'), ('inputDesktop', 'BgoRender_test')):
            with self.subTest(key=key), self.assertRaises(RuntimeError):
                accept.verify_unity_isolation(dict(receipt, **{key: value}), 123, job, 133000000000000000)
        for missing_start in (None, 0, True):
            with self.subTest(process_start=missing_start), self.assertRaises(RuntimeError):
                accept.verify_unity_isolation(receipt, 123, job, missing_start)


if __name__ == "__main__":
    unittest.main()

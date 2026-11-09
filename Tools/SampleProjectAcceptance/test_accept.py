import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
from types import SimpleNamespace

import accept
import run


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
        instance.profile = {}
        instance.new_project = lambda run, sample: Path("owned-project")
        instance.install = lambda *args: None
        instance.unity = mock.Mock()
        instance.inspect_identity = lambda *args: None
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
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write"), mock.patch.object(accept, "digest_tree", return_value="hash"):
            instance.sample(Path("run"), "grass")
        self.assertEqual(recorded, ["baseline", "installed"])
        self.assertEqual([call.args[-2:] for call in instance.unity.call_args_list],
                         [("baseline", "Baseline"), ("installed", "Installed"), ("grass-lifecycle", "GrassLifecycle")])

    def test_missing_grass_receipt_stops_before_player_input(self):
        recorded = []
        instance, read = self.executor("grass", "Unavailable", recorded)
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write") as write, mock.patch.object(accept, "digest_tree", return_value="hash"):
            with self.assertRaisesRegex(RuntimeError, "Grass material lifecycle is Unavailable"):
                instance.sample(Path("run"), "grass")
            write.assert_not_called()
        self.assertEqual(recorded, ["baseline", "installed"])

    def test_other_samples_do_not_enter_grass_gate(self):
        recorded = []
        instance, read = self.executor("base", "Failed", recorded)
        with mock.patch.object(accept, "read", side_effect=read), mock.patch.object(accept.harness, "write"), mock.patch.object(accept, "digest_tree", return_value="hash"):
            instance.sample(Path("run"), "base")
        self.assertEqual(recorded, [])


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

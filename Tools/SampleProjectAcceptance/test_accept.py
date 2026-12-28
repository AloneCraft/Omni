import contextlib
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile
import time
import unittest
from unittest import mock
from types import SimpleNamespace

import accept
import progress
import run
import ui_compatibility


class VfxStandardFrameSelectionTests(unittest.TestCase):
    def run_resumed_playback(self, change_prior_plan=None, *, capture_unmatched_standard=False):
        scene = "Assets/Exhibits.unity"
        cases = [{"slot": 0, "asset": "Playback", "id": "playback", "frames": [60]},
                 {"slot": 1, "asset": "Reapply", "id": "reapply", "frames": [60]}]
        actions = []

        def complete(run, _name, _project, step, _method, args):
            selected = accept.read(Path(args[-1]))["targets"]
            actions.append((step, [entry["asset"] for entry in selected]))
            for entry in selected:
                receipt = run / "results/vfx/vx" / f"{entry['slot']:02}" / "60"
                receipt.mkdir(parents=True, exist_ok=True)
                (receipt / f"{step}.done").write_text("", encoding="utf-8")

        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary) / "new"
            prior = Path(temporary) / "old"
            for entry in cases:
                source = prior / "vx" / f"{entry['slot']:02}" / "60"
                source.mkdir(parents=True)
                for step in ("baseline", "installed"):
                    (source / f"{step}.done").write_text("", encoding="utf-8")
            for step in ("baseline", "installed"):
                prior_cases = change_prior_plan(step, cases) if change_prior_plan else cases
                accept.harness.write(prior / f"{step}-vfx-batch.json", {"targets": prior_cases})
            runner = SimpleNamespace(inputs={"packageSha256": "archive"}, profile={"converterProfile": "profile"},
                                     lease=None, install=mock.Mock(), prepare_converter=mock.Mock(return_value=()),
                                     unity=complete,
                                     inspect_identity=lambda _directory, step: {"step": step, "errors": [],
                                                                                "scenes": [{"path": scene}]})
            presence = {"outcome": "Passed", "rows": [{"reason": ""}]}
            comparison = {"outcome": "Passed", "reason": "", "rows": [], "vfxParticles": {"rows": []}}
            def inspect(*_args, compared_steps, **_kwargs):
                if capture_unmatched_standard and not compared_steps:
                    return {**comparison, "outcome": "Unavailable", "reason": "Standard launches differ"}
                return comparison.copy()

            with mock.patch.object(accept.sample_visual, "load_policy", return_value={"sha256": "policy"}), \
                 mock.patch.object(accept.sample_visual, "subject_presence", return_value=presence), \
                 mock.patch.object(accept.sample_visual, "inspect_vfx_target", side_effect=inspect):
                result = accept.capture_vfx_batch(runner, output / "project", output, "vfx",
                    {"scene": scene, "camera": "Main", "exhibits": cases, "flipbookPlayback": True,
                     "reapplyAssets": ["Reapply"]}, output, baseline_reference=prior, installed_reference=prior,
                    on_initial_conversion=lambda _directory, _policy: actions.append(("published", [])),
                    capture_unmatched_standard=capture_unmatched_standard)
            runner.install.assert_called_once()
            imported = runner.install.call_args.kwargs.get("run_import", True)
            if capture_unmatched_standard:
                summary = accept.read(output / "results/vfx/vfx-batch-summary.json")
                for row in summary["rows"]:
                    self.assertEqual(row["standard"]["outcome"], "Unavailable")
                    self.assertEqual(row["stages"]["convert"]["outcome"], "Unavailable")

        self.assertEqual(2 if capture_unmatched_standard else 0, result)
        return actions, imported

    def test_depth_contrast_can_capture_unmatched_standard_without_granting_parity(self):
        actions, imported = self.run_resumed_playback(capture_unmatched_standard=True)
        self.assertFalse(imported)
        self.assertEqual(actions, [("convert", ["Playback", "Reapply"]), ("published", [])])

    def test_resumed_playback_reuses_verified_standard_and_reapplies_only_the_requested_exhibit(self):
        actions, imported = self.run_resumed_playback()
        self.assertFalse(imported)
        self.assertEqual(actions, [("convert", ["Playback", "Reapply"]), ("published", []),
                                   ("repeat", ["Reapply"]), ("restore", ["Reapply"]), ("reenter", ["Reapply"])])

    def test_resumed_playback_recaptures_standard_if_order_or_batch_membership_differs(self):
        for mode in ("extra-exhibit", "different-order"):
            with self.subTest(mode=mode):
                extra = {"slot": 2, "asset": "Prior", "id": "prior", "frames": [60]}
                actions, imported = self.run_resumed_playback(
                    lambda _step, cases: [extra, *cases] if mode == "extra-exhibit" else list(reversed(cases)))
                self.assertTrue(imported)
                self.assertEqual(actions[:3], [(step, ["Playback", "Reapply"])
                    for step in ("baseline", "installed", "convert")])

    def test_resumed_playback_recaptures_only_installed_if_its_plan_differs(self):
        actions, imported = self.run_resumed_playback(
            lambda step, cases: list(reversed(cases)) if step == "installed" else cases)
        self.assertTrue(imported)
        self.assertEqual(actions[:2], [(step, ["Playback", "Reapply"]) for step in ("installed", "convert")])

    def test_captures_every_required_frame_and_selects_one_fallback_frame(self):
        scene = "Assets/Exhibits.unity"
        target = {"slot": 0, "asset": "Exhibit", "id": "effect", "frames": [60, 61],
                  "captureStandardAlternates": True}
        fixed = {"slot": 4, "asset": "Animated Exhibit", "id": "animated", "frames": [61, 62],
                 "captureEachFrame": True}
        observed = {}

        def complete_captures(_output, _name, _project, step, _method, options):
            observed[step] = []
            for entry in accept.read(Path(options[-1]))["targets"]:
                for index, frames in enumerate(entry["frames"]):
                    observed[step].append((entry["id"], frames))
                    receipt = result_dir / "vx" / f"{entry['slot']:02}" / str(frames)
                    receipt.mkdir(parents=True, exist_ok=True)
                    (receipt / f"{step}.done").write_text("", encoding="utf-8")
                    if step in ("baseline", "installed") and index < len(entry["frames"]) - 1:
                        decision = receipt / f"{step}.accepted"
                        deadline = time.monotonic() + 5
                        while not decision.exists() and time.monotonic() < deadline:
                            time.sleep(0.01)
                        self.assertTrue(decision.exists(), f"No decision for {step} at frame {frames}")
                        if decision.read_text(encoding="ascii") == "yes":
                            break

        def inspect_standard(_receipt, _scene, _target, frames, _policy, *, sample, compared_steps):
            if not compared_steps and frames == 60:
                reason = "Particle state differs across the two standard captures"
                return {"outcome": "Unavailable", "reason": reason, "vfxParticles": {"rows": [{"reason": reason}]}}
            return {"outcome": "Passed", "reason": "", "rows": [], "vfxParticles": {"rows": []}}

        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary)
            result_dir = output / "results" / "vfx"
            runner = SimpleNamespace(inputs={"packageSha256": "archive"}, profile={"converterProfile": "profile"},
                                     lease=None, install=mock.Mock(), prepare_converter=mock.Mock(return_value=()),
                                     unity=complete_captures,
                                     inspect_identity=lambda _directory, step: {"step": step, "errors": [],
                                                                                "scenes": [{"path": scene}]})
            presence = {"outcome": "Passed", "rows": [{"reason": ""}]}
            with mock.patch.object(accept.sample_visual, "load_policy", return_value={"sha256": "policy"}), \
                 mock.patch.object(accept.sample_visual, "subject_presence", return_value=presence), \
                 mock.patch.object(accept.sample_visual, "inspect_vfx_target", side_effect=inspect_standard):
                result = accept.capture_vfx_batch(runner, output / "project", output, "vfx",
                                                  {"scene": scene, "camera": "Main", "exhibits": [target, fixed]}, output)
            rows = accept.read(result_dir / "vfx-batch-summary.json")["rows"]

        self.assertEqual(result, 0)
        expected = [("effect", 61), ("animated", 61), ("animated", 62)]
        self.assertEqual(observed["baseline"], [("effect", 60), *expected])
        self.assertEqual(observed["installed"], [("effect", 60), *expected])
        self.assertEqual([observed[stage] for stage in ("convert", "repeat", "restore", "reenter")], [expected] * 4)
        self.assertEqual([(row["id"], row["frames"]) for row in rows], expected)
        row = rows[0]
        self.assertEqual(row["frames"], 61)
        self.assertEqual([attempt["outcome"] for attempt in row["standardAttempts"]], ["Unavailable", "Passed"])


class AcceptanceWorkCleanupTests(unittest.TestCase):
    @unittest.skipUnless(os.name == "nt", "Windows extended filesystem namespace")
    def test_owned_work_with_long_nested_paths_is_removed(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            run = base / "result"
            run.mkdir()
            root = accept.acceptance_work_root(base, "long-path")
            folder = root / ("a" * 110) / ("b" * 110)
            native_folder = accept.filesystem_path(folder)
            native_folder.mkdir(parents=True)
            source = native_folder / "read-only-assembly-definition.asmdef"
            source.write_text("temporary")
            source.chmod(0o444)
            accept.harness.write(root / accept.WORK_OWNER, {"run": str(run.resolve()), "runId": "long-path"})
            self.assertGreater(len(str(folder / source.name)), 260)
            self.assertEqual(accept.clean_acceptance_work(base, "long-path", run), 0)
            self.assertFalse(root.exists())

    def test_only_owned_work_is_removed_and_evidence_survives(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            run = base / "evidence" / "one"
            run.mkdir(parents=True)
            root = accept.acceptance_work_root(base, "one")
            root.mkdir()
            (root / "scratch.txt").write_text("temporary")
            (run / "capture.png").write_bytes(b"evidence")
            self.assertEqual(accept.clean_acceptance_work(base, "one", run), 0)
            self.assertTrue(root.is_dir())
            accept.harness.write(root / accept.WORK_OWNER, {"run": str(run.resolve()), "runId": "one"})
            if os.name == "nt":
                (root / "scratch.txt").chmod(0o444)
            self.assertEqual(accept.clean_acceptance_work(base, "one", run), 0)
            self.assertFalse(root.exists())
            self.assertEqual((run / "capture.png").read_bytes(), b"evidence")
            self.assertEqual(accept.read(run / "work-cleanup.json")["status"], "Passed")

    def test_only_pending_player_checkpoint_folders_are_kept(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            run = base / "result"
            run.mkdir()
            root = accept.acceptance_work_root(base, "staged")
            project = root / "samples-current" / "water"
            project.mkdir(parents=True)
            (root / "environment-old").mkdir()
            (root / "samples-old").mkdir()
            package_lock = root / "upm-temporary.lock"
            package_lock.write_text("temporary lock")
            if os.name == "nt":
                package_lock.chmod(0o444)
            accept.harness.write(root / accept.WORK_OWNER, {"run": str(run.resolve()), "runId": "staged"})
            accept.harness.write(run / "sample-progress.json", {"samples": {
                "water": {"status": "Passed", "project": {"path": str(project)}},
            }})
            try:
                self.assertEqual(accept.clean_acceptance_work(base, "staged", run, preserve_checkpoints=True), 0)
            finally:
                if package_lock.exists():
                    package_lock.chmod(0o666)
            self.assertEqual({item.name for item in root.iterdir()}, {accept.WORK_OWNER, "samples-current"})
            self.assertEqual(accept.clean_acceptance_work(base, "staged", run), 0)
            self.assertFalse(root.exists())


GRASS_PROFILE = {"unity": "6000.6.8f1", "revision": "237b6593792b", "urp": "17.6.0"}
PLAYER_ENVIRONMENT = {"platform": "WindowsPlayer", "architecture": "X64", "scriptingBackend": "Mono",
                      "graphicsApi": "Direct3D12", "unity": "6000.6.8f1"}
GRASS_URP_SHA = "a" * 64
QUALIFIED_GRASS = {"id": "6000.6-urp17.6", "qualified": True, "editorVersion": GRASS_PROFILE["unity"],
                   "editorFullVersion": "6000.6.8f1 (237b6593792b)", "urpVersion": GRASS_PROFILE["urp"],
                   "urpContentSha256": GRASS_URP_SHA}


class FullCandidateTests(unittest.TestCase):
    def test_upgrade_subset_requires_manager_evidence_before_opening_unity(self):
        package = Path("Core.tgz")
        config = dict.fromkeys(("package", "editor", "licenseEvidence", "memoryGuard",
                                "corpus", "temp", "results", "urpContents"), package)
        args = SimpleNamespace(direct=True, full=False, sha256=GRASS_URP_SHA)
        profile = {**GRASS_PROFILE, "compatibility": True}
        with mock.patch.object(Path, "is_file", return_value=True), \
             mock.patch.object(Path, "is_dir", return_value=True), \
             mock.patch.object(accept, "require_default_editor_prefs"), \
             mock.patch.object(accept, "omni_editor_prefs"), \
             mock.patch.object(accept.harness, "sha", return_value=args.sha256):
            with self.assertRaisesRegex(ValueError, "Manager UI evidence is required"):
                accept.preflight(config, profile, args)

    def test_unsigned_core_cannot_pass_full_preflight_on_either_execution_path(self):
        package = Path("Core.tgz")
        config = dict.fromkeys(
            ("package", "editor", "licenseEvidence", "memoryGuard", "bgo", "corpus", "temp",
             "results", "urpContents", "bgoState", "mailbox"), package)
        empty_archive = io.BytesIO()
        with tarfile.open(fileobj=empty_archive, mode="w:gz"):
            pass

        for direct in (False, True):
            with self.subTest(direct=direct):
                args = SimpleNamespace(direct=direct, full=True, sha256=GRASS_URP_SHA)
                empty_archive.seek(0)
                with tarfile.open(fileobj=empty_archive, mode="r:gz") as archive, \
                     mock.patch.object(Path, "is_file", return_value=True), \
                     mock.patch.object(Path, "is_dir", return_value=True), \
                     mock.patch.object(accept, "require_default_editor_prefs"), \
                     mock.patch.object(accept, "omni_editor_prefs"), \
                     mock.patch.object(accept.harness, "sha", return_value=args.sha256), \
                     mock.patch.object(accept.tarfile, "open", return_value=archive):
                    with self.assertRaisesRegex(ValueError, "Full acceptance requires a signed Core candidate"):
                        accept.preflight(config, GRASS_PROFILE, args)

    def test_pinned_converter_requires_one_matching_rendered_descriptor(self):
        stock = "6000.6.8f1-URP17.6.0"
        expected = stock + "@" + "a" * 64
        profile = {**GRASS_PROFILE, "converterProfile": expected}
        root = "package/VersionedUrp~/Compatibility/"
        shader = b"representative shader input\n"
        shader_root = "package/Runtime/Sharders/"
        shader_name = "fixture.hlsl"
        injection_hash = hashlib.sha256(shader_name.encode() + b"\0" + hashlib.sha256(shader).digest()).hexdigest()
        dependencies = [{"name": "urp", "version": "17.6.0", "contentSha256": "d" * 64}]
        payload = {"converterResolvedHash": "a" * 64, "shadersResolvedHash": "b" * 64,
                   "injectionSha256": injection_hash, "runtimeContract": "radial-v1",
                   "controllerInterfaceVersion": 1, "dependencies": dependencies}
        rendered = {"unityVersion": profile["unity"], "unityRevision": profile["revision"], "status": "rendered",
                    "runId": "fixture", "testedCases": ["Lit"], **payload}
        descriptor = {"profileId": expected, "unityVersion": profile["unity"], "verification": [rendered], **payload}
        for filenames, entry_data, error in (
            ([expected], descriptor, None),
            ([stock], descriptor, "exactly one"),
            ([expected, expected], descriptor, "exactly one"),
            ([expected], {**descriptor, "profileId": stock}, "identity"),
            ([expected], {**descriptor, "verification": []}, "no rendering verification"),
            ([expected], {**descriptor, "verification": [{**rendered, "unityRevision": "1" * 12}]},
             "no rendering verification"),
            ([expected], {**descriptor, "verification": [{**rendered, "runId": ""}]}, "no rendering verification"),
            ([expected], {**descriptor, "converterResolvedHash": "e" * 64}, "no rendering verification"),
            ([expected], {**descriptor, "shadersResolvedHash": "e" * 64}, "no rendering verification"),
            ([expected], {**descriptor, "injectionSha256": "e" * 64}, "no rendering verification"),
            ([expected], {**descriptor, "runtimeContract": "radial-v2"}, "no rendering verification"),
            ([expected], {**descriptor, "controllerInterfaceVersion": 2}, "no rendering verification"),
            ([expected], {**descriptor, "dependencies": [{**dependencies[0], "contentSha256": "e" * 64}]},
             "no rendering verification"),
            ([expected], {**descriptor, "verification": [{**rendered, "dependencies": dependencies * 2}]},
             "no rendering verification"),
            ([expected], {**descriptor, "verification": [{**rendered, "dependencies": [
                {"name": "core", "version": "17.6.0", "contentSha256": "f" * 64},
                {**dependencies[0], "contentSha256": "D" * 64}]}]}, None),
        ):
            with self.subTest(filenames=filenames, payload=entry_data):
                buffer = io.BytesIO()
                content = json.dumps(entry_data).encode()
                with tarfile.open(fileobj=buffer, mode="w:gz") as archive:
                    runtime = tarfile.TarInfo(shader_root + shader_name)
                    runtime.size = len(shader)
                    archive.addfile(runtime, io.BytesIO(shader))
                    for filename in filenames:
                        entry = tarfile.TarInfo(root + filename + ".json")
                        entry.size = len(content)
                        archive.addfile(entry, io.BytesIO(content))
                buffer.seek(0)
                with tarfile.open(fileobj=buffer, mode="r:gz") as archive:
                    if error is None:
                        accept.require_candidate_converter_profile(archive, profile)
                    else:
                        with self.assertRaisesRegex(ValueError, error):
                            accept.require_candidate_converter_profile(archive, profile)

        for require_rendered, shader_bytes, error in (
            (True, shader + b"// changed after qualification\n", "runtime shader archive"),
            (False, shader + b"// changed before qualification\n", "runtime shader archive"),
            (False, shader, None),
        ):
            with self.subTest(require_rendered=require_rendered, error=error):
                candidate = descriptor if require_rendered else {**descriptor, "verification": []}
                buffer = io.BytesIO()
                with tarfile.open(fileobj=buffer, mode="w:gz") as archive:
                    for name, content in ((root + expected + ".json", json.dumps(candidate).encode()),
                                          (shader_root + shader_name, shader_bytes)):
                        entry = tarfile.TarInfo(name)
                        entry.size = len(content)
                        archive.addfile(entry, io.BytesIO(content))
                buffer.seek(0)
                with tarfile.open(fileobj=buffer, mode="r:gz") as archive:
                    if error is not None:
                        with self.assertRaisesRegex(ValueError, error):
                            accept.require_candidate_converter_profile(archive, profile, require_rendered=require_rendered)
                    else:
                        accept.require_candidate_converter_profile(archive, profile, require_rendered=require_rendered)


class ProfileSelectionTests(unittest.TestCase):
    def test_standard_corpus_uses_base_id_and_preserves_original_profile(self):
        profiles = accept.read(accept.HERE / "profiles.json")
        previous = accept.select_profile(profiles, "UnityUpgrade", "6.7.0")
        standard = accept.standard_urp_profile(previous)
        self.assertEqual(standard["converterProfile"], "6000.7.0f1-URP17.7.0")
        self.assertIn("@", previous["converterProfile"])
        self.assertEqual(previous["renderDependencies"][accept.URP_CONFIG_PACKAGE]["version"], "17.0.1")
        self.assertEqual(standard["renderDependencies"][accept.URP_CONFIG_PACKAGE], accept.STANDARD_URP_CONFIG)

    def test_standard_corpus_rejects_unknown_embedded_config_before_editing(self):
        with tempfile.TemporaryDirectory() as folder:
            project = Path(folder).resolve()
            packages = project / "Packages"
            embedded = packages / accept.URP_CONFIG_PACKAGE
            embedded.mkdir(parents=True)
            manifest = packages / "manifest.json"
            manifest.write_bytes(b'{"dependencies":{}}')
            with self.assertRaisesRegex(ValueError, "Unknown embedded URP Config"):
                accept.use_standard_urp_config(project)
            self.assertTrue(embedded.is_dir())
            self.assertEqual(manifest.read_bytes(), b'{"dependencies":{}}')

    def test_standard_final_670_uses_its_own_config_identity(self):
        profiles = accept.read(accept.HERE / "profiles.json")
        corpus = accept.select_profile(profiles, "UnityUpgrade", "6.7.0")
        standard = accept.original_project_profile(corpus)
        self.assertEqual((standard["unity"], standard["revision"]), ("6000.7.0f1", "ea2b73bb28cf"))
        self.assertEqual(standard["converterProfile"], "6000.7.0f1-URP17.7.0")
        self.assertEqual(standard["renderDependencies"][accept.URP_CONFIG_PACKAGE], accept.STANDARD_URP_CONFIG)
        self.assertEqual(corpus["renderDependencies"][accept.URP_CONFIG_PACKAGE]["sha256"], accept.LEGACY_URP_CONFIG_SHA)
        self.assertEqual(standard["representative"], accept.PROJECT_REPRESENTATIVE)

    def test_profiles_pinning_the_standard_config_replace_the_legacy_one_in_sample_copies(self):
        # サンプルの原本は古い URP Config を埋め込む。標準の構成を指す版は、写しの中で必ず置き換える。
        profiles = accept.read(accept.HERE / "profiles.json")
        entries = [profiles["OmniRelease"], profiles["UnityUpgrade"], *profiles["UnityUpgradeEnvironments"].values()]
        for profile in entries:
            pinned = profile["renderDependencies"][accept.URP_CONFIG_PACKAGE]["sha256"]
            with self.subTest(profile["environment"]):
                self.assertEqual(profile.get("replaceLegacyUrpConfig") is True, pinned != accept.LEGACY_URP_CONFIG_SHA)

    def test_671_uses_native_config_and_rejects_670_contents_with_same_urp_version(self):
        profiles = accept.read(accept.HERE / "profiles.json")
        current = accept.select_profile(profiles, "UnityUpgrade", "6.7.1")
        previous = accept.select_profile(profiles, "UnityUpgrade", "6.7.0")
        self.assertEqual(current["urp"], previous["urp"])
        self.assertEqual(current["renderDependencies"][accept.URP_CONFIG_PACKAGE], accept.STANDARD_URP_CONFIG)
        self.assertEqual(accept.original_project_profile(current)["converterProfile"], "6000.7.1f1-URP17.7.0")
        with self.assertRaisesRegex(ValueError, "URP contents differ"):
            accept.require_profile_urp_contents(current, previous["urpContentSha256"])

    def test_upgrade_selects_the_named_environment_without_changing_defaults(self):
        release = {"environment": "6.6.8"}
        default_upgrade = {"environment": "6.7.0b7"}
        patch_upgrade = {"environment": "6.6.9"}
        profiles = {"OmniRelease": release, "UnityUpgrade": default_upgrade,
                    "UnityUpgradeEnvironments": {"6.6.9": patch_upgrade}}
        self.assertIs(accept.select_profile(profiles, "OmniRelease"), release)
        self.assertIs(accept.select_profile(profiles, "UnityUpgrade"), default_upgrade)
        self.assertIs(accept.select_profile(profiles, "UnityUpgrade", "6.7.0b7"), default_upgrade)
        self.assertIs(accept.select_profile(profiles, "UnityUpgrade", "6.6.9"), patch_upgrade)
        for name, environment in (("OmniRelease", "6.6.9"), ("UnityUpgrade", "6.6.10")):
            with self.assertRaisesRegex(ValueError, "No registered"):
                accept.select_profile(profiles, name, environment)


class CompatibilityUiEvidenceTests(unittest.TestCase):
    def test_pinned_evidence_freezes_observations_and_rejects_writes_or_missing_media(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder).resolve()
            evidence_path = root / "observations.json"
            snapshot = {"project": str(root / "fixture"), "roots": list(ui_compatibility.PROJECT_ROOTS),
                        "treeSha256": "b" * 64}
            manifest = {"schemaVersion": 1, "packageSha256": GRASS_URP_SHA,
                        "editor": {"version": GRASS_PROFILE["unity"], "revision": GRASS_PROFILE["revision"]},
                        "inputRoute": "OS", "representativeSourceSha256": "c" * 64, "cases": {}}
            for name, (matches, reason) in ui_compatibility.CASES.items():
                files = {}
                for kind in ui_compatibility.ARTIFACTS:
                    file = root / (name + "-" + kind + ".json")
                    content = json.dumps(snapshot) if kind.startswith("assetSnapshot") else kind
                    if kind == "editorLog":
                        content = f"Initialize engine version: {GRASS_PROFILE['unity']} ({GRASS_PROFILE['revision']})\n"
                    file.write_text(content, encoding="utf-8")
                    files[kind] = {"path": file.name, "sha256": ui_compatibility.file_hash(file)}
                manifest["cases"][name] = {"matchCount": matches, "reason": reason, "action": "switch-to-logarithmic",
                                            "outcome": "BlockedBeforeAssetWrite", "displayedReason": "warning",
                                            "artifacts": files}
            run.write(evidence_path, manifest)
            _, digest, _ = ui_compatibility.load(evidence_path, GRASS_PROFILE, GRASS_URP_SHA, "c" * 64)
            frozen = ui_compatibility.archive(evidence_path, GRASS_PROFILE, GRASS_URP_SHA, "c" * 64, digest, root / "frozen")
            self.assertEqual(ui_compatibility.load(frozen, GRASS_PROFILE, GRASS_URP_SHA)[0]["cases"].keys(),
                             ui_compatibility.CASES.keys())
            with self.assertRaisesRegex(ValueError, "does not identify"):
                ui_compatibility.load(evidence_path, GRASS_PROFILE, GRASS_URP_SHA, "d" * 64)
            with self.assertRaisesRegex(ValueError, "candidate, Editor"):
                ui_compatibility.load(evidence_path, GRASS_PROFILE, "d" * 64)
            files = manifest["cases"]["multiple"]["artifacts"]
            screen = root / files["screen"]["path"]
            screen.write_text("changed", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "missing or changed: multiple/screen"):
                ui_compatibility.load(evidence_path, GRASS_PROFILE, GRASS_URP_SHA)
            screen.write_text("screen", encoding="utf-8")
            after = root / files["assetSnapshotAfter"]["path"]
            after.write_text(json.dumps({**snapshot, "treeSha256": "f" * 64}), encoding="utf-8")
            files["assetSnapshotAfter"]["sha256"] = ui_compatibility.file_hash(after)
            run.write(evidence_path, manifest)
            with self.assertRaisesRegex(ValueError, "identical asset state: multiple"):
                ui_compatibility.load(evidence_path, GRASS_PROFILE, GRASS_URP_SHA)
            after.write_text(json.dumps(snapshot), encoding="utf-8")
            files["assetSnapshotAfter"]["sha256"] = ui_compatibility.file_hash(after)
            log = root / files["editorLog"]["path"]
            log.write_text(f"Initialize engine version: {GRASS_PROFILE['unity']} (0123456789ab)\n", encoding="utf-8")
            files["editorLog"]["sha256"] = ui_compatibility.file_hash(log)
            run.write(evidence_path, manifest)
            with self.assertRaisesRegex(ValueError, "required revision: multiple"):
                ui_compatibility.load(evidence_path, GRASS_PROFILE, GRASS_URP_SHA)


class ReleaseEnvironmentTests(unittest.TestCase):
    def test_same_version_with_different_urp_bytes_is_rejected(self):
        profile = {"urp": "17.6.0", "urpContentSha256": GRASS_URP_SHA}
        accept.require_profile_urp_contents(profile, GRASS_URP_SHA)
        with self.assertRaisesRegex(ValueError, "URP contents differ from the release profile"):
            accept.require_profile_urp_contents(profile, "b" * 64)


def write_grass_profile_archive(package, entries):
    body = json.dumps({"schema": "grass-environment-v1", "profiles": entries}).encode()
    write_grass_catalog_archive(package, body)


def write_grass_catalog_archive(package, body):
    member = tarfile.TarInfo("package/Editor/Manager/NativeDraw/Grass/Data~/environment-profiles.json")
    member.size = len(body)
    with tarfile.open(package, "w:gz") as archive:
        archive.addfile(member, io.BytesIO(body))


class GrassQualificationTests(unittest.TestCase):
    def test_catalog_matches_manager_profile_count_limit(self):
        entries = [QUALIFIED_GRASS] + [
            {**QUALIFIED_GRASS, "id": f"unqualified-{index}", "qualified": False}
            for index in range(1427)
        ]
        with tempfile.TemporaryDirectory() as directory:
            package = Path(directory) / "Omni.tgz"
            write_grass_profile_archive(package, entries)
            accept.require_grass_environment_profile(package, GRASS_PROFILE, GRASS_URP_SHA)
            entries.append({**QUALIFIED_GRASS, "id": "over-limit", "qualified": False})
            write_grass_profile_archive(package, entries)
            worker = SimpleNamespace(package=package, profile=GRASS_PROFILE, inputs={"urpSha256": GRASS_URP_SHA},
                                     new_project=mock.Mock(side_effect=AssertionError("unexpected project creation")))
            with self.assertRaisesRegex(ValueError, "Grass environment profile catalog exceeds 1428 rows"):
                accept.Execution.sample(worker, Path(directory), "grass")
            worker.new_project.assert_not_called()

    def test_duplicate_catalog_properties_are_rejected_before_project_creation(self):
        row = json.dumps(QUALIFIED_GRASS).encode()
        catalog = b'{"schema":"grass-environment-v1","profiles":[' + row + b']}'
        duplicates = (
            catalog.replace(b'"qualified": true', b'"qualified": false, "qualified": true'),
            catalog.replace(b'"profiles":[', b'"profiles":[],"profiles":['),
        )
        with tempfile.TemporaryDirectory() as directory:
            package = Path(directory) / "Omni.tgz"
            worker = SimpleNamespace(package=package, profile=GRASS_PROFILE, inputs={"urpSha256": GRASS_URP_SHA},
                                     new_project=mock.Mock())
            for body in duplicates:
                with self.subTest(body=body):
                    write_grass_catalog_archive(package, body)
                    with self.assertRaisesRegex(ValueError, "duplicate property"):
                        accept.Execution.sample(worker, Path(directory), "grass")
                    worker.new_project.assert_not_called()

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

    def test_unavailable_stage_exits_with_unavailable_code(self):
        # DevelopmentDocs/Verification.md: Passed=0, Failed=1, Unavailable=2.
        def run_stage(stage):
            self.called.append(stage)
            return {"status": "Unavailable" if stage == "samples" else "Passed", "reason": "prerequisite missing"}

        self.assertEqual(accept.evaluate(self.report, accept.STAGES, run_stage, lambda: None), 2)
        self.assertEqual(self.called, ["environment", "shaders", "render", "samples"])
        self.assertEqual(self.report["stages"]["samples"]["status"], "Unavailable")
        self.assertEqual(self.report["stages"]["player"]["status"], "NotRun")

    def test_representative_attempts_are_appended_before_a_resume_overwrites_them(self):
        with tempfile.TemporaryDirectory() as folder:
            record = accept.representative_attempts(Path(folder), "grass")
            self.assertEqual(self.run_stages_recorded("shaders", record), 1)
            self.assertEqual(self.run_stages_recorded(None, record), 0)  # 再開。report は全て Passed になる。
            history = [(row["stage"], row["sample"], row["outcome"])
                       for row in accept.read(Path(folder) / "sample-attempts.json")]
            self.assertEqual(history, [("environment", "grass", "Passed"), ("shaders", "grass", "Failed"),
                                       ("shaders", "grass", "Passed"), ("render", "grass", "Passed")])
            self.assertIn("representative regression",
                          accept.read(Path(folder) / "sample-attempts.json")[1]["reason"])

    def run_stages_recorded(self, failure, record):
        def run_stage(stage):
            if stage == failure:
                raise RuntimeError("representative regression")
            return {"status": "Passed"}

        return accept.evaluate(self.report, accept.STAGES, run_stage, lambda: None, record)

    def test_lost_memory_protection_still_exits_as_failed(self):
        lease = accept.ActivityLease()
        lease.lost = "TimeoutExpired"
        guarded = accept.leased(lease, lambda stage: {"status": "Unavailable"})
        self.assertEqual(accept.evaluate(self.report, ("environment",), guarded, lambda: None), 1)
        self.assertEqual(self.report["stages"]["environment"]["status"], "Failed")

    def test_player_unavailable_keeps_its_reason_instead_of_failing(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            root = Path(folder).resolve()
            instance = object.__new__(accept.Execution)
            instance.run = root / "run"; instance.run.mkdir()
            instance.temp = root / "temp"; instance.temp.mkdir()
            instance.names = ["terrain"]
            accept.harness.write(instance.run / "report.json",
                                 {"stages": {"samples": {"evidence": str(root / "samples")}}})
            instance.player_sample = lambda run, name, proof: ("Unavailable", "Scene 0 capture is missing")
            report = instance.sample_stage("player")
            self.assertEqual(report["status"], "Unavailable")
            self.assertEqual(report["visual"]["terrain"]["reason"], "Scene 0 capture is missing")
            self.assertNotIn("failures", report)

    def test_omni_release_environment_requires_the_selected_urp_rule(self):
        def unique_properties(pairs):
            values = dict(pairs)
            self.assertEqual(len(pairs), len(values), "Duplicate property in acceptance profiles.json")
            return values

        profile = json.loads((accept.HERE / "profiles.json").read_text(encoding="utf-8-sig"),
                             object_pairs_hook=unique_properties)["OmniRelease"]
        worker = SimpleNamespace(profile=profile, inputs={"urpSha256": profile["urpContentSha256"]},
                                 run=Path("run"), new_project=mock.Mock(),
                                 install=mock.Mock(), unity=mock.Mock(), inspect_identity=mock.Mock(),
                                 passed=mock.Mock(return_value={"status": "Passed"}))
        worker.prepare_converter = accept.Execution.prepare_converter.__get__(worker)
        deployment = {"isolatedConverter": True, "activeConverterMvid": "1" * 32,
                      "converterDeploymentCommitted": True, "activeConverterProfile": profile["converterProfile"]}
        for observed, expected in (
            ({"selectedUrpRule": "Urp.17_7", "selectedUrpMatch": "InRange"}, "Passed"),
            ({}, "Failed"),
            ({"selectedUrpRule": "Urp.17_8", "selectedUrpMatch": "InRange"}, "Failed"),
            ({"selectedUrpRule": "Urp.17_7", "selectedUrpMatch": "RetiredOnly"}, "Failed"),
        ):
            with self.subTest(observed=observed):
                worker.inspect_identity.return_value = {"passed": True, **deployment, **observed}
                with mock.patch.object(accept.harness, "write") as write, \
                        mock.patch.object(accept, "verify_render_dependencies", return_value={}):
                    result = accept.Execution.stage(worker, "environment")
                self.assertEqual(result["status"], expected)
                if expected == "Failed":
                    self.assertIn("Urp.17_7", result["reason"])
                    write.assert_not_called()
                else:
                    write.assert_called_once()
                    self.assertEqual(write.call_args.args[0].name, "environment-identity.json")
                    self.assertEqual(write.call_args.args[1], worker.inputs)
        worker.inspect_identity.return_value = {"passed": True, **deployment,
                                               "activeConverterProfile": "6000.7.0f1-URP17.7.0"}
        with mock.patch.object(accept, "verify_render_dependencies", return_value={}):
            failure = accept.Execution.stage(worker, "environment")
        self.assertEqual(failure["status"], "Failed")
        self.assertIn("Expected a committed, loaded converter", failure["reason"])

    def test_render_dependency_requires_resolved_bytes_even_at_the_same_version(self):
        name = "com.unity.render-pipelines.core"
        with tempfile.TemporaryDirectory() as folder:
            package = Path(folder).resolve()
            source = package / "Shader.hlsl"
            source.write_bytes(b"original")
            resolved = {"name": name, "version": "17.6.0", "path": str(package)}
            expected = {name: {"version": "17.6.0", "sha256": accept.digest_tree(package)}}
            verified = accept.verify_render_dependencies(expected, [resolved])
            self.assertEqual(verified[name], {**expected[name], "path": str(package)})
            for entries in ([], [resolved, resolved], [{**resolved, "version": "17.7.0"}]):
                with self.assertRaisesRegex(RuntimeError, "Expected exactly one resolved"):
                    accept.verify_render_dependencies(expected, entries)
            source.write_bytes(b"changed")
            with self.assertRaisesRegex(RuntimeError, "contents differ"):
                accept.verify_render_dependencies(expected, [resolved])

    def test_retry_skips_verified_pass_and_retries_failure(self):
        self.run_stages("shaders")
        self.called.clear()
        self.assertEqual(self.run_stages(), 0)
        self.assertEqual(self.called, list(accept.STAGES[1:]))

    def test_upgrade_rejects_an_uncommitted_or_wrong_converter(self):
        stock_profile = "6000.6.9f1-URP17.6.0"
        corpus_profile = stock_profile + "@" + "a" * 64
        worker = SimpleNamespace(profile={"compatibility": True, "unity": "6000.6.9f1", "urp": "17.6.0",
                                           "representative": "grass", "converterProfile": corpus_profile},
                                 run=Path("run"), new_project=mock.Mock(),
                                 install=mock.Mock(), unity=mock.Mock(), inspect_identity=mock.Mock(), inputs={})
        worker.prepare_converter = accept.Execution.prepare_converter.__get__(worker)
        good = {"passed": True, "isolatedConverter": True, "converterDeploymentCommitted": True,
                "activeConverterProfile": corpus_profile, "activeConverterMvid": "1" * 32}
        for override, expected in (
            ({"converterDeploymentCommitted": False}, "Expected a committed"),
            ({"activeConverterProfile": "6000.6.8f1-URP17.6.0"}, "Expected a committed"),
            ({"activeConverterProfile": stock_profile}, "Expected a committed"),
            ({"activeConverterMvid": "not-an-mvid"}, "Expected a committed"),
            ({"activeConverterMvid": 123}, "Expected a committed"),
            ({}, "Manager UI evidence is required"),
        ):
            with self.subTest(override=override):
                worker.inspect_identity.return_value = {**good, **override}
                result = accept.Execution.stage(worker, "environment")
                self.assertEqual(result["status"], "Failed")
                self.assertIn(expected, result["reason"])
        worker.config = {"compatibilityUiEvidence": Path("observations.json")}
        worker.inputs = {"compatibilityUiEvidenceSha256": "2" * 64, "packageSha256": "3" * 64,
                         "sources": {"grass": {"sha256": "4" * 64}}, "urpSha256": "5" * 64,
                         "compatibilityUiRepresentativeSha256": "6" * 64}
        worker.passed = mock.Mock(return_value={"status": "Passed"})
        worker.inspect_identity.return_value = good
        with mock.patch.object(ui_compatibility, "archive") as archive, mock.patch.object(accept.harness, "write"):
            self.assertEqual(accept.Execution.stage(worker, "environment")["status"], "Passed")
        self.assertEqual(archive.call_args.args[2:5], ("3" * 64, "6" * 64, "2" * 64))

    def test_representative_shaders_and_render_require_the_pinned_converter_in_each_editor(self):
        expected = "6000.6.9f1-URP17.6.0@" + "a" * 64
        worker = SimpleNamespace(profile={"compatibility": True, "converterProfile": expected,
                                           "representative": "grass"},
                                 run=Path("run"), new_project=mock.Mock(), install=mock.Mock(),
                                 unity=mock.Mock(), inspect_identity=mock.Mock(),
                                 passed=mock.Mock(return_value={"status": "Passed"}))
        worker.prepare_converter = accept.Execution.prepare_converter.__get__(worker)
        healthy = {"passed": True, "isolatedConverter": True, "converterDeploymentCommitted": True,
                   "activeConverterProfile": expected, "activeConverterMvid": "1" * 32}
        for stage in ("shaders", "render"):
            for active in (expected, expected.split("@")[0]):
                with self.subTest(stage=stage, converter=active), \
                        mock.patch.object(accept.issue_cases, "entries", return_value=[]) as replay:
                    worker.inspect_identity.side_effect = [healthy, {**healthy, "activeConverterProfile": active}]
                    worker.unity.reset_mock()
                    result = accept.Execution.stage(worker, stage)
                    self.assertEqual(worker.unity.call_args_list[0].args[3:5],
                                     ("prepare-converter", "RepresentativeAcceptance.PrepareConverter"))
                    self.assertEqual(worker.unity.call_args.args[-1], ("-acceptanceConverterProfile", expected))
                    self.assertEqual(result["status"], "Passed" if active == expected else "Failed")
                    self.assertEqual(replay.called, stage == "render" and active == expected)

    def test_sample_prepares_only_after_recording_the_installed_baseline(self):
        phases = []
        converter = "6000.6.9f1-URP17.6.0@" + "a" * 64
        converter_args = ("-acceptanceConverterProfile", converter)

        def unity(run, name, project, step, method, args):
            phases.append(step)
            self.assertEqual(args, converter_args if step == "convert" else ())
            if step == "convert":
                raise RuntimeError("stop before render fixtures")

        def prepare(*_):
            phases.append("prepare")
            return converter_args

        worker = SimpleNamespace(profile={"converterProfile": converter}, config={}, inputs={}, new_project=lambda *_: Path("project"),
                                 install=lambda *_: phases.append("import"), unity=unity,
                                 prepare_converter=mock.Mock(side_effect=prepare),
                                 sample_runner=SimpleNamespace(inspect_stage=lambda *_: "Passed"),
                                 inspect_identity=lambda *_: phases.append("observed"))
        with mock.patch.object(accept, "snapshot_build_settings"), \
                self.assertRaisesRegex(RuntimeError, "stop before render fixtures"):
            accept.Execution.sample(worker, Path("run"), "base")
        self.assertEqual(phases, ["baseline", "observed", "import", "installed", "observed", "prepare", "convert"])
        self.assertEqual(worker.prepare_converter.call_args.args[-1], converter)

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
                               sha256="a" * 64, samples=None, full=True, corpus_projects=True,
                               resume=True, stop_after="shaders")
        worker = accept.worker_arguments(args)
        self.assertIn("--resume", worker)
        self.assertIn("--full", worker)
        self.assertIn("--corpus-projects", worker)
        self.assertEqual(worker[worker.index("--stop-after") + 1], "shaders")

    def test_worker_receives_the_selected_environment(self):
        args = SimpleNamespace(profile="UnityUpgrade", environment="6.6.9", config=Path("config.json"),
                               run_id="run-1", sha256="a" * 64, samples=None,
                               full=True, resume=False, stop_after=None)
        worker = accept.worker_arguments(args)
        self.assertEqual(worker[worker.index("--environment") + 1], "6.6.9")

    def test_vfx_batch_stage_uses_sample_report_without_a_passed_field(self):
        scene = "Assets/Exhibit.unity"
        report = {"step": "baseline", "errors": [], "scenes": [{"path": scene, "exclusion": ""}]}
        accept.validate_vfx_batch_stage(report, "baseline", scene)
        for changed in ({"step": "convert"}, {"errors": ["script error"]}, {"scenes": []}):
            with self.subTest(changed=changed), self.assertRaisesRegex(RuntimeError, "baseline"):
                accept.validate_vfx_batch_stage({**report, **changed}, "baseline", scene)

    def test_qualification_passes_only_the_distinct_preparation_flag_and_keeps_its_own_evidence(self):
        converter = "6000.6.9f1-URP17.6.0@" + "a" * 64
        worker = SimpleNamespace(profile={"compatibility": True, "converterProfile": converter,
                                          "representative": "grass"}, inputs={"urpSha256": "b" * 64},
                                 args=SimpleNamespace(qualify_converter=True), run=Path("run"),
                                 new_project=mock.Mock(), install=mock.Mock(), unity=mock.Mock(),
                                 inspect_identity=mock.Mock(return_value={"passed": True, "isolatedConverter": True,
                                     "converterDeploymentCommitted": True, "activeConverterMvid": "1" * 32,
                                     "activeConverterProfile": converter}),
                                 passed=mock.Mock(return_value={"status": "Passed"}))
        worker.prepare_converter = accept.Execution.prepare_converter.__get__(worker)
        with mock.patch.object(accept.harness, "write") as write, mock.patch.object(ui_compatibility, "archive") as archive:
            self.assertEqual(accept.Execution.stage(worker, "environment")["status"], "Passed")
        self.assertEqual(worker.unity.call_args_list[0].args[-1],
                         ("-acceptanceConverterProfile", converter, "-acceptanceQualification"))
        self.assertEqual(write.call_args_list[0].args[0].name, "qualification-mode.json")
        self.assertIs(write.call_args_list[0].args[1]["formalAcceptance"], False)
        archive.assert_not_called()



class MaterialRestorationTests(unittest.TestCase):
    def test_material_slot_swap_is_rejected_even_when_scene_material_set_matches(self):
        scene = {"path": "scene", "materials": ["a", "b"]}
        installed = {"scenes": [{**scene, "materialBindings": ["renderer|a|b", "terrain|b"]}]}
        unchanged = {"scenes": [{**scene, "materialBindings": ["terrain|b", "renderer|a|b"]}]}
        accept.verify_restored_materials(installed, unchanged)
        swapped = {"scenes": [{**scene, "materialBindings": ["renderer|b|a", "terrain|b"]}]}
        with self.assertRaisesRegex(RuntimeError, "Restored material bindings differ"):
            accept.verify_restored_materials(installed, swapped)

    def test_missing_material_binding_observations_are_rejected_when_required(self):
        report = {"scenes": [{"path": "scene", "materials": []}]}
        with self.assertRaisesRegex(ValueError, "Missing material bindings"):
            accept.verify_restored_materials(report, report, require_bindings=True)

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
            return {"scenes": [{"path": "scene", "materials": [], "materialBindings": []}]}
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
            run.write(directory / "prepare-converter.process.json", receipt)
            self.assertEqual(progress.summarize(root)["remaining"]["medianSampleSeconds"], 50.0)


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

    def test_worker_receives_near_view_request_independently_of_its_environment(self):
        args = SimpleNamespace(profile="OmniRelease", config=Path("c.json"), run_id="r", sha256="a" * 64,
                               samples=["grass"], full=False, resume=False, stop_after=None,
                               with_player=True, grass_near_view=True)
        with mock.patch.dict(os.environ, {accept.GRASS_NEAR_VIEW_VARIABLE: "0"}):
            self.assertIn("--grass-near-view", accept.worker_arguments(args))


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
        accept.harness.write(result / "build.json", {"result": "Succeeded", "errors": 0, "scenes": scenes,
                                                     "target": "StandaloneWindows64", "unity": PLAYER_ENVIRONMENT["unity"]})
        accept.harness.write(output / "process.json", {"exitCode": 0})
        accept.harness.write(output / "completed.json", {"sceneCount": len(scenes), "failedScenes": 0,
                                                          "environment": PLAYER_ENVIRONMENT})
        for index, scene in enumerate(scenes):
            camera = cameras[index]
            accept.harness.write(output / f"scene-{index}.camera.json",
                                 {"scene": scene, "camera": camera, "expectedNoCamera": not camera and scene in expected})
            (output / f"scene-{index}.errors.txt").write_text((errors or {}).get(scene, ""), encoding="utf-8")
            if camera:
                (output / f"scene-{index}.png").write_bytes(b"png")
        return accept.inspect_player(result, "build", set(expected), expected_unity=PLAYER_ENVIRONMENT["unity"])

    def test_diagnostic_player_uses_its_own_build_method_and_receipt(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            stage = "build-authored-queues"
            directory = root / "results/fantasy"
            accept.harness.write(directory / f"{stage}-player/process.json", {"exitCode": 0})
            execution = SimpleNamespace(lease=None, config={}, profile={"unity": PLAYER_ENVIRONMENT["unity"]},
                                        temp=root, unity=mock.Mock())
            with (mock.patch.object(accept, "memory_ready"), mock.patch.object(accept.harness, "player") as launch,
                  mock.patch.object(accept, "check_process_isolation"),
                  mock.patch.object(accept, "inspect_player", return_value=("Passed", "Captured"))):
                outcome = accept.Execution.build_player(execution, root, "fantasy", root, step=stage,
                                                        build_method="Probe.Build", build_args=("-probe", "1"))
            self.assertEqual(outcome, ("Passed", "Captured"))
            execution.unity.assert_called_once_with(root, "fantasy", root, stage, "Probe.Build",
                                                   ("-acceptanceBuildOrder", "authored", "-probe", "1"))
            launch.assert_called_once_with(root, "fantasy", root, stage, temp_root=root, render_frames=False)
            self.assertTrue((directory / f"{stage}-player-check.json").is_file())
            self.assertFalse((directory / "standard-player-check.json").exists())

    def test_player_checks_the_clock_for_the_selected_camera(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.player(folder, ["Assets/Main.unity"], ["Main Camera"])

            def inspect():
                return accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                             require_clock=True)[0]

            path = root / "build-player/scene-0.clock.json"
            self.assertEqual(inspect(), "Unavailable")
            clock = {"stage": "player", "file": "scene-0.png", "camera": "Main Camera", "seconds": 1.0,
                     "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1}
            run.write(path, clock)
            self.assertEqual(inspect(), "Passed")
            run.write(path, {**clock, "camera": "Other Camera"})
            self.assertEqual(inspect(), "Unavailable")

    def test_fantasy_vfx_player_requires_the_camera_mode_during_rendering(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = accept.sample_visual.FANTASY_VFX_TEST_SCENE
            self.player(folder, [scene], ["Main Camera"])
            build = root / "build.json"
            report = accept.read(build)
            path = root / "build-player/scene-0.clock.json"
            clock = {"stage": "player", "file": "scene-0.png", "camera": "Main Camera", "seconds": 1.0,
                     "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1}

            for radial in (True, False):
                run.write(build, {**report, "radialPreparation": radial})
                for fields, expected in (({}, "Unavailable"),
                                         ({"radialCameraObserved": False, "radialCameraEnabled": radial}, "Unavailable"),
                                         ({"radialCameraObserved": True, "radialCameraEnabled": not radial}, "Failed"),
                                         ({"radialCameraObserved": True, "radialCameraEnabled": radial}, "Passed")):
                    with self.subTest(radial=radial, fields=fields):
                        run.write(path, {**clock, **fields})
                        outcome, _ = accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                                           require_clock=True)
                        self.assertEqual(outcome, expected)

    def test_formal_fantasy_player_requires_a_working_visible_floor(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = accept.sample_visual.FANTASY_VFX_TEST_SCENE
            self.assertEqual(self.player(folder, [scene], ["Main Camera"])[0], "Passed")
            output = root / "build-player"
            proof = {}

            def inspect():
                outcome, reason = accept.inspect_player(root, "build", (), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                                        require_fantasy_floor=True, scene_evidence=proof)
                self.assertEqual((proof[scene]["index"], proof[scene]["outcome"]), (0, outcome))
                if outcome != "Passed":
                    self.assertEqual(proof[scene]["reason"], reason)
                return outcome, reason

            self.assertEqual(inspect()[0], "Unavailable")
            floor_path = output / "scene-0-floor.json"
            floor = {"renderer": "Plane", "mesh": "Plane", "forceRenderingOffRestored": True,
                     "materials": [{"name": "", "shader": "", "shaderSupported": False, "passCount": 0}]}
            run.write(floor_path, floor)
            self.assertEqual(inspect(), ("Unavailable", "Fantasy VFXTestScene floor has no usable rendered material"))
            floor["materials"] = [{"name": "Floor", "shader": "URP/Lit", "shaderSupported": True, "passCount": 1}]
            run.write(floor_path, floor)
            visible = (1280, 720, bytes([150, 160, 170]) * (1280 * 720))
            hidden = (1280, 720, bytes(1280 * 720 * 3))
            frames = {output / "scene-0.png": visible}
            for condition, frame in (("visible", visible), ("hidden", hidden), ("restored", visible)):
                image = output / f"scene-0-floor-{condition}.png"
                run.write(image.with_suffix(".clock.json"), {"stage": condition, "file": image.name,
                          "camera": "Main Camera", "seconds": 1.0, "previousSeconds": 1 - 1 / 60,
                          "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1})
                frames[image] = frame
            with mock.patch.object(accept.sample_visual, "decode_png", side_effect=frames.__getitem__):
                self.assertEqual(inspect()[0], "Passed")
                frames[output / "scene-0.png"] = hidden
                self.assertEqual(inspect()[0], "Unavailable")
                frames[output / "scene-0.png"] = visible
                frames[output / "scene-0-floor-restored.png"] = hidden
                self.assertEqual(inspect()[0], "Failed")
                frames[output / "scene-0-floor-restored.png"] = visible
                frames[output / "scene-0-floor-hidden.png"] = visible
                self.assertEqual(inspect()[0], "Failed")

    def test_known_fantasy_floor_is_unavailable_without_hiding_camera_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = accept.sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE
            self.player(folder, [scene], ["Main Camera"])
            build = root / "build.json"
            run.write(build, {**accept.read(build), "radialPreparation": True})
            output = root / "build-player"
            clock_path = output / "scene-0.clock.json"
            clock = {"stage": "player", "file": "scene-0.png", "camera": "Main Camera", "seconds": 1.0,
                     "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1,
                     "radialCameraObserved": True, "radialCameraEnabled": True}
            run.write(clock_path, clock)
            floor_path = output / "scene-0-floor.json"
            floor = {"renderer": "Plane", "mesh": "Plane", "forceRenderingOffRestored": True,
                     "materials": [{"name": "", "shader": "", "shaderSupported": False, "passCount": 0}]}
            source = accept.KNOWN_FANTASY_FLOOR_SOURCES[scene]
            observations = {}

            def inspect(material_source=source):
                return accept.inspect_player(root, "build", (), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                             require_clock=True, require_fantasy_floor=True,
                                             fantasy_floor_source=material_source, scene_evidence=observations)[0]

            self.assertEqual(inspect(), "Unavailable")
            run.write(floor_path, floor)
            self.assertEqual(inspect({**source, "sha256": "0" * 64}), "Unavailable")
            self.assertEqual(inspect(), "Passed")
            self.assertEqual(observations[scene]["floor"]["outcome"], "Unavailable")
            self.assertEqual(observations[scene]["floor"]["source"], source)
            self.assertEqual(inspect(accept.REPAIRED_FANTASY_ORIGINAL_FLOOR_SOURCE), "Passed")
            self.assertEqual(inspect(accept.KNOWN_FANTASY_FLOOR_SOURCE), "Unavailable")
            run.write(clock_path, {**clock, "radialCameraEnabled": False})
            self.assertEqual(inspect(), "Failed")
            run.write(clock_path, clock)
            run.write(floor_path, {**floor, "forceRenderingOffRestored": False})
            self.assertEqual(inspect(), "Failed")

    def test_known_fantasy_floor_source_requires_the_pinned_scene_and_absent_material_guid(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            source = accept.KNOWN_FANTASY_FLOOR_SOURCE
            scene = root / source["scene"]
            scene.parent.mkdir(parents=True)
            scene.write_text("fixture", encoding="utf-8")
            self.assertIsNone(accept.known_fantasy_floor_source(root))
            with mock.patch.object(accept.harness, "sha", return_value=source["sha256"]):
                self.assertEqual(accept.known_fantasy_floor_source(root), source)
                scene.with_suffix(".mat.meta").write_text(f"guid: {source['materialGuid']}\n", encoding="utf-8")
                self.assertIsNone(accept.known_fantasy_floor_source(root))

    def test_repaired_original_fantasy_floor_requires_its_pinned_scene(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            source = accept.REPAIRED_FANTASY_ORIGINAL_FLOOR_SOURCE
            scene = root / source["scene"]
            scene.parent.mkdir(parents=True)
            scene.write_text("fixture", encoding="utf-8")
            with mock.patch.object(accept.harness, "sha", return_value=source["sha256"]):
                self.assertEqual(accept.known_fantasy_floor_source(root), source)

    def test_fog_player_pair_requires_the_rendered_overlay_in_both_modes(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scenes = [accept.sample_visual.URP_FOG_SAMPLE_SCENE, "Assets/URPFog/Scenes/TransparentScene.unity"]
            camera = "Main Camera"
            for step, radial in (("build-standard", False), ("build", True)):
                run.write(root / (step + ".json"), {"scenes": scenes})
                output = root / (step + "-player")
                for index, scene in enumerate(scenes):
                    prefix = output / f"scene-{index}"
                    run.write(prefix.with_suffix(".camera.json"), {"scene": scene, "camera": camera})
                    run.write(prefix.with_suffix(".fog.json"), {"scene": scene, "radialCamera": radial,
                              "renderedCameras": [camera, "Overlay Camera"] if index == 1 else [camera],
                              "targetsRestored": True})
                    run.write(prefix.with_suffix(".clock.json"), {"stage": "player", "file": prefix.name + ".png",
                              "camera": camera, "seconds": 1.0, "previousSeconds": 1 - 1 / 60,
                              "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1})
                    if index == 1:
                        run.write(output / f"{prefix.name}-fog-overlay.json", {
                            "baseOnlyCameras": [camera], "restoredCameras": [camera, "Overlay Camera"],
                            "restoredStackAndTargets": True})
                        for condition in ("base-only", "overlay-restored"):
                            image = output / f"{prefix.name}-fog-{condition}.png"
                            run.write(image.with_suffix(".clock.json"), {
                                **accept.read(prefix.with_suffix(".clock.json")), "stage": condition, "file": image.name})
            pixels = bytes(640 * 360 * 3)
            overlay_absent = bytes([20] * 3) + pixels[3:]

            def decode_control(path):
                return 640, 360, overlay_absent if path.stem.endswith("-base-only") else pixels

            with mock.patch.object(accept.sample_visual, "decode_png", side_effect=decode_control):
                verdict = accept.compare_fog_player_pair(root)
                self.assertEqual(verdict["outcome"], "Passed", verdict["reason"])
                self.assertEqual(verdict["rows"][1]["overlayControls"]["build"]["contributionPixels"], 1)
                receipt = root / "build-player/scene-1.fog.json"
                correct = accept.read(receipt)
                for change in ({"renderedCameras": [camera]}, {"targetsRestored": False}, {"radialCamera": False}):
                    with self.subTest(change=change):
                        run.write(receipt, {**correct, **change})
                        self.assertNotEqual(accept.compare_fog_player_pair(root)["outcome"], "Passed")
                run.write(receipt, correct)
                for index in range(len(scenes)):
                    with self.subTest(missingFogReceipt=scenes[index]):
                        missing = root / f"build-player/scene-{index}.fog.json"
                        payload = missing.read_bytes()
                        missing.unlink()
                        verdict = accept.compare_fog_player_pair(root)
                        missing.write_bytes(payload)
                        rows = {row["scene"]: row for row in verdict["rows"]}
                        self.assertEqual(verdict["outcome"], "Unavailable")
                        self.assertEqual(set(rows), set(scenes))
                        self.assertEqual(rows[scenes[index]]["outcome"], "Unavailable")
                        self.assertIn(missing.name, rows[scenes[index]]["reason"])
                        self.assertNotIn("differentPixels", rows[scenes[index]])
                        self.assertTrue(rows[scenes[1 - index]]["passed"])
            with mock.patch.object(accept.sample_visual, "decode_png", return_value=(640, 360, pixels)):
                verdict = accept.compare_fog_player_pair(root)
                self.assertEqual(verdict["outcome"], "Failed")
                self.assertEqual(verdict["rows"][1]["overlayControls"]["build-standard"]["contributionPixels"], 0)
            start = 25 * 640 * 3
            single_row = pixels[:start] + bytes([20]) * (300 * 3) + pixels[start + 300 * 3:]
            for index, outcome in ((0, "Passed"), (1, "Failed")):
                with self.subTest(scene=scenes[index]):
                    def decode(path):
                        observed = path.parent.name == "build-player" and path.stem == f"scene-{index}"
                        return (640, 360, single_row) if observed else decode_control(path)

                    with mock.patch.object(accept.sample_visual, "decode_png", side_effect=decode):
                        verdict = accept.compare_fog_player_pair(root)
                    self.assertEqual(verdict["outcome"], outcome, verdict["reason"])
                    self.assertEqual(verdict["rows"][index]["differentPixels"], 300)
            for standard, radial in ((list(reversed(scenes)), scenes), (None, None)):
                with self.subTest(standard=standard, radial=radial):
                    run.write(root / "build-standard.json", {"scenes": standard})
                    run.write(root / "build.json", {"scenes": radial})
                    verdict = accept.compare_fog_player_pair(root)
                    self.assertEqual(verdict["outcome"], "Unavailable")
                    self.assertIn("both authored scenes in the same order", verdict["reason"])
                    self.assertEqual(verdict["rows"], [])

    def test_water_pair_checks_fixed_clock_for_every_control_in_each_player(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = accept.sample_visual.WATER_SCENE
            camera = "Water Camera"
            for step, radial in (("build-standard", False), ("build", True)):
                run.write(root / (step + ".json"), {"scenes": [scene]})
                output = root / (step + "-player")
                run.write(output / "scene-0-water.json", {"scene": scene, "camera": camera,
                          "radialCamera": radial, "shaderTimeSeconds": 1})
                for control in accept.sample_visual.WATER_CONTROLS:
                    run.write(output / f"scene-0-water-{control}.clock.json",
                              {"stage": control, "file": f"scene-0-water-{control}.png", "camera": camera,
                               "seconds": 1, "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60,
                               "beforeShadows": 1, "afterShadows": 1})

            with mock.patch.object(accept.sample_visual, "compare_water_controls",
                                   return_value={"outcome": "Passed"}) as compare:
                self.assertEqual(accept.compare_water_player_pair(root)["outcome"], "Passed")
                self.assertEqual(compare.call_count, 1)
                for step in ("build-standard", "build"):
                    for control in accept.sample_visual.WATER_CONTROLS:
                        receipt = root / (step + "-player") / f"scene-0-water-{control}.clock.json"
                        correct = accept.read(receipt)
                        for change in (None, {"camera": "Other Camera"}, {"stage": "wrong"},
                                       {"file": "other.png"}, {"seconds": 2}, {"afterShadows": 0}):
                            with self.subTest(step=step, control=control, change=change):
                                if change is None:
                                    receipt.unlink()
                                else:
                                    run.write(receipt, {**correct, **change})
                                outcome = accept.compare_water_player_pair(root)
                                run.write(receipt, correct)
                                self.assertEqual(outcome["outcome"], "Unavailable")
                                self.assertIn(control, outcome["reason"])
                self.assertEqual(compare.call_count, 1)

    def test_vfx_player_needs_visible_and_restorable_particles_at_fixed_time(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = accept.sample_visual.VFX_LEARNING_SCENE
            camera = "Main Camera"
            output = root / "build-player"
            phases = {"shown": 120, "shown-repeat": 120, "hidden": 0, "hidden-repeat": 0,
                      "restored-transition": 0, "restored": 120}
            self.player(folder, [scene], [camera])

            def save_clock(path, stage, file, seconds=1.0):
                run.write(path, {"stage": stage, "file": file, "camera": camera, "seconds": seconds,
                                 "previousSeconds": seconds - 1 / 60, "deltaSeconds": 1 / 60,
                                 "beforeShadows": 1, "afterShadows": 1})

            def inspect(values=phases):
                def pixels(path):
                    phase = path.stem.removeprefix("scene-0-vfx-")
                    return 1, 1, bytes((values[phase],) * 3)
                with mock.patch.object(accept.sample_visual, "decode_png", side_effect=pixels):
                    return accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                                 require_clock=True)

            save_clock(output / "scene-0.clock.json", "player", "scene-0.png")
            self.assertEqual(inspect()[0], "Unavailable")
            receipt = {"scene": scene, "camera": camera, "radial": True, "graphCount": 2,
                       "frameParticleCounts": [50] * 6, "simulationSeconds": 1, "taaHistoryReset": True}
            run.write(output / "scene-0-vfx.json", receipt)
            for phase in phases:
                save_clock(output / f"scene-0-vfx-{phase}.clock.json", phase, f"scene-0-vfx-{phase}.png")
            self.assertEqual(inspect()[0], "Passed")
            self.assertEqual(inspect(dict.fromkeys(phases, 120))[0], "Failed")
            self.assertEqual(inspect({**phases, "restored": 0})[0], "Unavailable")
            run.write(output / "scene-0-vfx.json", {**receipt, "frameParticleCounts": [0] * 6})
            self.assertEqual(inspect()[0], "Unavailable")
            run.write(output / "scene-0-vfx.json", receipt)
            save_clock(output / "scene-0-vfx-hidden.clock.json", "hidden", "scene-0-vfx-hidden.png", seconds=2)
            self.assertEqual(inspect()[0], "Unavailable")

    def test_standard_brg_requires_fresh_visible_packets_from_the_captured_view(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertEqual(self.player(folder, ["Assets/Main.unity"], ["Main"])[0], "Passed")
            for suffix in (".process.json", ".json", "-player"):
                (root / ("build" + suffix)).rename(root / ("build-standard" + suffix))
            build = root / "build-standard.json"
            packet = root / "build-standard-player/scene-0.brg.json"
            record = dict(accept.read(build), radialPreparation=False, standardBrgRequested="on")
            run.write(build, record)

            def inspect(mode="on"):
                return accept.inspect_player(root, "build-standard", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                             standard_brg=mode)[0]

            self.assertEqual(inspect(), "Unavailable")
            before = dict(camera="Main", view="10001", frame=150, generation=7, active=True, owned=6,
                          packet=True, sequence=20, visible=4, commands=2)
            after = dict(before, sequence=21)
            run.write(packet, dict(expected="on", before=before, after=after))
            renderers = packet.with_name("scene-0.brg-renderers.jsonl")
            self.assertEqual(inspect(), "Unavailable")
            rows = [dict(entity=str(i), slot=i, generation=1, registered=True, forceRenderingOff=True,
                         path=f"Mesh[{i}]", residentEnabled=i != 1) for i in range(1, 7)]

            def write_rows(items):
                renderers.write_text("".join(json.dumps(row) + "\n" for row in items), encoding="utf-8")

            for change in (dict(forceRenderingOff=False), dict(registered=False), dict(generation=0),
                           dict(entity="2"), dict(slot=2)):
                with self.subTest(change=change):
                    write_rows([{**rows[0], **change}, *rows[1:]])
                    self.assertEqual(inspect(), "Failed")
            write_rows(rows[:-1])
            self.assertEqual(inspect(), "Failed")
            write_rows(rows)
            self.assertEqual(inspect(), "Passed")
            for change in (dict(sequence=20), dict(generation=8), dict(view="10002"), dict(camera="Overlay"),
                           dict(frame=151), dict(owned=0), dict(visible=0), dict(commands=0), dict(packet=False)):
                with self.subTest(change=change):
                    run.write(packet, dict(expected="on", before=before, after={**after, **change}))
                    self.assertNotEqual(inspect(), "Passed")
            off = dict(before, active=False, owned=0, packet=False, sequence=0, visible=0, commands=0)
            run.write(packet, dict(expected="off", before=off, after=off))
            self.assertEqual(inspect("off"), "Failed")
            run.write(build, dict(record, standardBrgRequested="off"))
            self.assertEqual(inspect("off"), "Failed")
            write_rows([])
            self.assertEqual(inspect("off"), "Passed")
            run.write(packet, dict(expected="off", before=before, after=off))
            self.assertEqual(inspect("off"), "Failed")
            run.write(build, dict(record, radialPreparation=True))
            run.write(packet, dict(expected="on", before=before, after=after))
            self.assertEqual(inspect(), "Failed")

    def test_player_environment_is_observed_in_the_running_player(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertEqual(self.player(folder, ["Assets/Main.unity"], ["Main Camera"])[0], "Passed")
            path = root / "build-player/completed.json"
            completed = accept.read(path)

            def inspect():
                return accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"])[0]

            for override in ({"architecture": "Arm64"}, {"graphicsApi": "Direct3D11"},
                             {"scriptingBackend": "IL2CPP"}, {"platform": "LinuxPlayer"}, {"unity": "6000.6.6f1"}):
                with self.subTest(override=override):
                    run.write(path, {**completed, "environment": {**PLAYER_ENVIRONMENT, **override}})
                    self.assertEqual(inspect(), "Failed")
            run.write(path, {**completed, "environment": {}})
            self.assertEqual(inspect(), "Unavailable")
            run.write(path, {**completed, "environment": {**PLAYER_ENVIRONMENT, "unity": "6000.6.6f1"}})
            build_path = root / "build.json"
            run.write(build_path, {**accept.read(build_path), "unity": "6000.6.6f1"})
            self.assertEqual(inspect(), "Failed")

    def test_player_retains_individual_results_after_a_scene_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scenes = ["Assets/First.unity", "Assets/Failed.unity", "Assets/Last.unity"]
            self.player(folder, scenes, ["Main Camera"] * 3)
            output = root / "build-player"
            # A scene-load failure can be recorded before a capture camera exists.
            (output / "scene-1.camera.json").unlink()
            (output / "scene-1.errors.txt").write_text("Loaded the wrong scene.", encoding="utf-8")
            (output / "scene-2.png").unlink()
            completed = accept.read(output / "completed.json")
            run.write(output / "completed.json", {**completed, "failedScenes": 1})
            run.write(output / "process.json", {"exitCode": 1})
            evidence = {}
            result = accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                           scene_evidence=evidence)
            self.assertEqual(result[0], "Failed")
            self.assertEqual({scene: record["outcome"] for scene, record in evidence.items()},
                             dict(zip(scenes, ("Passed", "Failed", "Unavailable"), strict=True)))
            self.assertIn("Loaded the wrong scene", evidence[scenes[1]]["reason"])
            self.assertEqual(evidence[scenes[2]]["index"], 2)
            run.write(output / "completed.json", {**completed, "environment": {}})
            evidence.clear()
            accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"], scene_evidence=evidence)
            self.assertFalse(evidence)

    def test_grass_requires_visible_body_shadow_and_restored_state(self):
        scene = "Assets/Grass.unity"
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertEqual(self.player(folder, [scene], ["Main Camera"])[0], "Passed")
            def inspect():
                return accept.inspect_player(root, "build", set(), expected_unity=PLAYER_ENVIRONMENT["unity"],
                                             require_grass=True)[0]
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
                self.assertEqual(accept.compare_grass_player_pair(root, near_view=True)["outcome"], "Unavailable")
                for step in ("build-standard", "build"):
                    run.write(root / (step + "-player") / "scene-0.grass-near-controls.json",
                              {"scene": scene, "camera": "Main Camera", "captureState": [1, 0.8, 3]})
                self.assertEqual(accept.compare_grass_player_pair(root, near_view=True)["outcome"], "Passed")
            def pixels(path):
                return white if path.parent.name == "build-player" and path.name.endswith("-on.png") else black
            with mock.patch.object(accept.sample_visual, "decode_png", side_effect=pixels):
                result = accept.compare_grass_player_pair(root)
                self.assertEqual(result["outcome"], "Failed")
                self.assertEqual(result["differentFractions"], {"on": 1.0, "shadow-off": 0.0, "grass-off": 0.0})
            run.write(root / "build-player/scene-0.grass-controls.json",
                      {"scene": scene, "camera": "Main Camera", "captureState": [1, 2, 4]})
            self.assertEqual(accept.compare_grass_player_pair(root)["outcome"], "Unavailable")

    def test_grass_pair_uses_render_time_aspect_for_each_control(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = "Assets/Grass.unity"
            phases = ("on", "repeat", "shadow-off", "grass-off", "return")
            for step, radial in (("build-standard", False), ("build", True)):
                run.write(root / (step + ".json"), {"scenes": [scene], "radialPreparation": radial})

            def save(step, aspect, far, *, shadow_off=None):
                run.write(root / (step + "-player") / "scene-0.grass-controls.json", {
                    "scene": scene, "camera": "Main Camera", "captureState": {"aspect": 4 / 3},
                    "shadowStates": [{"phase": phase, "cameraFar": far,
                                      "cameraAspect": shadow_off if phase == "shadow-off" and shadow_off is not None else aspect}
                                     for phase in phases],
                })

            save("build-standard", 16 / 9, 100)
            with mock.patch.object(accept.sample_visual, "decode_png", return_value=(1, 1, bytes(3))) as decode:
                save("build", 16 / 9, 10000)
                self.assertEqual(accept.compare_grass_player_pair(root)["outcome"], "Passed")
                decode.reset_mock()
                save("build", 4 / 3, 10000)
                mismatch = accept.compare_grass_player_pair(root)
                self.assertEqual(mismatch["outcome"], "Unavailable")
                self.assertIn("aspect", mismatch["reason"])
                save("build", 16 / 9, 10000, shadow_off=4 / 3)
                mismatch = accept.compare_grass_player_pair(root)
                self.assertEqual(mismatch["outcome"], "Unavailable")
                self.assertIn("shadow-off", mismatch["reason"])
                path = root / "build-player/scene-0.grass-controls.json"
                receipt = accept.read(path)
                receipt.pop("shadowStates")
                run.write(path, receipt)
                self.assertEqual(accept.compare_grass_player_pair(root)["outcome"], "Unavailable")
                decode.assert_not_called()

    def test_camera_less_loader_passes_only_when_editor_expected_it(self):
        scenes = ["Assets/Loader.unity", "Assets/Main.unity"]
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(self.player(folder, scenes, ["", "Main Camera"], expected={"Assets/Loader.unity"})[0], "Passed")
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(self.player(folder, scenes, ["", "Main Camera"])[0], "Failed")

    def test_grass_editor_requires_visible_grass_and_shadow_in_both_views(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = "Assets/Grass.unity"
            for mode in ("standard", "radial"):
                output = root / f"grass-editor-{mode}-captures"
                run.write(output / "scene-0.camera.json", {"camera": "Main Camera"})
                for tag in ("grass", "grass-near"):
                    run.write(output / f"scene-0.{tag}-controls.json", {
                        "scene": scene, "camera": "Main Camera", "restored": True, "captured": True,
                        "readyDraws": 4, "depthWidth": 1280, "generatedBindings": 4 if mode == "radial" else 0,
                        "radialCamera": mode == "radial", "captureState": {"nearClip": 0.3},
                    })

            def inspect(hidden_in_near=False):
                def pixels(path):
                    phase = next(key for key in ("shadow-off", "grass-off", "repeat", "return", "on")
                                 if path.name.endswith(f"-{key}.png"))
                    value = {"on": 120, "repeat": 120, "return": 120, "shadow-off": 60, "grass-off": 0}[phase]
                    if hidden_in_near and "grass-near-" in path.name and phase == "shadow-off":
                        value = 0
                    return 1, 1, bytes((value,) * 3)

                with mock.patch.object(accept.sample_visual, "decode_png", side_effect=pixels):
                    return accept.inspect_grass_editor_pair(root, scene)

            self.assertEqual(inspect()["outcome"], "Passed")
            invisible = inspect(hidden_in_near=True)
            self.assertEqual(invisible["views"]["authored"]["outcome"], "Passed")
            self.assertEqual(invisible["views"]["near"]["outcome"], "Unavailable")
            self.assertEqual(accept.combine_visual(None, {"outcome": "Passed"},
                                                   grass_editor=invisible)["outcome"], "Unavailable")
            (root / "grass-editor-radial-captures/scene-0.grass-near-controls.json").unlink()
            self.assertEqual(inspect()["views"]["near"]["outcome"], "Unavailable")

    def test_grass_capture_proof_binds_each_image_to_its_shadow_state_and_clock(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            scene = "Assets/Grass.unity"
            camera = "Main Camera"
            prefix = "scene-0.grass-near-"
            phases = {"on": (True, 120), "repeat": (True, 120), "shadow-off": (False, 60),
                      "grass-off": (False, 0), "return": (True, 120)}
            run.write(root / "scene-0.camera.json", {"camera": camera})
            path = root / (prefix + "controls.json")
            receipt = {"scene": scene, "camera": camera, "restored": True, "captured": True,
                       "readyDraws": 4, "depthWidth": 1280, "generatedBindings": 0,
                       "radialCamera": False, "captureState": {"nearClip": 0.3, "logicalNear": 0.3}}
            states = [{"phase": phase, "mainLightShadows": True, "castGrassShadows": casting,
                       "cameraAspect": 16 / 9}
                      for phase, (casting, _) in phases.items()]
            for phase in phases:
                image = prefix + phase + ".png"
                run.write(root / (prefix + phase + ".clock.json"),
                          {"stage": phase, "file": image, "camera": camera, "seconds": 1.0,
                           "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60,
                           "beforeShadows": 1, "afterShadows": 1})

            def inspect(shadow_states):
                run.write(path, {**receipt, "shadowStates": shadow_states})
                pixels = [(1, 1, bytes((value,) * 3)) for _, value in phases.values()]
                with mock.patch.object(accept.sample_visual, "decode_png", side_effect=pixels):
                    return accept.inspect_grass_player(root, [scene], "standard", near_view=True,
                                                       require_capture_proof=True)

            self.assertEqual(inspect(states)[0], "Passed")
            self.assertEqual(inspect(states[:-1])[0], "Unavailable")
            self.assertEqual(inspect([*states, states[0]])[0], "Unavailable")
            for aspect in (0, -1, None, float("inf"), float("nan"), True):
                with self.subTest(aspect=aspect):
                    self.assertEqual(inspect([{**states[0], "cameraAspect": aspect}, *states[1:]])[0], "Unavailable")
            for setting in ("mainLightShadows", "castGrassShadows"):
                outcome, reason = inspect([{**states[0], setting: False}, *states[1:]])
                self.assertEqual(outcome, "Unavailable")
                self.assertIn("on", reason)
            clock_path = root / (prefix + "shadow-off.clock.json")
            run.write(clock_path, {**accept.read(clock_path), "camera": "Other Camera"})
            outcome, reason = inspect(states)
            self.assertEqual(outcome, "Unavailable")
            self.assertIn("shadow-off", reason)

    def test_fantasy_loader_requires_the_authored_startup_load_and_demo_capture(self):
        for sample, loader in accept.sample_visual.FANTASY_LOADER_BY_SAMPLE.items():
            demo = accept.sample_visual.FANTASY_DEMO_BY_SAMPLE[sample]
            extra = accept.sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE if sample != "fantasy" else (
                "Assets/ThirdParty/FantasyKingdom/Scenes/SampleScene.unity")
            with self.subTest(sample=sample), tempfile.TemporaryDirectory() as folder:
                self.assertEqual(self.player(folder, [loader, demo, extra], ["", "Demo Camera", "Extra"],
                                             expected={loader})[0], "Unavailable")
                output = Path(folder) / "build-player"
                def inspect():
                    return accept.inspect_player(folder, "build", {loader}, expected_unity=PLAYER_ENVIRONMENT["unity"])[0]
                camera = output / "scene-0.camera.json"
                run.write(camera, {"scene": loader, "camera": "Demo Camera", "cameraScene": demo, "expectedNoCamera": False})
                (output / "scene-0.png").write_bytes(b"png")
                path = output / "scene-0.loader.json"
                receipt = {"scene": loader, "loadedScenes": [loader, demo, extra], "fadeObserved": True, "ready": True}
                run.write(path, receipt)
                self.assertEqual(inspect(), "Passed")
                for change in ({"loadedScenes": [loader, demo]}, {"loadedScenes": [loader, demo, extra, loader]},
                               {"fadeObserved": False}, {"ready": False}):
                    run.write(path, {**receipt, **change})
                    self.assertEqual(inspect(), "Failed")
                run.write(path, receipt)
                run.write(camera, {**accept.read(camera), "cameraScene": extra})
                self.assertEqual(inspect(), "Failed")

    def test_fantasy_loader_must_not_start_again_as_an_additive_destination(self):
        for sample, loader in accept.sample_visual.FANTASY_LOADER_BY_SAMPLE.items():
            demo = accept.sample_visual.FANTASY_DEMO_BY_SAMPLE[sample]
            scenes, cameras = [demo, loader], ["Demo Camera", ""]
            if sample != "fantasy":
                scenes.append(accept.sample_visual.FANTASY_ORIGINAL_VFX_TEST_SCENE)
                cameras.append("VFX Camera")
            with self.subTest(sample=sample), tempfile.TemporaryDirectory() as folder:
                self.assertEqual(self.player(folder, scenes, cameras, expected={loader})[0], "Failed")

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

    def test_menu_inventory_layout_is_excluded_like_the_manager_layout(self):
        # 画面の位置と大きさは受入の動作に影響しない。Manager 画面と同じく、Menu Inventory 画面も除く。
        for field in "xywhz":
            self.assertFalse(accept.is_acceptance_editor_pref(
                f"Omni.Development.MenuInventory.OmniMenuInventoryWindow{field}_h692714956"))
        for name in ("Omni.Development.MenuInventory.OmniMenuInventoryWindowMode_h3",
                     "Omni.Development.MenuInventory.OmniMenuInventoryWindowx_h3_suffix",
                     "Omni.Development.MenuInventory.OtherWindowx_h3"):
            self.assertTrue(accept.is_acceptance_editor_pref(name))

    def test_local_diagnostic_metadata_is_excluded(self):
        for field in "xywhz":
            self.assertFalse(accept.is_acceptance_editor_pref(
                f"Omni.Editor.BatchRendering.OmniLightProbeSpaceValidationWindow{field}_h1"))
        for window in ("Omni.Editor.Manager.Tests.H2PlateWindow", "OmniInputProbeWindow"):
            for field in "xywhz":
                self.assertFalse(accept.is_acceptance_editor_pref(f"{window}{field}_h1"))
            self.assertTrue(accept.is_acceptance_editor_pref(f"{window}Mode_h1"))
        self.assertFalse(accept.is_acceptance_editor_pref("Omni.Issue." + "a" * 32 + "_h1"))
        for name in ("Omni.Editor.BatchRendering.OmniLightProbeSpaceValidationWindowMode_h1",
                     "Omni.Issue.Enabled_h1", "Omni.Issue." + "a" * 32 + "_h1_extra"):
            self.assertTrue(accept.is_acceptance_editor_pref(name))

    def test_project_local_manager_approval_is_excluded_from_the_direct_switch_gate(self):
        approval = "Omni.RenderingProfile.Approved." + "a" * 64
        self.assertFalse(accept.is_acceptance_editor_pref(approval + "_h123"))
        for name in (approval + "_h123_extra", approval + ".Pending_h123",
                     "Omni.RenderingProfile.Enabled_h123"):
            self.assertTrue(accept.is_acceptance_editor_pref(name))

    def test_shader_stripping_recovery_marker_only_affects_its_existing_project(self):
        with tempfile.TemporaryDirectory() as folder:
            project = Path(folder) / "isolated-project"
            project.mkdir()
            prefix = "Omni.BrgShaderStripping.Original:"
            marker = f"{prefix}{project.as_posix()}/Assets_h123"
            self.assertTrue(accept.is_acceptance_editor_pref(marker))
            project.rmdir()
            self.assertFalse(accept.is_acceptance_editor_pref(marker))
            self.assertTrue(accept.is_acceptance_editor_pref(f"{marker}_extra"))
            self.assertTrue(accept.is_acceptance_editor_pref(f"{prefix}relative/Assets_h123"))

    def test_accepts_explicit_defaults_without_allowing_experimental_conversion(self):
        accept.require_default_editor_prefs({})
        accept.require_default_editor_prefs({"Omni.L10n.Locale_h1": "",
                                             "Omni.Manager.ExperimentalDeferredConversion_h3": 0})
        for name in ("Omni.Editor.Manager.Issues.OmniIssueReportWindowx_h1",
                     "Omni.Editor.Manager.Tests.OmniInputDeliveryLogTests+DeliveryTestWindoww_h2"):
            self.assertFalse(accept.is_acceptance_editor_pref(name))
        for prefs in ({"Omni.L10n.Locale_h1": "en"}, {"Omni.RenderingModeAutoApply.Enabled_h2": 1},
                      {"Omni.Manager.ExperimentalDeferredConversion_h3": 1}):
            with self.assertRaises(ValueError):
                accept.require_default_editor_prefs(prefs)


class SampleIsolationTests(unittest.TestCase):
    def test_missing_grass_qualification_is_not_run_and_respects_first_sample_gate(self):
        for first in ([], ["grass"]):
            with self.subTest(first=first), tempfile.TemporaryDirectory() as folder:
                instance = accept.Execution.__new__(accept.Execution)
                instance.run = instance.temp = Path(folder)
                instance.package = instance.run / "Omni.tgz"
                write_grass_profile_archive(instance.package, [])
                instance.profile = GRASS_PROFILE
                instance.inputs = {"urpSha256": GRASS_URP_SHA}
                instance.names = ["grass", "base"]
                instance.args = SimpleNamespace(first_samples=first)
                instance.sample_runner = SimpleNamespace(load_harness=lambda *_: None)
                instance.new_project = mock.Mock(side_effect=AssertionError("Grass must not prepare a project"))
                base = mock.Mock(return_value={"outcome": "Unavailable", "reason": "independent control"})
                instance.sample = lambda stage, name: (accept.Execution.sample(instance, stage, name)
                                                        if name == "grass" else base(stage, name))

                result = instance.sample_stage("samples")

                instance.new_project.assert_not_called()
                self.assertEqual(base.call_count, 0 if first else 1)
                self.assertEqual(result["status"], "Unavailable")
                self.assertEqual(result["notRun"], ["grass", "base"] if first else ["grass"])
                self.assertIn("0 qualified Grass profiles", result["notRunReasons"]["grass"])
                attempt = accept.read(instance.run / "sample-attempts.json")[0]
                self.assertEqual((attempt["sample"], attempt["outcome"]), ("grass", "NotRun"))
                self.assertEqual(attempt["reason"], result["notRunReasons"]["grass"])
                run.write(instance.run / "report.json", {"inputs": {"requested": instance.names},
                                                          "stages": {"samples": result}})
                summary = progress.summarize(instance.run)
                self.assertEqual(summary["progress"]["failed"], 0)
                self.assertEqual(summary["progress"]["notRun"], len(result["notRun"]))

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

    def test_editor_waits_for_a_late_heartbeat_before_launching(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.temp = Path(folder)
            instance.config = {"editor": Path("Unity.exe")}
            instance.profile = {"unity": "6000.6.8f1", "revision": "test-revision"}
            instance.lease = accept.ActivityLease()
            log = instance.temp / "unity.log"
            log.write_text("6000.6.8f1 (test-revision)", encoding="utf-8")
            result = {"exitCode": 0, "log": str(log), "compileErrors": [], "lastCompileError": -1}
            ready = {"healthy": True, "lastStatus": {"codingActive": True}, "currentUsedPercent": 50}
            statuses = [{**ready, "healthy": False}] * 17 + [ready]

            def launch_after_heartbeat(*_args, **_kwargs):
                self.assertEqual(guard.call_count, len(statuses))
                return result

            with mock.patch.object(accept, "guard_call", side_effect=statuses) as guard, \
                    mock.patch.object(accept.time, "sleep") as delay, \
                    mock.patch.object(run, "unity", side_effect=launch_after_heartbeat) as launch:
                self.assertIs(instance.unity(instance.temp, "grass", instance.temp, "prepare-converter"), result)

            self.assertEqual(delay.call_count, 17)
            launch.assert_called_once()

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

    def test_import_shader_error_with_successful_tundra_and_exit_stops_representative_stage(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = accept.Execution.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.config = {"editor": Path("Unity.exe")}
            instance.profile = {"unity": "6000.7.0f1", "revision": "ea2b73bb28cf",
                                "representative": "grass"}
            instance.package = instance.run / "Omni.tgz"
            instance.profile["converterProfile"] = "6000.7.0f1-URP17.7.0"
            instance.new_project = mock.Mock(return_value=instance.run)
            log = instance.run / "import.log"
            message = "Shader error in 'Omni/Radial/Compatibility/ForwardSprite': undeclared identifier 'SetUpSpriteInstanceProperties'"
            log.write_text("6000.7.0f1 (ea2b73bb28cf)\nTundra build success\n" + message + "\n", encoding="utf-8")
            result = {"exitCode": 0, "log": str(log), "compileErrors": [],
                      "lastCompileError": -1, "lastTundraSuccess": 29}
            instance.prepare_converter = mock.Mock()

            with mock.patch.object(accept, "memory_ready"), mock.patch.object(run, "install_core"), \
                    mock.patch.object(accept.shutil, "copyfile"), mock.patch.object(run, "unity", return_value=result) as launch:
                outcome = instance.stage("environment")

            self.assertEqual(outcome["status"], "Failed", outcome)
            self.assertIn(message, outcome["reason"])
            launch.assert_called_once()
            instance.prepare_converter.assert_not_called()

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

    def test_sample_stage_freezes_rsuv_input_for_legacy_corpus_adapter(self):
        with tempfile.TemporaryDirectory() as folder:
            instance = object.__new__(accept.Execution)
            instance.run = instance.temp = Path(folder)
            instance.names = ["rsuv"]
            instance.args = SimpleNamespace(first_samples=[])
            instance.sample_runner = SimpleNamespace(load_harness=lambda run: (run / "harness").mkdir())

            def sample(run, name):
                self.assertEqual(name, "rsuv")
                self.assertEqual((run / "harness/SampleRsuvInput.cs").read_bytes(),
                                 (accept.HERE / "SampleRsuvInput.cs").read_bytes())
                return {"outcome": "Unavailable", "reason": "test does not launch Unity"}

            instance.sample = sample
            result = instance.sample_stage("samples")

            self.assertEqual(result["visual"]["rsuv"]["reason"], "test does not launch Unity")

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

    def test_activity_refresh_retries_share_contention_on_its_own_lease_only(self):
        token = "a" * 32
        stopped = mock.Mock()
        stopped.wait.return_value = False
        detail = f"PermissionError: [WinError 5] '{token}.tmp' -> '{token}.json'"
        contention = accept.subprocess.CalledProcessError(1, "refresh", stderr=detail)
        timeout = accept.subprocess.TimeoutExpired("refresh", 12)
        for failure in (contention, timeout):
            stopped.wait.reset_mock()
            with self.subTest(recovery=type(failure)), \
                    mock.patch.object(accept, "guard_call", side_effect=(failure, {"refreshed": True})) as guard:
                accept.refresh_activity({}, token, stopped)
                self.assertEqual(guard.call_args_list, [mock.call({}, "--activity-refresh", token)] * 2)
                stopped.wait.assert_called_once_with(0.25)
        for failure, tries in ((contention, 3), (accept.subprocess.CalledProcessError(
                1, "refresh", stderr="FileNotFoundError: activity lease not found"), 1)):
            with self.subTest(failure=failure.stderr), mock.patch.object(accept, "guard_call", side_effect=failure) as guard, \
                    mock.patch("sys.stderr"):
                with self.assertRaises(accept.subprocess.CalledProcessError):
                    accept.refresh_activity({}, token, stopped)
                self.assertEqual(guard.call_count, tries)

    def test_review_only_applies_to_the_same_candidate_and_capture_pair(self):
        with tempfile.TemporaryDirectory() as folder:
            review = Path(folder)
            entry = {"candidateSha256": "candidate", "scene": "Assets/A.unity", "asset": "Effect",
                     "stage": "reenter", "sourceSha256": ["standard", "radial"], "decision": "Approved",
                     "simulationFrames": 60, "camera": "GameCamera"}
            run.write(review / "vfx-human-review.json", {"decisions": [entry]})
            self.assertEqual(accept.vfx_human_review(review, "candidate", "Assets/A.unity", "Effect", "reenter",
                                                     ["standard", "radial"], simulation_frames=60, camera="GameCamera"), entry)
            self.assertIsNone(accept.vfx_human_review(review, "candidate", "Assets/A.unity", "Effect", "reenter",
                                                       ["standard", "new capture"], simulation_frames=60, camera="GameCamera"))
            self.assertIsNone(accept.vfx_human_review(review, "new candidate", "Assets/A.unity", "Effect", "reenter",
                                                       ["standard", "radial"], simulation_frames=60, camera="GameCamera"))
            self.assertIsNone(accept.vfx_human_review(review, "candidate", "Assets/A.unity", "Effect", "reenter",
                                                       ["standard", "radial"], simulation_frames=120, camera="GameCamera"))
        self.assertEqual(accept.vfx_assessment("Failed", "Approved"), "Passed")
        self.assertEqual(accept.vfx_assessment("Unavailable", "Approved"), "Unavailable")
        self.assertEqual(accept.vfx_assessment("Passed", "Rejected"), "Failed")
        self.assertEqual(accept.vfx_assessment("Passed", "RetakeWithAlignedTime"), "Unavailable")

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

    def test_next_heartbeat_can_recover_but_high_memory_stops_immediately(self):
        ready = {"healthy": True, "lastStatus": {"codingActive": True}, "currentUsedPercent": 50}
        stale = {**ready, "healthy": False}
        with mock.patch.object(accept, "guard_call", side_effect=(stale, ready)) as guard, \
                mock.patch.object(accept.time, "sleep") as delay:
            accept.memory_ready({}, retries=15)
            self.assertEqual(guard.call_count, 2)
            delay.assert_called_once_with(1)
        with mock.patch.object(accept, "guard_call", return_value={**ready, "currentUsedPercent": 80}) as guard, \
                mock.patch.object(accept.time, "sleep") as delay:
            with self.assertRaisesRegex(accept.SharedInfrastructureError, "80% memory use"):
                accept.memory_ready({}, retries=15)
            guard.assert_called_once()
            delay.assert_not_called()

    def test_status_read_retries_only_the_replacement_of_its_own_file(self):
        ready = {"healthy": True, "lastStatus": {"codingActive": True}, "currentUsedPercent": 50}
        contention = accept.subprocess.CalledProcessError(
            1, "status", stderr="PermissionError: [Errno 13] Permission denied: 'F:\\\\guard\\\\status.json'")
        with mock.patch.object(accept, "guard_call", side_effect=(contention, ready)) as guard, \
                mock.patch.object(accept.time, "sleep") as delay:
            accept.memory_ready({})
            self.assertEqual(guard.call_count, 2)
            delay.assert_called_once_with(0.25)
        for failure, tries in ((contention, 3), (accept.subprocess.CalledProcessError(
                1, "status", stderr="PermissionError: [Errno 13] Permission denied: 'other.json'"), 1),
                (accept.subprocess.CalledProcessError(1, "status", stderr="KeyError: 'status.json'"), 1)):
            with self.subTest(failure=failure.stderr), mock.patch.object(accept, "guard_call", side_effect=failure) as guard, \
                    mock.patch.object(accept.time, "sleep"), mock.patch("sys.stderr"):
                with self.assertRaisesRegex(accept.SharedInfrastructureError, "Cannot read MemoryGuard status"):
                    accept.memory_ready({})
                self.assertEqual(guard.call_count, tries)

    def test_heartbeat_wait_stops_when_process_activity_is_lost(self):
        lease = accept.ActivityLease()
        stale = {"healthy": False, "lastStatus": {"codingActive": True}, "currentUsedPercent": 50}

        def lose_activity(_seconds):
            lease.lost = "test expiry"

        with mock.patch.object(accept, "guard_call", return_value=stale) as guard, \
                mock.patch.object(accept.time, "sleep", side_effect=lose_activity):
            with self.assertRaisesRegex(accept.SharedInfrastructureError, "test expiry"):
                accept.memory_ready({}, retries=15, lease=lease)
            guard.assert_called_once()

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


class ResumePlanTests(unittest.TestCase):
    def test_resume_plan_uses_verified_frozen_entry(self):
        with tempfile.TemporaryDirectory() as directory:
            results = Path(directory).resolve()
            run_id = "saved-run"
            base = results / run_id
            relative = "Tools/SampleProjectAcceptance/accept.py"
            frozen = base / "runtime" / relative
            frozen.parent.mkdir(parents=True)
            frozen.write_text("# frozen runner\n", encoding="utf-8")
            accept.harness.write(base / "runtime-manifest.json", {relative: accept.harness.sha(frozen)})
            args = ["OmniRelease", "--config", str(results / "config.json"), "--run-id", run_id,
                    "--sha256", "a" * 64, "--full", "--resume", "--plan-only"]
            child = SimpleNamespace(returncode=0, stdout='{"matchingIdentity": false}')
            with mock.patch.object(accept, "paths", return_value={"results": results}), \
                    mock.patch.object(accept.subprocess, "run", return_value=child) as launched, \
                    contextlib.redirect_stdout(io.StringIO()) as output:
                self.assertEqual(accept.main(args), 0)
                self.assertEqual(json.loads(output.getvalue()), {"matchingIdentity": False})
                launched.assert_called_once_with([sys.executable, "-B", str(frozen), *args],
                    env=mock.ANY, stdout=subprocess.PIPE, encoding="utf-8")
                launched.reset_mock()
                frozen.write_text("# altered runner\n", encoding="utf-8")
                with self.assertRaisesRegex(RuntimeError, "Frozen runtime changed"):
                    accept.main(args)
                launched.assert_not_called()


class TreeIdentityHandoverTests(unittest.TestCase):
    """Fingerprints computed before the GPU lease must stay as binding as those computed under it."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="accept-handover-",
                                                dir=Path(__file__).resolve().parent)
        self.addCleanup(self.temp.cleanup)
        root = Path(self.temp.name)
        self.run_directory = root / "run"
        self.run_directory.mkdir()
        self.config = {"urpContents": root / "urp", "editor": root / "Unity.exe", "corpus": root / "corpus"}
        (self.config["urpContents"]).mkdir()
        (self.config["urpContents"] / "package.json").write_text("{}", encoding="utf-8")
        self.config["editor"].write_bytes(b"editor")
        self.sources = {}
        for name in ("base", "outline"):
            source = root / "corpus" / "source" / name
            for folder in accept.INPUT_DIRS:
                (source / folder).mkdir(parents=True)
                (source / folder / "file.txt").write_text(name + folder, encoding="utf-8")
            self.sources[name] = source
        maintenance = root / "corpus" / "_maintenance"
        maintenance.mkdir()
        for name in ("samples.json", "profiles.json", "run_conversion.py", "corpus.py",
                     "visual_checks.py", "converter_catalog.py"):
            (maintenance / name).write_text("{}", encoding="utf-8")
        self.args = SimpleNamespace(profile="OmniRelease", sha256="a" * 64, full=True)

    def identity(self, trees=None):
        with mock.patch.object(accept, "maintenance_path", return_value=self.config["corpus"] / "_maintenance"), \
                mock.patch.object(accept, "omni_editor_prefs", return_value={}):
            return accept.identity(self.config, {"unity": "x"}, self.args, self.sources, ["base", "outline"], trees)

    def handover(self):
        trees = accept.tree_identity(self.config, self.sources)
        return trees, accept.save_tree_identity(self.run_directory, trees)

    def test_handed_over_trees_reproduce_the_identity_computed_in_the_worker(self):
        trees, argument = self.handover()
        self.assertEqual(argument[0], accept.TREE_IDENTITY_ARGUMENT)
        loaded = accept.load_tree_identity(self.run_directory, argument[1:], self.sources)
        self.assertEqual(self.identity(loaded), self.identity())
        self.assertEqual(json.loads(json.dumps(self.identity(loaded))), self.identity())

    def test_rewritten_or_foreign_handover_is_rejected(self):
        trees, argument = self.handover()
        path = Path(argument[1])
        with self.assertRaisesRegex(RuntimeError, "does not describe"):
            accept.load_tree_identity(self.run_directory, argument[1:], {"base": self.sources["base"]})
        moved = {**self.sources, "outline": self.sources["base"]}
        with self.assertRaisesRegex(RuntimeError, "does not describe"):
            accept.load_tree_identity(self.run_directory, argument[1:], moved)
        outside = Path(self.temp.name) / "outside.json"
        outside.write_bytes(path.read_bytes())
        with self.assertRaises(ValueError):
            accept.load_tree_identity(self.run_directory, [str(outside), argument[2]], self.sources)
        trees["sources"]["base"]["sha256"] = "0" * 64
        run.write(path, trees)
        with self.assertRaisesRegex(RuntimeError, "changed after"):
            accept.load_tree_identity(self.run_directory, argument[1:], self.sources)

    def test_source_changed_after_handover_stops_at_the_project_copy(self):
        trees, _ = self.handover()
        expected = trees["sources"]["base"]["sha256"]
        (self.sources["base"] / "Assets" / "file.txt").write_text("edited", encoding="utf-8")
        project = Path(self.temp.name) / "project"
        with self.assertRaisesRegex(RuntimeError, "changed while copying"):
            accept.create_project(self.sources["base"], project, expected, Path(__file__).resolve().parent)

    def test_resume_with_changed_trees_stops_before_the_lease(self):
        trees, _ = self.handover()
        report = {"inputs": self.identity(trees)}
        accept.require_same_trees(trees, report)
        (self.sources["outline"] / "Packages" / "file.txt").write_text("edited", encoding="utf-8")
        with self.assertRaisesRegex(RuntimeError, "Inputs changed"):
            accept.require_same_trees(accept.tree_identity(self.config, self.sources), report)
        (self.config["urpContents"] / "package.json").write_text("{ }", encoding="utf-8")
        changed = {**trees, "urpSha256": accept.digest_tree(self.config["urpContents"])}
        with self.assertRaisesRegex(RuntimeError, "Inputs changed"):
            accept.require_same_trees(changed, report)

    def test_resume_rechecks_trees_changed_while_waiting_for_the_lease(self):
        trees, argument = self.handover()
        package = self.run_directory / "Omni.tgz"
        package.write_bytes(b"frozen candidate")
        self.args.sha256 = run.sha(package)
        report = {"inputs": self.identity(trees), "stages": {}}
        report_path = self.run_directory / "report.json"
        run.write(report_path, report)
        original = report_path.read_bytes()
        self.args.resume = True
        self.args.tree_identity = argument[1:]
        (self.sources["outline"] / "Packages" / "file.txt").write_text("edited", encoding="utf-8")

        with mock.patch.object(accept, "activity", return_value=contextlib.nullcontext()), \
                mock.patch.object(accept, "maintenance_path", return_value=self.config["corpus"] / "_maintenance"), \
                mock.patch.object(accept, "omni_editor_prefs", return_value={}), \
                mock.patch.object(accept, "Execution", side_effect=AssertionError("Opened a stale resume")) as execution:
            with self.assertRaisesRegex(RuntimeError, "Inputs changed"):
                accept.worker(self.config, {"unity": "x"}, self.args, self.sources,
                              ["base", "outline"], self.run_directory)
            execution.assert_not_called()
        self.assertEqual(report_path.read_bytes(), original)

    def test_timings_are_appended_outside_stage_evidence(self):
        stage = self.run_directory / "samples-0123456789"
        stage.mkdir()
        (stage / "evidence.json").write_text("{}", encoding="utf-8")
        before = accept.digest_tree(stage)
        with accept.timed(self.run_directory, "project-copy", sample="base"):
            pass
        with self.assertRaises(KeyError):
            with accept.timed(self.run_directory, "visual-parity", sample="base"):
                raise KeyError("still recorded")
        with accept.timed(None, "ignored"):
            pass
        history = accept.read(self.run_directory / accept.PHASE_TIMINGS)
        self.assertEqual([entry["phase"] for entry in history], ["project-copy", "visual-parity"])
        self.assertTrue(all(entry["seconds"] >= 0 and entry["sample"] == "base" for entry in history))
        self.assertEqual(accept.digest_tree(stage), before)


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

    def test_shared_cpu_preflight_requires_registered_file_transport(self):
        status = {"isolatedRenderProtocol": 1, "sharedCpuBudget": 16}
        with self.assertRaisesRegex(RuntimeError, "registered mailbox.*file"):
            accept.require_isolated_broker(status, transport="pipe")
        accept.require_isolated_broker(status, transport="file")
        accept.require_isolated_broker({**status, "sharedCpuBudget": 0}, transport="pipe")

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


    def test_direct_receipt_requires_the_exact_owned_desktop(self):
        job = r"Local\OmniAcceptanceJob-" + "a" * 32
        desktop = "OmniRender_" + "a" * 32
        receipt = {"pid": 123, "processStartFileTimeUtc": 133000000000000000,
                   "threadId": 7, "jobName": job, "inExpectedJob": True,
                   "threadDesktop": desktop, "inputDesktop": "Default"}
        accept.verify_unity_isolation(receipt, 123, job, 133000000000000000, desktop)
        for field, value in (("threadDesktop", "OmniRender_" + "b" * 32),
                             ("inputDesktop", desktop), ("inExpectedJob", False)):
            with self.subTest(field=field), self.assertRaises(RuntimeError):
                accept.verify_unity_isolation(
                    dict(receipt, **{field: value}), 123, job, 133000000000000000, desktop)
        with self.assertRaises(RuntimeError):
            accept.verify_unity_isolation(receipt, 123, job, 133000000000000000)


class OnlyStepReceiptTests(unittest.TestCase):
    """run.py --only-step: 前回の受領書を、引数と入力が同じときだけ再利用する（Unity は起動しない）。"""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.root = Path(self.folder.name)
        self.project = self.root / "project"
        self.fixture = self.project / "Assets/OmniAcceptance/Tests/Editor/StoreTests.cs"
        self.fixture.parent.mkdir(parents=True)
        self.fixture.write_text("// first", encoding="utf-8")
        self.extra = ["-runTests", "-testFilter", "Omni.Editor.Manager.Tests.StoreTests"]
        self.receipt = self.root / "results/base/store-tests.process.json"

    def tearDown(self):
        self.folder.cleanup()

    def unity(self, extra=None, inputs="fixture"):
        """Unity を起動しようとしたら AssertionError にする。"""
        inputs = [self.fixture] if inputs == "fixture" else inputs
        with mock.patch.object(run.subprocess, "Popen", side_effect=AssertionError("Unity started")), \
                mock.patch.object(run, "memory_load", return_value=10):
            return run.unity(self.root, "base", self.project, "store-tests", None, extra or self.extra,
                             editor=self.root / "Unity.exe", temp_root=self.root / "temp", inputs=inputs)

    def record(self, extra=None):
        """今の引数と入力で実行が終わったときの受領書を置く。"""
        args = self.started_arguments(extra)
        run.write(self.receipt, {"exitCode": 0, "compileErrors": [], "args": args,
                                 "request": run.request_identity(args, self.project, [self.fixture])})

    def started_arguments(self, extra=None):
        with mock.patch.object(run.subprocess, "Popen", side_effect=AssertionError("Unity started")) as popen, \
                mock.patch.object(run, "memory_load", return_value=10), self.assertRaises(AssertionError):
            run.unity(self.root, "base", self.project, "store-tests", None, extra or self.extra,
                      editor=self.root / "Unity.exe", temp_root=self.root / "temp", inputs=[self.fixture])
        return popen.call_args.args[0]

    def test_same_arguments_and_inputs_reuse_the_receipt(self):
        self.record()
        self.assertEqual(self.unity()["exitCode"], 0)

    def test_lower_worker_count_limits_unity_and_bee(self):
        config = self.root / "host.json"
        paths = {key: str(self.root / key) for key in accept.CONFIG_PATHS}
        run.write(config, {**paths, "unityWorkerCount": 1})
        worker_count = accept.paths(config, direct=True)["unityWorkerCount"]
        with mock.patch.object(run.subprocess, "Popen", side_effect=AssertionError("Unity started")) as popen, \
                mock.patch.object(run, "memory_load", return_value=10), self.assertRaises(AssertionError):
            run.unity(self.root, "base", self.project, "store-tests", editor=self.root / "Unity.exe",
                      temp_root=self.root / "temp", worker_count=worker_count)
        args = popen.call_args.args[0]
        self.assertEqual(args[args.index("-job-worker-count") + 1], "1")
        self.assertEqual(args[args.index("-background-job-worker-count") + 1], "1")
        self.assertEqual(popen.call_args.kwargs["env"]["BEE_BUILD_THREADS"], "1")

    def test_changed_arguments_do_not_reuse_the_receipt(self):
        self.record()
        before = self.receipt.read_bytes()
        with self.assertRaisesRegex(run.StaleReceiptError, "new Run ID"):
            self.unity(self.extra[:2] + ["Omni.Editor.Manager.Tests.Other"])
        self.assertEqual(self.receipt.read_bytes(), before)  # 前の証跡は上書きしない

    def test_changed_input_file_does_not_reuse_the_receipt(self):
        self.record()
        self.fixture.write_text("// second", encoding="utf-8")
        with self.assertRaisesRegex(run.StaleReceiptError, "new Run ID"):
            self.unity()

    def test_receipt_without_a_fingerprint_is_not_reused_by_only_step(self):
        run.write(self.receipt, {"exitCode": 0, "compileErrors": [], "args": ["old"]})
        with self.assertRaises(run.StaleReceiptError):
            self.unity()

    def test_pipeline_resume_still_returns_the_saved_receipt(self):
        # 通しの段（baseline〜reenter）と accept.py は inputs を渡さない。受領書があれば起動せずに返す。
        saved = {"exitCode": 1, "compileErrors": [], "args": ["old"]}
        run.write(self.receipt, saved)
        self.assertEqual(self.unity(["-different"], inputs=None), saved)

    def test_a_new_only_step_receipt_carries_its_fingerprint(self):
        process = mock.Mock(pid=1, _handle=0)
        process.wait.return_value = 0
        with mock.patch.object(run.subprocess, "Popen", return_value=process), \
                mock.patch.object(run, "memory_load", return_value=10), \
                mock.patch.object(run, "process_start_filetime", return_value=1):
            first = run.unity(self.root, "base", self.project, "store-tests", None, self.extra,
                              editor=self.root / "Unity.exe", temp_root=self.root / "temp", inputs=[self.fixture])
        self.assertEqual(first["request"]["inputs"],
                         {"Assets/OmniAcceptance/Tests/Editor/StoreTests.cs": run.sha(self.fixture)})
        self.assertEqual(self.unity(), first)  # 同じ要求は、起動せずに再利用する

    def write_xml(self, attributes):
        path = self.root / "store-tests.xml"
        path.write_text(f"<test-run {attributes}></test-run>", encoding="utf-8")
        return path

    def test_test_results_are_judged_by_executed_count(self):
        cases = [('total="0" passed="0" failed="0" result="Passed"', "Unavailable"),
                 ('total="3" passed="0" failed="0" skipped="3" result="Skipped"', "Unavailable"),
                 ('total="3" passed="3" failed="0" result="Passed"', "Passed"),
                 ('total="3" passed="2" failed="1" result="Failed"', "Failed")]
        for attributes, expected in cases:
            with self.subTest(attributes):
                self.assertEqual(run.inspect_test_results(self.write_xml(attributes))["outcome"], expected)
        self.assertEqual(run.inspect_test_results(self.root / "missing.xml")["outcome"], "Unavailable")

    def test_clean_exit_with_no_executed_test_is_unavailable(self):
        clean = {"exitCode": 0}
        empty = run.inspect_test_results(self.write_xml('total="0" passed="0" failed="0" result="Passed"'))
        ran = run.inspect_test_results(self.write_xml('total="3" passed="3" failed="0" result="Passed"'))
        imported = {"sample": "base", "step": "import", "process": clean}
        step = {"sample": "base", "step": "store-tests", "process": clean}
        self.assertEqual(run.execution_outcome([imported, {**step, "tests": empty}]), "Unavailable")
        self.assertEqual(run.execution_outcome([imported, {**step, "tests": ran}]), "Passed")
        self.assertEqual(run.execution_outcome([imported, {**step, "process": {"exitCode": 2}, "tests": empty}]),
                         "Failed")
        # 試験でない段の判定は変えない。
        self.assertEqual(run.execution_outcome([imported, step]), "Passed")
        self.assertEqual(run.execution_outcome([imported, {**step, "process": None}]), "Unavailable")
        self.assertEqual(run.execution_outcome([imported, {**step, "process": {"exitCode": 1}}]), "Failed")


class BrokerResultTests(unittest.TestCase):
    # BGO (Program.cs PrintResult) prints {"task": {...}, "outcome": ...} and exits 1 for every
    # non-zero worker exit code. The worker's own code is in task.exitCode.
    @staticmethod
    def reply(status, exit_code, outcome):
        return json.dumps({'task': {'id': 't1', 'status': status, 'exitCode': exit_code, 'reason': ''},
                           'outcome': outcome})

    def test_worker_unavailable_keeps_exit_code_two_through_bgo(self):
        code, record = accept.broker_result(1, self.reply('Failed', 2, 'Failed'))
        self.assertEqual(2, code)
        self.assertEqual((1, 2), (record['exitCode'], record['workerExitCode']))

    def test_other_bgo_results_keep_bgo_exit_code(self):
        cases = ((0, self.reply('Succeeded', 0, 'Passed'), 0),
                 (1, self.reply('Failed', 1, 'Failed'), 1),
                 (2, self.reply('Cancelled', 2, 'Unavailable'), 2),
                 (1, json.dumps({'error': 'broker down'}), 1),
                 (1, 'not json', 1))
        for returncode, stdout, expected in cases:
            with self.subTest(stdout=stdout):
                self.assertEqual(expected, accept.broker_result(returncode, stdout)[0])


if __name__ == "__main__":
    unittest.main()

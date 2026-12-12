import tempfile
from pathlib import Path
import unittest
from unittest.mock import Mock, patch

import local_urp_qualification as local


class LocalQualificationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # Keep nested profile paths short on Windows, including atomic-write suffixes.
        cls.temp_root = Path(__file__).resolve().parents[2] / "Temp"
        cls.temp_root.mkdir(exist_ok=True)

    def test_host_config_requires_an_enrolled_mailbox_separate_from_state(self):
        with tempfile.TemporaryDirectory(dir=self.temp_root) as temp:
            root = Path(temp)
            state = root / "state"
            mailbox = root / "mailbox"
            override = root / "alternate-mailbox"
            with (patch.object(local.accept.harness, "REPO", root),
                  patch.dict(local.os.environ, {"BGO_STATE": str(state)}, clear=True)):
                with self.assertRaisesRegex(ValueError, "mailbox"):
                    local.host_config()
                local.write_json(root / local.HOST_SETTINGS, {"mailbox": str(state)})
                with self.assertRaisesRegex(ValueError, "state"):
                    local.host_config()
                local.write_json(root / local.HOST_SETTINGS, {"mailbox": str(mailbox)})
                self.assertEqual(local.host_config()["mailbox"], mailbox.resolve())
                with patch.dict(local.os.environ, {"OMNI_URP_BGO_MAILBOX": str(override)}):
                    self.assertEqual(local.host_config()["mailbox"], override.resolve())

    def test_publish_existing_preserves_prior_record_and_rejects_concurrent_change(self):
        with tempfile.TemporaryDirectory(dir=self.temp_root) as temp:
            path = Path(temp) / "profile.json"
            original = {"profileId": "old", "verification": [{"runId": "previous"}]}
            local.write_json(path, original)
            baseline = path.read_bytes()
            local.publish_record(path, baseline, original, {"runId": "current"})
            self.assertEqual(local.accept.read(path)["verification"], [
                {"runId": "previous"}, {"runId": "current"},
            ])
            with self.assertRaisesRegex(ValueError, "changed"):
                local.publish_record(path, baseline, original, {"runId": "stale"})

    def test_candidate_identity_rejects_changed_runtime_or_dependency(self):
        identity = {
            "unityVersion": "6000.6.8f1", "runtimeContract": "omni-radial/1",
            "controllerInterfaceVersion": 1, "injectionSha256": "a" * 64,
            "dependencies": [{"name": "urp", "version": "17.6.0", "contentSha256": "b" * 64}],
        }
        self.assertTrue(local.matches(identity, identity))
        self.assertFalse(local.matches({**identity, "injectionSha256": "c" * 64}, identity))
        self.assertFalse(local.matches({**identity, "dependencies": []}, identity))

    def test_queued_run_is_rejected_if_another_run_already_published(self):
        with tempfile.TemporaryDirectory(dir=self.temp_root) as temp:
            root = Path(temp)
            request = {"catalogue": []}
            local.check_catalogue(root, request)
            local.write_json(root / "Compatibility/first.json", {"verification": [{"runId": "first"}]})
            with self.assertRaisesRegex(ValueError, "catalogue changed"):
                local.check_catalogue(root, request)

    def test_new_unity_patch_uses_its_own_manifest_identity(self):
        with tempfile.TemporaryDirectory(dir=self.temp_root) as temp:
            root = Path(temp)
            original = "6000.6.99f1-URP17.6.0"
            profile = {"profileId": original, "injectionSha256": "a" * 64,
                       "converterManifest": f"Converter/{original}/manifest.json",
                       "shadersManifest": f"Shaders/URP/{original}/manifest.json"}
            for kind in local.LAYER_KEYS:
                local.write_json(local.layer_directory(root, profile, kind) / "manifest.json",
                                 {"profileId": original})
            local.write_json(local.profile_path(root, original), profile)
            staged = local.unique_profile(root, profile, "new-editor")
            self.assertTrue(staged["profileId"].startswith(original + "@"))
            self.assertFalse(local.profile_path(root, original).exists())
            for kind in local.LAYER_KEYS:
                manifest = local.accept.read(local.layer_directory(root, staged, kind) / "manifest.json")
                self.assertEqual(manifest["profileId"], staged["profileId"])

    def test_failed_representative_render_never_publishes_record(self):
        with tempfile.TemporaryDirectory(dir=self.temp_root) as temp:
            root = Path(temp)
            source = root / "source"
            run = root / "run"
            catalogue = source / local.CANDIDATES
            profile_id = "6000.6.8f1-URP17.6.0"
            profile = {
                "profileId": profile_id, "unityVersion": "6000.6.8f1", "runtimeContract": "omni-radial/1",
                "controllerInterfaceVersion": 1, "injectionSha256": "a" * 64,
                "dependencies": [], "verification": [],
                "converterManifest": f"Converter/{profile_id}/manifest.json",
                "shadersManifest": f"Shaders/URP/{profile_id}/manifest.json",
            }
            for kind in local.LAYER_KEYS:
                local.layer_directory(catalogue, profile, kind).mkdir(parents=True)
            descriptor = local.profile_path(catalogue, profile_id)
            local.write_json(descriptor, profile)
            original = descriptor.read_bytes()
            request = {**profile, "existingProfile": profile_id, "catalogue": [
                {"path": descriptor.name, "hash": local.accept.harness.sha(descriptor)},
            ]}
            observation = {"graphicsApi": "Direct3D12", "gpu": "Fixture",
                           "isolatedConverter": True, "converterDeploymentCommitted": True,
                           "activeConverterMvid": "0" * 32, "activeConverterProfile": profile_id}
            with (patch.object(local.accept.harness, "REPO", source),
                  patch.object(local, "clone_project"),
                  patch.object(local.accept, "digest_tree", return_value=profile["injectionSha256"]),
                  patch.object(local, "check_payload"),
                  patch.object(local, "stage", return_value=observation) as stage,
                  patch.object(local.verdict, "verify_representative_images",
                               side_effect=ValueError("Target is invisible"))):
                with self.assertRaisesRegex(local.QualificationFailed, "Target is invisible"):
                    local.qualify({"temp": root}, run, request, Mock())
            self.assertEqual([call.args[5] for call in stage.call_args_list],
                             ["prepare-converter", "environment", "shaders", "render"])
            self.assertEqual(descriptor.read_bytes(), original)
            self.assertFalse((run / "verification.json").exists())


if __name__ == "__main__":
    unittest.main()

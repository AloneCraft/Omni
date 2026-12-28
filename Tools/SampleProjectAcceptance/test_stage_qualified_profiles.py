import json
from pathlib import Path
import tarfile
import tempfile
import unittest
from unittest.mock import patch

import stage_qualified_profiles as staging


class QualifiedProfilesTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.input = self.root / "VersionedUrp~"
        (self.input / "Compatibility").mkdir(parents=True)
        self.candidate = self.root / "Core.tgz"
        self.output = self.root / "for-signing"
        self.definitions = {"OmniRelease": {"converterProfile": "eight"},
                            "UnityUpgradeEnvironments": {"6.6.9": {"converterProfile": "nine"}}}
        self.runs = [self.root / "run-eight", self.root / "run-nine"]
        for profile in ("eight@stock", "eight", "nine"):
            (self.input / "Compatibility" / (profile + ".json")).write_text(
                json.dumps({"profileId": profile, "verification": []}), encoding="utf-8")
        (self.input / "payload.hlsl").write_bytes(b"shader body\r\n")
        with tarfile.open(self.candidate, "w:gz") as archive:
            archive.add(self.input, arcname="package/VersionedUrp~")
        self.records = [{"profileId": profile, "qualificationPackageSha256": staging.accept.harness.sha(self.candidate),
                         "verification": {"runId": run.name, "status": "rendered"}}
                        for profile, run in zip(("eight", "nine"), self.runs, strict=True)]

    def run_stage(self):
        with patch.object(staging.qualify_record, "draft", side_effect=self.records):
            return staging.stage(self.candidate, self.input, self.output, self.runs, self.definitions)

    def test_new_staging_changes_only_target_descriptors(self):
        before = staging.payload_from_tree(self.input)
        receipt = self.run_stage()
        after = staging.payload_from_tree(self.output)
        self.assertEqual(before.keys(), after.keys())
        self.assertEqual({key for key in before if before[key] != after[key]},
                         {"Compatibility/eight.json", "Compatibility/nine.json"})
        self.assertEqual(staging.payload_from_tree(self.input), before)
        self.assertEqual(receipt["profiles"]["nine"]["descriptorSha256"], after["Compatibility/nine.json"])
        self.assertIs(receipt["signed"], False)

    def test_mixed_cores_or_changed_payload_leave_no_signing_input(self):
        original = self.records[1]["qualificationPackageSha256"]
        self.records[1]["qualificationPackageSha256"] = "0" * 64
        with self.assertRaisesRegex(ValueError, "different Core"):
            self.run_stage()
        self.assertFalse(self.output.exists())
        self.records[1]["qualificationPackageSha256"] = original
        (self.input / "payload.hlsl").write_bytes(b"changed\r\n")
        with self.assertRaisesRegex(ValueError, "byte for byte"):
            self.run_stage()
        self.assertFalse(self.output.exists())

    def test_removed_release_environment_is_not_required(self):
        (self.input / "Compatibility/eight.json").unlink()
        (self.input / "Compatibility/eight@stock.json").unlink()
        with tarfile.open(self.candidate, "w:gz") as archive:
            archive.add(self.input, arcname="package/VersionedUrp~")
        self.runs = self.runs[1:]
        self.records = self.records[1:]
        self.records[0]["qualificationPackageSha256"] = staging.accept.harness.sha(self.candidate)
        receipt = self.run_stage()
        self.assertEqual(set(receipt["profiles"]), {"nine"})

    def test_corpus_and_original_project_profiles_both_require_records(self):
        corpus = staging.accept.read(staging.accept.HERE / "profiles.json")["UnityUpgradeEnvironments"]["6.7.0"]
        original = staging.accept.original_project_profile(corpus)
        self.definitions = {"OmniRelease": corpus, "UnityUpgradeEnvironments": {}}
        for path in (self.input / "Compatibility").glob("*.json"):
            path.unlink()
        profiles = [profile["converterProfile"] for profile in (corpus, original)]
        for profile in profiles:
            (self.input / "Compatibility" / (profile + ".json")).write_text(
                json.dumps({"profileId": profile, "verification": []}), encoding="utf-8")
        with tarfile.open(self.candidate, "w:gz") as archive:
            archive.add(self.input, arcname="package/VersionedUrp~")
        candidate = staging.accept.harness.sha(self.candidate)
        self.records = [{"profileId": profile, "qualificationPackageSha256": candidate,
                         "verification": {"runId": run.name, "status": "rendered"}}
                        for profile, run in zip(profiles, self.runs, strict=True)]
        with patch.object(staging.qualify_record, "draft", side_effect=self.records):
            with self.assertRaisesRegex(ValueError, "one distinct qualification Run"):
                staging.stage(self.candidate, self.input, self.output, self.runs[:1], self.definitions)
        self.assertFalse(self.output.exists())
        receipt = self.run_stage()
        self.assertEqual(set(receipt["profiles"]), set(profiles))


if __name__ == "__main__":
    unittest.main()

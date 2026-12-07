import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import update_urp_distribution as update


OLD = "6000.6.8f1-URP17.6.0"
MID = "6000.6.10f1-URP17.6.0"
NEW = "6000.6.12f1-URP17.6.0"


def generate(profile, payload, parent=None, parent_id=""):
    files = {}
    record = {"profileId": profile, "unityVersion": profile.split("-URP")[0], "verification": []}
    for folder, kind in update.layers.LAYERS.items():
        manifest, layer = update.layers.manifest_for(profile, kind, payload, parent, parent_id=parent_id)
        prefix = f"{folder}/{profile}/"
        record[kind + "Manifest"] = prefix + "manifest.json"
        record[kind + "ResolvedHash"] = manifest["resolvedHash"]
        files[record[kind + "Manifest"]] = update.layers.json_bytes(manifest)
        files.update({prefix + path: data for path, data in layer.items()})
    files[f"Compatibility/{profile}.json"] = update.layers.json_bytes(record)
    return files


class DistributionUpdateTests(unittest.TestCase):
    def test_adding_older_candidate_does_not_request_unity_or_change_existing_output(self):
        original = generate(NEW, {"a": b"new", "a.meta": b"stable GUID"})
        complete = generate(MID, {"a": b"mid", "a.meta": b"stable GUID"})
        merged = update.replace_candidate(original, complete)
        self.assertEqual(update.update_plan(merged, {}), {})
        result = update.layers.build_layers(merged)
        for root, kind in update.layers.LAYERS.items():
            descriptor = json.loads(result[f"Compatibility/{NEW}.json"])
            self.assertEqual(descriptor[kind + "ResolvedHash"],
                             json.loads(original[f"Compatibility/{NEW}.json"])[kind + "ResolvedHash"])
            self.assertEqual(json.loads(result[descriptor[kind + "Manifest"]])["parent"], MID, root)

    def test_orphan_replacement_discards_old_overrides_and_records(self):
        before = generate(NEW, {"a": b"local override"}, {"a": b"old"}, OLD)
        before[f"Compatibility/{OLD}.json"] = generate(OLD, {"a": b"old"})[f"Compatibility/{OLD}.json"]
        plan = update.update_plan(before, {"6000.6.12f1": Path("Unity.exe")})
        self.assertEqual([item["profileId"] for item in plan["6000.6.12f1"]], [NEW])
        rebuilt = update.replace_candidate(before, generate(NEW, {"a": b"fresh", "b": b"complete"}), replacing=True)
        output = update.layers.build_layers(rebuilt)
        self.assertEqual(update.update_plan(output, {}), {})
        self.assertNotIn(f"Compatibility/{OLD}.json", output)
        self.assertEqual(output[f"Shaders/URP/{NEW}/a"], b"fresh")
        self.assertEqual(output[f"Shaders/URP/{NEW}/b"], b"complete")

    def test_rebuild_all_discovers_editors_without_selecting_them_for_the_distribution(self):
        editors = {"6000.6.10f1": Path("Unity10.exe"), "6000.7.0b8": Path("Unity7.exe")}
        self.assertEqual(update.update_plan({}, editors, rebuild_all=True), dict.fromkeys(editors, []))

    def test_selected_editor_keeps_recorded_dependency_variants(self):
        unity = NEW.split("-URP", 1)[0]
        paths = {unity: Path("Unity.exe"), "6000.7.0b8": Path("Other.exe")}
        files = generate(NEW, {"a": b"new"})
        plan = update.selected_editor_plan(files, paths, unity)
        self.assertEqual(list(plan), [unity])
        self.assertEqual([record["profileId"] for record in plan[unity]], [NEW])
        with self.assertRaisesRegex(ValueError, "is not installed"):
            update.selected_editor_plan(files, paths, "6000.8.0f1")

    def test_review_token_changes_when_candidate_or_current_bundle_changes(self):
        old = {"remove": b"old", "change": b"one"}
        new = {"add": b"new", "change": b"two"}
        plan = update.candidate_changes(old, new)
        self.assertEqual((plan["added"], plan["changed"], plan["removed"]),
                         (["add"], ["change"], ["remove"]))
        self.assertNotEqual(plan["planToken"],
                            update.candidate_changes({**old, "remove": b"edited"}, new)["planToken"])
        self.assertNotEqual(plan["planToken"],
                            update.candidate_changes(old, {**new, "add": b"edited"})["planToken"])

    def test_dependency_variant_cannot_inherit_a_different_rendered_payload(self):
        def generated(body):
            files = generate(NEW, {"a": body})
            identity = f"Compatibility/{NEW}.json"
            record = json.loads(files[identity])
            record.update(injectionSha256="runtime", runtimeContract="contract",
                          controllerInterfaceVersion=1)
            files[identity] = update.layers.json_bytes(record)
            return files

        primary = generated(b"same")
        alias = NEW + "@" + "a" * 64
        together = update.combine_environment_candidates(primary, generated(b"same"), alias)
        self.assertIn(f"Compatibility/{alias}.json", together)
        with self.assertRaisesRegex(ValueError, "distinct payloads"):
            update.combine_environment_candidates(primary, generated(b"changed"), alias)

    def test_failed_replacement_restores_original_and_preserves_candidate(self):
        with tempfile.TemporaryDirectory() as temp:
            run = Path(temp)
            source, pending = run / "live", run / "candidate"
            original = generate(NEW, {"a": b"original"})
            replacement = generate(NEW, {"a": b"updated"})
            update.write_tree(source, original)
            rename = Path.rename

            def fail_candidate(path, target):
                if path == pending:
                    raise PermissionError("simulated publication failure")
                return rename(path, target)

            with patch.object(Path, "rename", fail_candidate), self.assertRaises(PermissionError):
                update.publish(source, original, pending, run, replacement)
            self.assertEqual(update.observe_tree(source), original)
            self.assertEqual(update.observe_tree(pending), replacement)

    def test_vacated_windows_directory_can_be_temporarily_unavailable(self):
        source, target = Path("previous"), Path("live")
        transient = OSError("temporarily unavailable")
        transient.winerror = 5
        with (patch.object(Path, "rename", side_effect=[transient, target]) as rename,
              patch.object(Path, "is_dir", return_value=True),
              patch.object(Path, "exists", return_value=False),
              patch.object(update.time, "sleep")):
            self.assertEqual(update.rename_into_vacated_path(source, target), target)
        self.assertEqual(rename.call_count, 2)


if __name__ == "__main__":
    unittest.main()

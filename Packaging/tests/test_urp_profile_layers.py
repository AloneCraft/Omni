import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import urp_profile_layers as layers

BASE = "6000.6.8f1-URP17.6.0"
OLDER = "6000.6.10f1-URP17.6.0"
NEWER = "6000.6.12f1-URP17.6.0"


def profile_files(profile, payload, parent=None, parent_id=""):
    files = {}
    record = {"profileId": profile, "verification": []}
    for prefix, kind in layers.LAYERS.items():
        manifest, physical = layers.manifest_for(profile, kind, payload, parent, parent_id=parent_id)
        folder = f"{prefix}/{profile}/"
        files.update({folder + path: data for path, data in physical.items()})
        record[kind + "Manifest"] = folder + "manifest.json"
        record[kind + "ResolvedHash"] = manifest["resolvedHash"]
        files[record[kind + "Manifest"]] = layers.json_bytes(manifest)
    files[f"Compatibility/{profile}.json"] = layers.json_bytes(record)
    return files


class UrpProfileLayersTests(unittest.TestCase):
    def test_parent_update_and_explicit_child_override(self):
        parent = {"shared.hlsl": b"original", "different.hlsl": b"base"}
        manifest, child = layers.manifest_for(
            "child", "shaders", {"shared.hlsl": b"original", "different.hlsl": b"child"}, parent)
        self.assertEqual(child, {"different.hlsl": b"child"})
        parent["shared.hlsl"] = b"updated"
        updated, rebuilt = layers.manifest_for("child", "shaders", child, parent)
        self.assertEqual(rebuilt, child)
        self.assertNotEqual(manifest["parentResolvedHash"], updated["parentResolvedHash"])
        self.assertEqual(updated["resolvedHash"],
                         layers.resolved_hash({"shared.hlsl": b"updated", "different.hlsl": b"child"}))

    def test_file_and_folder_markers_follow_parent_tree(self):
        parent = dict.fromkeys(["a.hlsl", "a.hlsl.meta", "Folder.meta", "Folder/a",
                                "Folder/a.meta", "Folder/Nested/b", "FolderSibling/a"], b"data")
        markers = dict.fromkeys(["a.hlsl.delete", "Folder.delete"], b"")
        for added in (False, True):
            if added:
                parent["Folder/new"] = b"new"
            manifest, output = layers.manifest_for("child", "shaders", markers, parent)
            self.assertEqual(output, markers)
            self.assertEqual(manifest["overrides"], [])
            self.assertEqual(set(manifest["deletes"]), parent.keys() - {"FolderSibling/a"})
            self.assertEqual(manifest["resolvedHash"], layers.resolved_hash({"FolderSibling/a": b"data"}))

    def test_conflicting_or_invalid_marker_is_rejected(self):
        parent = {"Folder/a": b"data", "a.hlsl": b"data"}
        for child in ({"Folder.delete": b"", "Folder/new": b"new"},
                      {"Folder.delete": b"", "Folder/a.delete": b""},
                      {"a.hlsl.delete": b"", "a.hlsl": b"updated"},
                      {"a.hlsl.delete": b"nonempty"}, {"absent.delete": b""}):
            with self.subTest(child=child), self.assertRaises(ValueError):
                layers.manifest_for("child", "shaders", child, parent)

    def test_distribution_rejects_stale_or_full_layer(self):
        root = "Shaders/URP/"
        base = root + BASE + "/"
        child = root + NEWER + "/"
        original = {"a": b"original"}
        files = layers.build_layers({**profile_files(BASE, original),
                                     **profile_files(NEWER, {"a.delete": b""}, original, BASE)})
        layers.validate(files)
        for replacement in ({base + "a": b"changed"},
                            {child + "manifest.json": json.dumps({"mode": "full"}).encode()},
                            {child + "a": b"original"},
                            {child + "a.delete": b"bad"}):
            with self.subTest(replacement=replacement), self.assertRaises(ValueError):
                layers.validate({**files, **replacement})

    def test_adding_an_older_complete_profile_preserves_the_existing_payload(self):
        newer = {"shared": b"12", "keep.meta": b"guid"}
        older = {"shared": b"10", "keep.meta": b"guid", "older-only": b"only", "older-only.meta": b"old-guid"}
        files = layers.build_layers({**profile_files(NEWER, newer), **profile_files(OLDER, older)})
        layers.validate(files)
        for prefix in layers.LAYERS:
            old_manifest = json.loads(files[f"{prefix}/{OLDER}/manifest.json"])
            new_manifest = json.loads(files[f"{prefix}/{NEWER}/manifest.json"])
            self.assertEqual(old_manifest["mode"], "full")
            self.assertEqual(new_manifest["parent"], OLDER)
            self.assertEqual(new_manifest["resolvedHash"], layers.resolved_hash(newer))
            self.assertEqual(new_manifest["deletes"], ["older-only", "older-only.meta"])
            self.assertEqual(files[f"{prefix}/{NEWER}/older-only.delete"], b"")
            self.assertNotIn(f"{prefix}/{NEWER}/keep.meta", files)

    def test_lost_parent_requires_fresh_manufacture(self):
        old = {"a": b"8"}
        orphan = profile_files(NEWER, {"a": b"12"}, old, BASE)
        orphan[f"Compatibility/{BASE}.json"] = profile_files(BASE, old)[f"Compatibility/{BASE}.json"]
        self.assertEqual(layers.missing_parents(orphan), [NEWER])
        with self.assertRaisesRegex(ValueError, "regenerate"):
            layers.build_layers(orphan)
        rebuilt = layers.build_layers(profile_files(NEWER, {"a": b"fresh", "b": b"new"}))
        self.assertEqual(json.loads(rebuilt[f"Converter/{NEWER}/manifest.json"])["mode"], "full")

    def test_partial_removal_and_inheritance(self):
        before = {"a": b"base"}
        files = {**profile_files(BASE, before), **profile_files(NEWER, {"a": b"override"}, before, BASE)}
        del files[f"Converter/{NEWER}/a"]
        updated = layers.build_layers(files)
        self.assertEqual(json.loads(updated[f"Converter/{NEWER}/manifest.json"])["resolvedHash"],
                         layers.resolved_hash(before))
        broken = {path: data for path, data in files.items() if not path.startswith(f"Converter/{NEWER}/")}
        with self.assertRaisesRegex(ValueError, "paired"):
            layers.build_layers(broken)


if __name__ == "__main__":
    unittest.main()

import csv
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest

import accept
import image_report


class OriginalProjectTests(unittest.TestCase):
    def setUp(self):
        root = TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.root = Path(root.name).resolve()

    def project(self, name, unity, *, use_log=False):
        source = self.root / name
        for folder in accept.INPUT_DIRS:
            (source / folder).mkdir(parents=True)
        (source / "Packages/manifest.json").write_text('{"dependencies": {}}', encoding="utf-8")
        if use_log:
            (source / "Logs").mkdir()
            (source / "Logs/Editor.log").write_text(f"Version is '{unity} (237b6593792b) revision 1'", encoding="utf-8")
        else:
            (source / "ProjectSettings/ProjectVersion.txt").write_text(f"m_EditorVersion: {unity}\n", encoding="utf-8")
        return source

    def test_same_original_inventory_with_editor_specific_downgrade_exclusion(self):
        source = self.project("VR", "6000.6.8f1", use_log=True)
        future = self.project("FutureProject", "6000.7.0b8")
        available, excluded = accept.original_projects(self.root, "6000.7.0b7")
        self.assertEqual(available, {"VR": source})
        self.assertIn("NotApplicable", excluded["FutureProject"])
        available, excluded = accept.original_projects(self.root, "6000.7.0b8")
        self.assertEqual(available, {"VR": source, "FutureProject": future})
        self.assertFalse(excluded)

    def test_disposable_project_pins_urp_and_freezes_native_harness(self):
        source = self.project("Universal3Dsample", "6000.6.8f1")
        run = self.root / "run"
        run.mkdir()
        execution = accept.Execution.__new__(accept.Execution)
        execution.config = {"projectInputs": self.root}
        execution.profile = {"urp": "17.7.0"}
        execution.sources = {source.name: source}
        execution.inputs = {"sources": {source.name: {"sha256": accept.digest_tree(source, accept.INPUT_DIRS)}}}
        execution.temp = self.root / "work"
        execution.names = []
        execution.sample_runner = SimpleNamespace()  # No versioned rewrite is needed for original projects.
        execution.freeze_sample_harness(run)
        copied = execution.new_project(run, source.name)
        self.assertEqual(accept.read(copied / "Packages/manifest.json")["dependencies"][accept.URP_PACKAGE], "17.7.0")
        self.assertEqual(accept.read(source / "Packages/manifest.json")["dependencies"], {})
        self.assertEqual((copied / "Assets/OmniAcceptance/Editor/SampleAcceptance.cs").read_bytes(),
                         (accept.HERE / "SampleAcceptance.cs").read_bytes())

    def test_index_links_webp_and_includes_cases_without_evidence(self):
        evidence = self.root / "samples-1/results/VR"
        (evidence / "perceptual-review").mkdir(parents=True)
        (evidence / "perceptual-review/demo-不合格.webp").touch()
        (self.root / "report.json").write_text(json.dumps({"stages": {"samples": {"status": "Failed"}}}), encoding="utf-8")
        (self.root / "sample-attempts.json").write_text(json.dumps([{
            "stage": "samples", "sample": "VR", "outcome": "Failed",
            "reason": "Mismatch & missing pixels", "evidence": str(evidence),
        }]), encoding="utf-8")
        image_report.write_run_index(self.root, "6000.6.8f1", ["VR", "Other"], ["samples"], "Exit 1", None)
        html = (self.root / "index.html").read_text(encoding="utf-8")
        self.assertIn("demo-不合格.webp</a>", html)
        self.assertIn("Mismatch &amp; missing pixels", html)
        self.assertIn("<td>Other<td>NotRun", html)

    def test_full_index_reconciles_frozen_scenes_with_completed_and_blocked_attempts(self):
        sample = "urpfog"
        captured, blocked, excluded = (f"Assets/{name}.unity" for name in ("Captured", "Blocked", "HDRP"))
        editor, player = (self.root / "results" / stage for stage in ("editor", "player"))
        editor.mkdir(parents=True)
        player.mkdir()
        input_identity = {"sha256": "original-project"}
        inventory = self.root / "scene-inventory.json"
        accept.harness.write(inventory, {
            "candidateSha256": "signed-core", "stages": ["render", "samples", "player"],
            "projects": {sample: {"sourceTreeSha256": input_identity["sha256"], "scenes": [
                {"path": captured, "sha256": "captured-scene"},
                {"path": blocked, "sha256": "blocked-scene"},
                {"path": excluded, "sha256": "hdrp-scene", "exclusion": "HDRP outside URP support"},
            ]}},
        })
        report = {"inputs": {"packageSha256": "signed-core", "requested": [sample], "sources": {sample: input_identity}},
                  "sceneInventorySha256": accept.harness.sha(inventory),
                  "stages": {"samples": {"status": "Failed"}, "player": {"status": "Passed"}}}
        attempts = [
            {"stage": "samples", "sample": sample, "outcome": "Failed", "evidence": str(editor),
             "reason": "Scene loading stopped on import"},
            {"stage": "player", "sample": sample, "outcome": "Passed", "evidence": str(player), "reason": ""},
        ]
        accept.harness.write(editor / "visual-parity.json", {"rows": [{
            "scene": captured, "outcome": "Failed", "steps": {"convert": {
                "outcome": "Failed", "reason": "Perceptual limits exceeded", "different": 0.025,
                "perceptual": {"totalPixels": 10000},
            }, "restore": {"outcome": "Passed", "different": 0, "differentPixels": 0}},
        }]})
        accept.harness.write(player / "build.json", {"scenes": [captured]})
        accept.harness.write(self.root / "report.json", report)
        accept.harness.write(self.root / "sample-attempts.json", attempts)
        image_report.write_run_index(self.root, "6000.6.8f1", [sample], ["samples", "player"], "Exit 1", None)
        with (self.root / "scene-ledger.csv").open(encoding="utf-8", newline="") as stream:
            rows = {row["scene"]: row for row in csv.DictReader(stream)}
        self.assertEqual(set(rows), {captured, blocked, excluded})
        self.assertEqual(rows[captured]["convertRgbOverThresholdMax"], "250")
        self.assertEqual(rows[captured]["restoreRgbOverThresholdMax"], "0")
        self.assertEqual(rows[captured]["editorReason"], "Perceptual limits exceeded")
        self.assertEqual(rows[captured]["playerSampleOutcome"], "Passed")
        self.assertEqual(rows[captured]["playerSceneOutcome"], "Unavailable")
        self.assertIn("comparison evidence", rows[captured]["playerReason"])
        self.assertEqual(rows[blocked]["editorReason"], "Scene loading stopped on import")
        self.assertEqual(rows[blocked]["playerSceneOutcome"], "NotRun")
        self.assertEqual(rows[excluded]["playerSceneOutcome"], "NotApplicable")
        self.assertIn('href="scene-ledger.csv"', (self.root / "index.html").read_text(encoding="utf-8"))

        attempts[-1].update(outcome="Failed", reason="The Overlay contribution was missing")
        report["stages"]["player"]["status"] = "Failed"
        accept.harness.write(player / "fog-player-pair.json", {"outcome": "Failed", "rows": [
            {"scene": captured, "passed": False, "differentPixels": 0},
        ]})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            first = next(csv.DictReader(stream))
        self.assertEqual(first["playerSceneOutcome"], "Failed")
        self.assertEqual(first["playerPairRgbOverThreshold"], "0")
        self.assertEqual(first["playerPairReceipt"], "results/player/fog-player-pair.json")

        attempts[-1].update(outcome="Unavailable", reason="A fog control is missing")
        accept.harness.write(player / "build.json", {"scenes": [captured, blocked]})
        accept.harness.write(player / "fog-player-pair.json", {"outcome": "Unavailable", "rows": [
            {"scene": captured, "outcome": "Unavailable", "reason": "The fog camera receipt is missing"},
            {"scene": blocked, "passed": True, "differentPixels": 0},
        ]})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            rows = {row["scene"]: row for row in csv.DictReader(stream)}
        self.assertEqual(rows[captured]["playerSceneOutcome"], "Unavailable")
        self.assertEqual(rows[captured]["playerReason"], "The fog camera receipt is missing")
        self.assertEqual(rows[captured]["playerPairRgbOverThreshold"], "")
        self.assertEqual(rows[blocked]["playerSceneOutcome"], "Passed")
        self.assertEqual(rows[blocked]["playerPairRgbOverThreshold"], "0")

        accept.harness.write(player / "standard-player-check.json", {"scenes": {
            blocked: {"outcome": "Failed", "reason": "Standard Player reported a load error"},
        }})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            rows = {row["scene"]: row for row in csv.DictReader(stream)}
        self.assertEqual(rows[blocked]["playerSceneOutcome"], "Failed")
        self.assertEqual(rows[blocked]["playerSceneCheckReceipt"], "results/player/standard-player-check.json")

        report["stages"] = {"render": {"status": "Failed", "reason": "Representative material mismatch"}}
        with image_report.write_scene_ledger(self.root, report, []).open(encoding="utf-8", newline="") as stream:
            first = next(csv.DictReader(stream))
        self.assertEqual(first["editorImageOutcome"], "NotRun")
        self.assertEqual(first["editorReason"], "Blocked by render: Representative material mismatch")
        report["stages"] = {"samples": {"status": "Failed", "notRun": [sample],
                                        "infrastructureFailure": "Memory threshold reached"}}
        with image_report.write_scene_ledger(self.root, report, []).open(encoding="utf-8", newline="") as stream:
            first = next(csv.DictReader(stream))
        self.assertEqual(first["editorReason"], "Memory threshold reached")
        self.assertEqual(first["playerReason"], "Blocked by samples: Memory threshold reached")
        inventory.write_text("{}", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "inventory fingerprint differs"):
            image_report.write_scene_ledger(self.root, report, attempts)

    def test_scene_ledger_preserves_completed_and_failed_scenes_from_the_same_player(self):
        sample = "ordinary"
        scenes = [f"Assets/{name}.unity" for name in ("Healthy", "LoadFailed", "NoImage", "OutsideBuild")]
        player = self.root / "results/player"
        player.mkdir(parents=True)
        inventory = self.root / "scene-inventory.json"
        accept.harness.write(inventory, {
            "candidateSha256": "signed-core", "stages": ["samples", "player"],
            "projects": {sample: {"sourceTreeSha256": "source", "scenes": [
                {"path": scene, "sha256": "scene-file"} for scene in scenes],
            }},
        })
        report = {"inputs": {"packageSha256": "signed-core", "requested": [sample],
                             "sources": {sample: {"sha256": "source"}}},
                  "sceneInventorySha256": accept.harness.sha(inventory),
                  "stages": {"samples": {"status": "Passed"}, "player": {"status": "Failed"}}}
        attempts = [{"stage": "player", "sample": sample, "outcome": "Failed", "evidence": str(player),
                     "reason": "Player exited with a non-zero code"}]
        accept.harness.write(player / "build.json", {"scenes": scenes[:3], "result": "Succeeded"})
        accept.harness.write(player / "player-check.json", {"scenes": {
            scene: {"index": index, "outcome": outcome, "reason": reason}
            for index, (scene, outcome, reason) in enumerate(zip(scenes[:3], ("Passed", "Failed", "Unavailable"),
                ("Capture recorded", "Loaded the wrong scene", "No image"), strict=True))
        }})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            rows = list(csv.DictReader(stream))
        self.assertEqual([row["playerSceneOutcome"] for row in rows], ["Passed", "Failed", "Unavailable", "NotRun"])
        self.assertEqual([row["playerSampleOutcome"] for row in rows], ["Failed"] * 4)
        self.assertEqual(rows[1]["playerReason"], "Loaded the wrong scene")
        self.assertEqual(rows[1]["playerSceneCheckReceipt"], "results/player/player-check.json")
        self.assertEqual(rows[3]["playerReason"], "The scene was outside the authored Player build")

    def test_grass_scene_requires_the_near_comparison_when_scheduled(self):
        scene = image_report.sample_visual.GRASS_SCENE
        player = self.root / "results/player"
        player.mkdir(parents=True)
        inventory = self.root / "scene-inventory.json"
        accept.harness.write(inventory, {"candidateSha256": "signed-core", "stages": ["samples", "player"],
            "projects": {"grass": {"sourceTreeSha256": "source", "scenes": [{"path": scene, "sha256": "scene"}]}}})
        report = {"inputs": {"packageSha256": "signed-core", "requested": ["grass"], "grassNearView": True,
                             "sources": {"grass": {"sha256": "source"}}},
                  "sceneInventorySha256": accept.harness.sha(inventory), "stages": {"player": {"status": "Passed"}}}
        attempts = [{"stage": "player", "sample": "grass", "outcome": "Passed", "evidence": str(player)}]
        accept.harness.write(player / "build.json", {"scenes": [scene], "result": "Succeeded"})
        accept.harness.write(player / "grass-player-pair.json", {"outcome": "Passed", "reason": "Usual view passed"})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            first = next(csv.DictReader(stream))
        self.assertEqual(first["playerSceneOutcome"], "Unavailable")
        self.assertIn("grass-near-player-pair.json", first["playerReason"])

        accept.harness.write(player / "grass-near-player-pair.json", {"outcome": "Passed", "reason": "Near view passed"})
        with image_report.write_scene_ledger(self.root, report, attempts).open(encoding="utf-8", newline="") as stream:
            first = next(csv.DictReader(stream))
        self.assertEqual(first["playerSceneOutcome"], "Passed")


if __name__ == "__main__":
    unittest.main()

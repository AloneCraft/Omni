import json
import re
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

import work_plan


class WorkPlanTests(unittest.TestCase):
    def setUp(self):
        self.directory = TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.sources = {}
        for name in ("grass", "variant"):
            project = self.root / name
            for relative in ("Assets/Scenes/Common.unity", "Assets/Radial/Generated.unity"):
                scene = project / relative
                scene.parent.mkdir(parents=True, exist_ok=True)
                scene.write_text("same contents", encoding="utf-8")
            self.sources[name] = project
        self.inputs = {"environment": {"unity": "6000.6.8f1", "revision": "test"},
                       "sources": {"grass": {"sha256": "tree-a"}, "variant": {"sha256": "tree-b"}}}

    def test_matching_scene_bytes_do_not_reuse_another_projects_evidence(self):
        result = work_plan.build(self.inputs, self.sources, ({"stage": "samples", "action": "Execute"},))
        self.assertEqual(result["counts"]["sceneSlots"], 2)
        self.assertEqual(result["counts"]["distinctSceneContents"], 1)
        self.assertEqual(result["counts"]["editorSceneOperations"], 12)
        candidate, = result["crossProjectCandidates"]
        self.assertEqual(candidate["decision"], "IndependentExecution")
        self.assertEqual(candidate["reason"], "ProjectInputsDiffer")
        self.assertNotIn("Assets/Radial/Generated.unity", str(result))

    def test_scene_exclusion_prefixes_follow_the_editor_capture(self):
        source = Path(work_plan.__file__).with_name("SampleAcceptance.cs").read_text(encoding="utf-8")
        method = source.split("static string Exclusion(string path)", 1)[1].split("static void", 1)[0]
        stated = re.findall(r'path\.StartsWith\("([^"]+)"', method)
        self.assertEqual(tuple(stated), work_plan.EXCLUDED_SCENE_PREFIXES)

    def test_pipeline_exclusion_keeps_slot_and_reason_without_scheduling_rendering(self):
        relative, reason = next(iter(work_plan.UNSUPPORTED_SAMPLE_SCENES.items()))
        scene = self.sources["variant"] / relative
        scene.parent.mkdir(parents=True)
        scene.write_text("out of scope", encoding="utf-8")
        stages = ({"stage": "samples", "action": "Execute"}, {"stage": "player", "action": "Execute"})
        result = work_plan.build(self.inputs, self.sources, stages)
        self.assertEqual(result["counts"]["sceneSlots"], 3)
        self.assertEqual(result["counts"]["outOfScopeSceneSlots"], 1)
        self.assertEqual(result["counts"]["editorSceneOperations"], 12)
        self.assertEqual(result["counts"]["playerSceneOperations"], 3)
        excluded, = (row for row in result["samples"]["variant"]["scenes"] if row["path"] == relative)
        self.assertEqual(excluded["exclusion"], reason)

    def test_grass_player_has_two_builds_and_two_separate_executions(self):
        result = work_plan.build(self.inputs, self.sources, ({"stage": "player", "action": "Execute"},))
        self.assertEqual(result["counts"]["playerBuilds"], 3)
        self.assertEqual(result["counts"]["playerLaunches"], 3)
        self.assertEqual(result["counts"]["playerSceneOperations"], 3)
        grass = result["samples"]["grass"]["player"]
        self.assertEqual([item["mode"] for item in grass["builds"]], ["standard", "omni"])
        self.assertEqual(result["platforms"]["WebGPU"], "OutOfScope")

    def test_water_player_has_standard_and_omni_builds(self):
        sources = {"water": self.sources["variant"]}
        inputs = {**self.inputs, "sources": {"water": self.inputs["sources"]["variant"]}}
        result = work_plan.build(inputs, sources, ({"stage": "samples", "action": "Execute"},
                                                   {"stage": "player", "action": "Execute"}))
        self.assertEqual(result["samples"]["water"]["editor"]["launches"][:2], ["prepare-water-baseline", "baseline"])
        self.assertEqual(result["counts"]["editorSceneOperations"], 6)
        self.assertEqual(result["counts"]["playerBuilds"], 2)
        self.assertEqual(result["counts"]["playerLaunches"], 2)
        self.assertEqual(result["counts"]["playerSceneOperations"], 2)
        builds = result["samples"]["water"]["player"]["builds"]
        self.assertEqual([item["mode"] for item in builds], ["standard", "omni"])

    def test_fantasy_prepares_the_loader_pipeline_before_the_baseline(self):
        sources = {"fantasy": self.sources["variant"]}
        inputs = {**self.inputs, "sources": {"fantasy": self.inputs["sources"]["variant"]}}
        result = work_plan.build(inputs, sources, ({"stage": "samples", "action": "Execute"},))
        editor = result["samples"]["fantasy"]["editor"]
        self.assertEqual(editor["launches"][:2], ["prepare-loader-pipeline", "baseline"])
        self.assertEqual(editor["sceneSteps"], list(work_plan.EDITOR_SCENE_STEPS))
        self.assertEqual(result["counts"]["editorLaunches"], 8)

    def test_same_run_uses_only_the_explicitly_verified_checkpoint(self):
        steps = ({"stage": "samples", "action": "Execute", "samples": {"grass": "Reuse", "variant": "Execute"},
                  "sampleEvidence": {"grass": "saved-proof"}},)
        result = work_plan.build(self.inputs, self.sources, steps)
        grass = result["samples"]["grass"]["editor"]
        self.assertEqual(grass["action"], "Reuse")
        self.assertEqual(grass["evidence"], "saved-proof")
        self.assertEqual(result["counts"]["editorSceneOperations"], 12)
        self.assertEqual(result["counts"]["editorSceneOperationsToExecute"], 6)

    def test_grass_shares_one_editor_across_the_four_switch_steps(self):
        self.inputs["environment"]["converterProfile"] = "fixture"
        result = work_plan.build(self.inputs, self.sources, ({"stage": "samples", "action": "Execute"},))
        grass = result["samples"]["grass"]["editor"]
        self.assertEqual(grass["launches"], ["baseline", "import", "installed", "prepare-converter", "grass-lifecycle"])
        self.assertEqual(result["counts"]["editorLaunchesToExecute"], 13)

    def test_grass_editor_views_add_two_independent_capture_launches(self):
        self.inputs["grassNearView"] = True
        result = work_plan.build(self.inputs, self.sources, ({"stage": "samples", "action": "Execute"},))
        grass = result["samples"]["grass"]["editor"]
        self.assertEqual(grass["launches"][-2:], ["grass-editor-standard", "grass-editor-radial"])
        self.assertEqual(grass["grassEditorViews"], ["authored", "near"])
        self.assertEqual(grass["sceneSteps"][-2:], ["grass-editor-standard", "grass-editor-radial"])

    def test_legacy_preview_uses_only_reuse_decisions_verified_by_the_saved_runner(self):
        inputs = {**self.inputs, "requested": list(self.sources)}
        for name, path in self.sources.items():
            inputs["sources"][name]["path"] = str(path)
        (self.root / "report.json").write_text(json.dumps({"inputs": inputs}), encoding="utf-8")
        checkpoints = {"samples": {"grass": {"evidence": "verified-grass"},
                                   "variant": {"evidence": "historic-variant"}}}
        (self.root / "sample-progress.json").write_text(json.dumps(checkpoints), encoding="utf-8")
        plan = {"matchingIdentity": True, "stages": [
            {"stage": "samples", "action": "Execute", "samples": {"grass": "Reuse", "variant": "Execute"}},
            {"stage": "player", "action": "Execute"}]}

        work_plan.add_saved_run_inventory(plan, self.root)

        inventory = plan["workPlan"]
        self.assertEqual(inventory["samples"]["grass"]["editor"]["evidence"], "verified-grass")
        self.assertIsNone(inventory["samples"]["variant"]["editor"]["evidence"])
        self.assertEqual(inventory["counts"]["editorSceneOperationsToExecute"], 6)
        self.assertEqual(inventory["counts"]["playerBuildsToExecute"], 3)
        self.assertEqual(inventory["crossProjectCandidates"][0]["decision"], "IndependentExecution")

    def test_identical_project_inputs_still_require_runtime_proof(self):
        self.inputs["sources"]["variant"]["sha256"] = "tree-a"
        result = work_plan.build(self.inputs, self.sources, ({"stage": "samples", "action": "Execute"},))
        candidate, = result["crossProjectCandidates"]
        self.assertEqual(candidate["reason"], "RuntimeIdentityUnverified")
        self.assertEqual(candidate["decision"], "IndependentExecution")


if __name__ == "__main__":
    unittest.main()

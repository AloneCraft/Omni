import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

import accept
import priority_plan as priority


def work():
    return {"candidateSha256": "core", "environment": {"unity": "6000.6.8f1"}, "samples": {
        name: {"sourceTreeSha256": name, "scenes": [{"path": f"Assets/{scene}.unity"}],
               "editor": {"action": status, "sceneSteps": ["reenter"], "launches": ["reenter"],
                          "evidence": "checkpoint" if status == "Reuse" else None},
               "player": {"action": "Execute", "builds": [{"mode": "omni"}]}}
        for name, scene, status in [("other", "Other", "Execute"), ("convsss", "LargeWorld", "Execute"),
                                    ("a", "Other", "Execute"), ("saved", "LargeWorld", "Reuse")]}}


class PriorityPlanTests(unittest.TestCase):
    def test_known_change_paths_map_to_a_tested_feature(self):
        self.assertIn("reenter", priority.change_features("Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs"))
        self.assertIn("large-world", priority.change_features("Assets/Radial/Runtime/FloatingOriginShift.cs"))
        self.assertEqual(priority.change_features("DevelopmentDocs/OmniUniversalInvariants.md"), [])

    def test_rechecked_coverage_preserves_known_incident_points(self):
        policy = {"coverage": {"samples": {"convsss": {"status": "ObservedSameConditions", "evidence": "observation"}}},
                  "caseMetadata": {"samples": {"a": {"impact": 0, "reason": "Limited visual differences"}}},
                  "incidents": {"samples": {"a": {"score": 2, "evidence": "failure log"}}}}
        result = priority.build(work(), policy, [], [])
        entries = {row["sample"]: row for row in result["execution"] if row["stage"] == "samples"}
        self.assertEqual(entries["convsss"]["points"]["unverified"], 0)
        self.assertEqual(entries["convsss"]["points"]["incident"], 2)
        self.assertEqual(entries["a"]["points"]["impact"], 0)
        self.assertEqual(entries["a"]["points"]["incident"], 2)
        self.assertEqual(entries["a"]["incidentEvidence"], "failure log")

    def test_known_problem_and_cost_precede_general_player(self):
        run = work()
        plan = priority.build(run, {"changes": [{"path": "Assets/Manager.cs", "features": ["reenter"]}]}, [
            {"phase": "editorProcess.reenter", "seconds": 120, "sample": "convsss",
             "unity": "6000.6.8f1", "runId": "a", "sourceSha256": "convsss", "core": "core"},
            {"phase": "editorProcess.reenter", "seconds": 60, "sample": "convsss",
             "unity": "6000.6.8f1", "runId": "a", "sourceSha256": "convsss", "core": "core"}], [])
        first = plan["execution"][0]
        self.assertEqual((first["stage"], first["sample"]), ("samples", "convsss"))
        self.assertEqual(first["points"], dict(change=2, incident=2, impact=2, unverified=2))
        self.assertEqual(first["additionalMinutes"], 1.5)
        self.assertEqual(first["priority"], 28 / 2.5)
        self.assertEqual([row["sample"] for row in plan["execution"] if row["stage"] == "samples"],
                         ["convsss", "a", "other"])
        self.assertEqual(plan["reuse"][0]["evidence"], "checkpoint")
        self.assertIsNone(plan["execution"][-1]["priority"])
        self.assertEqual(priority.order(plan, "player", list(run["samples"])),
                         ["a", "convsss", "other", "saved"])

    def test_upgrade_uses_668_initially_and_local_measurements_when_present(self):
        base = {"phase": "playerProcess.omni", "seconds": 19, "sample": "a", "unity": "6000.6.8f1"}
        key = ("playerProcess.omni", "a", "new", "6000.6.12f1", "new")
        result = priority.estimate(key, [base])
        self.assertEqual(result["basis"], "Unity668InitialEstimate")
        self.assertEqual(result["seconds"], 19)
        local = dict(base, seconds=25, unity="6000.6.12f1")
        self.assertEqual(priority.estimate(key, [base, local])["seconds"], 25)

    def test_frozen_order_detects_modification_and_does_not_need_history(self):
        plan = priority.build(work(), {"changes": []}, [], ["other"])
        with tempfile.TemporaryDirectory() as temporary:
            run = Path(temporary)
            digest = priority.freeze(run, plan)
            self.assertEqual(priority.load(run, digest), plan)
            self.assertEqual(priority.order(plan, "samples", list(work()["samples"]))[0], "other")
            self.assertEqual(priority.order(priority.load(run, digest), "samples", list(work()["samples"])),
                             priority.order(plan, "samples", list(work()["samples"])))
            (run / priority.PLAN_FILE).write_text("{}", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Frozen priority plan"):
                priority.load(run, digest)

    def test_sample_runner_reopens_frozen_order_and_reuses_completed_case(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary).resolve()
            execution = object.__new__(accept.Execution)
            execution.run = root / "run"
            execution.run.mkdir()
            execution.temp = root / "projects"
            execution.args = SimpleNamespace(first_samples=[])
            execution.names = ["slow", "fast", "remaining"]
            execution.sample_runner = SimpleNamespace(load_harness=lambda run: None)
            plan = {"execution": [
                {"stage": "samples", "sample": name} for name in ("fast", "slow", "remaining")],
                "reuse": [], "firstSamples": []}
            digest = priority.freeze(execution.run, plan)
            execution.priority = priority.load(execution.run, digest)
            seen = []

            def sample(attempt, name):
                seen.append(name)
                if name == "slow" and seen.count("slow") == 1:
                    raise SystemExit(2)
                project = execution.temp / name
                for directory in accept.INPUT_DIRS:
                    (project / directory).mkdir(parents=True, exist_ok=True)
                accept.harness.write(attempt / "results" / name / "player-input.json", {"path": str(project)})
                return {"outcome": "Passed"}

            execution.sample = sample
            with self.assertRaises(SystemExit):
                execution.sample_stage("samples")
            execution.priority = priority.load(execution.run, digest)
            result = execution.sample_stage("samples")
            self.assertEqual(result["status"], "Passed")
            self.assertEqual(seen, ["fast", "slow", "slow", "remaining"])
            self.assertTrue((Path(result["evidence"]) / "reused/fast.json").is_file())

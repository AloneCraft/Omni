import json
from datetime import datetime, timezone
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import progress
import run_measurements


def write(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value), encoding="utf-8")


def receipt(pid, duration=10):
    return {"processId": pid, "processStartFileTimeUtc": 100 + pid, "exitCode": 0,
            "started": "2026-12-06T00:00:00+00:00", "ended": f"2026-12-06T00:00:{duration:02d}+00:00"}


class MeasurementTests(unittest.TestCase):
    def setUp(self):
        self.directory = TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)

    def test_counts_prior_attempts_without_counting_a_reused_grass_process_four_times(self):
        first = self.root / "samples-first/results/grass"
        second = self.root / "samples-second/results/base"
        grass = receipt(10)
        write(first / "grass-lifecycle.process.json", grass)
        for step in ("convert", "repeat", "restore", "reenter"):
            write(first / f"{step}.process.json", {**grass, "processReceipt": "grass-lifecycle.process.json"})
            write(first / f"{step}.json", {"scenes": [{"path": "Assets/Grass.unity",
                  "timing": {"status": "Completed", "totalSeconds": 1.5, "openSeconds": 0.5}}]})
        write(self.root / "samples-second/reused/grass.json", {"evidence": str(first), "status": "Passed"})
        write(second / "baseline.process.json", receipt(11))
        data = run_measurements.observe(self.root, {"grass", "base"})
        self.assertEqual(data["counts"]["editorLaunchReceipts"], 2)
        self.assertEqual(data["counts"]["editorSceneReceipts"], 4)
        self.assertEqual(data["counts"]["checkpointReuseEvents"], 1)
        self.assertEqual(data["timing"]["editorProcess.grass-lifecycle"]["medianSeconds"], 10)
        self.assertEqual(data["timing"]["editorProcessOutsideScenes.grass-lifecycle"]["medianSeconds"], 4)

    def test_player_build_launch_and_scene_have_separate_measurements(self):
        case = self.root / "player-first/results/grass"
        for i, step in enumerate(("build-standard", "build")):
            write(case / f"{step}.process.json", receipt(20 + i, 30))
            write(case / f"{step}.json", {"result": "Succeeded", "buildPipelineSeconds": 20})
            write(case / f"{step}-player/process.json", receipt(30 + i))
            write(case / f"{step}-player/scene-0.timing.json", {"scene": "Assets/Grass.unity",
                  "status": "Completed", "totalSeconds": 4, "loadSeconds": 0.5, "captureSeconds": 1})
        data = run_measurements.observe(self.root, {"grass"})
        self.assertEqual(data["counts"]["playerBuildProcessReceipts"], 2)
        self.assertEqual(data["counts"]["playerLaunchReceipts"], 2)
        self.assertEqual(data["counts"]["playerSceneReceipts"], 2)
        self.assertEqual(data["timing"]["playerBuild.standard"]["medianSeconds"], 20)
        self.assertEqual(data["timing"]["playerProcess.omni"]["medianSeconds"], 10)
        self.assertEqual(data["timing"]["playerScene.loadSeconds.omni"]["medianSeconds"], 0.5)

    def test_measures_failed_build_preparation_and_timeout_separately(self):
        early = self.root / "player-first/results/base"
        failed = self.root / "player-first/results/mml"
        write(early / "build.process.json", dict(receipt(41, 45), exitCode=1))
        write(failed / "build.process.json", dict(receipt(42, 40), exitCode=1))
        pipeline = failed / "build.json"
        write(pipeline, {"result": "Failed", "buildPipelineSeconds": 25})
        write(failed / "build-player/process.json", dict(receipt(43, 50), exitCode=-1))

        data = run_measurements.observe(self.root, {"base", "mml"})

        self.assertEqual(data["timing"]["playerBuild.omni"]["medianSeconds"], 25)
        self.assertNotIn("playerBuildEditorProcess.omni", data["timing"])
        self.assertNotIn("playerProcess.omni", data["timing"])
        exits = data["nonpassingProcessMeasurements"]
        self.assertEqual([(row["seconds"], row["termination"]) for row in exits],
                         [(45, "NonzeroExit"), (40, "NonzeroExit"), (50, "TimedOut")])
        self.assertIsNone(exits[0]["buildPipelineReceipt"])
        self.assertEqual(Path(exits[1]["buildPipelineReceipt"]), pipeline.resolve())
        self.assertEqual(data["observations"][0]["buildPipelineResult"], "Failed")

    def test_classifies_unity_player_build_log_timing_separately_from_build_report(self):
        case = self.root / "player-first/results/grass"
        write(case / "build.process.json", receipt(22, 30))
        write(case / "build.json", {"result": "Succeeded"})
        log = case / "build.log"
        record = {"type": "PlayerBuildInfo", "version": 2, "phase": "Immediate", "success": True,
                  "processId": 22, "duration": 18873}
        log.write_text("##utp:" + json.dumps(dict(record, processId=21)) + "\n"
                       + "##utp:" + json.dumps(record) + "\n", encoding="utf-8")

        data = run_measurements.observe(self.root, {"grass"})

        self.assertNotIn("playerBuild.omni", data["timing"])
        self.assertEqual(data["timing"]["playerBuildLog.omni"]["medianSeconds"], 18.873)
        observation = next(row for row in data["observations"] if row["phase"] == "playerBuildLog.omni")
        self.assertEqual(Path(observation["evidence"]), log.resolve())

    def test_startup_and_initial_import_use_editor_log_subtimings(self):
        case = self.root / "samples-first/results/base"
        log = case / "baseline.log"
        write(case / "baseline.process.json", dict(receipt(10), log=str(log)))
        log.write_text('Asset Pipeline Refresh (id=1): Total: 4.375 seconds - Initiated by InitialRefreshV2\n'
                       '##utp:{"type":"ProjectInfo","processId":11,"projectLoad":99}\n'
                       '##utp:{"type":"ProjectInfo","processId":10,"projectLoad":6,"assetDatabaseRefresh":4.375}\n',
                       encoding="utf-8")
        timings = run_measurements.observe(self.root, {"base"})["timing"]
        self.assertEqual(timings["editorStartup.initialRefresh.baseline"]["medianSeconds"], 4.375)
        self.assertEqual(timings["editorStartup.projectLoad.baseline"]["medianSeconds"], 6)
        self.assertEqual(timings["editorProcess.baseline"]["medianSeconds"], 10)

    def test_estimates_distinguish_queue_unknown_time_and_remaining_execution(self):
        plan = {"samples": {"grass": {"editor": {"action": "Execute", "launches": ["baseline"]},
                                     "player": {"action": "Execute", "builds": [{"mode": "standard"}]}}}}
        metrics = {"timing": {"editorProcess.baseline": {"medianSeconds": 20}}}
        result = run_measurements.remaining(plan, metrics, set(), set(), "Waiting")
        self.assertFalse(result["fullyMeasured"])
        self.assertEqual(result["knownExecutionSeconds"], 20)
        self.assertIn("playerBuildEditorProcess.standard", result["unmeasured"])
        self.assertIn("playerProcess.standard", result["unmeasured"])
        self.assertEqual(result["externalWait"], "SharedResources")

    def test_progress_rejects_a_different_candidate_and_shows_player_checkpoint(self):
        write(self.root / "report.json", {"inputs": {"packageSha256": "core", "environment": {"unity": "a"},
              "requested": ["grass"], "sources": {"grass": {"sha256": "source"}}}, "stages": {}})
        write(self.root / "sample-attempts.json", [{"stage": "player", "sample": "grass",
              "outcome": "Failed", "evidence": "earlier"}, {"stage": "player", "sample": "grass",
              "outcome": "Passed", "evidence": "verified"}])
        write(self.root / "player-second/reused/grass.json", {"status": "Passed", "evidence": "verified"})
        plan = {"candidateSha256": "different", "environment": {"unity": "a"}, "samples": {
            "grass": {"sourceTreeSha256": "source", "editor": {"action": "NotScheduled"},
                      "player": {"action": "Reuse"}}}}
        with self.assertRaisesRegex(ValueError, "candidate"):
            progress.summarize(self.root, plan)
        plan["candidateSha256"] = "core"
        result = progress.summarize(self.root, plan)
        player = next(row for row in result["sampleStages"] if row["stage"] == "player")
        self.assertEqual(player["status"], "Passed")
        self.assertEqual(player["checkpointEvidence"], "verified")
        self.assertEqual(player["nonPassingAttempts"][0]["evidence"], "earlier")

    def test_earlier_failed_gate_reports_an_unresolved_wait_after_the_run_ends(self):
        write(self.root / "report.json", {"inputs": {"packageSha256": "core", "environment": {},
              "requested": ["grass"]}, "stages": {"samples": {"status": "Failed"}}})
        plan = {"candidateSha256": "core", "environment": {}, "samples": {
            "grass": {"sourceTreeSha256": None, "editor": {"action": "Execute", "launches": ["baseline"]},
                      "player": {"action": "Execute", "builds": [{"mode": "standard"}]}}}}
        result = progress.summarize(self.root, plan, "Failed")
        self.assertEqual(result["remaining"]["detail"]["externalWait"], "UnresolvedGate")
        self.assertIsNone(result["remaining"]["detail"]["externalWaitSeconds"])

    def test_progress_uses_broker_history_to_avoid_a_stale_active_sample(self):
        write(self.root / "report.json", {"inputs": {"requested": ["grass"]}, "stages": {"samples": {}}})
        marker = self.root / "samples-first/corpus-execution.json"
        write(marker, {"stage": "samples", "activeSample": "grass"})
        timestamp = datetime(2026, 12, 6, tzinfo=timezone.utc).timestamp()
        os.utime(marker, (timestamp, timestamp))
        tasks = [
            {"status": "Cancelled", "startedAt": "2026-12-05T23:00:00+00:00",
             "endedAt": "2026-12-06T00:03:00+00:00"},
            {"status": "Running", "startedAt": "2026-12-06T00:10:00+00:00"},
        ]
        report = progress.summarize(self.root, broker_tasks=tasks)
        self.assertIsNone(report["progress"]["running"])
        self.assertEqual(report["progress"]["interrupted"], "grass")

    def test_interrupted_render_keeps_passed_prerequisites_and_blocks_eta(self):
        report_file = self.root / "report.json"
        write(report_file, {"inputs": {"packageSha256": "core", "environment": {}, "requested": ["grass"]},
                            "stages": {"environment": {"status": "Passed"}, "shaders": {"status": "Passed"},
                                       "render": {"status": "NotRun"}, "samples": {"status": "NotRun"}}})
        marker = self.root / "render-current/results/grass/active-process.json"
        write(marker, {"started": "2026-12-06T00:02:00+00:00"})
        write(self.root / "environment-earlier/results/grass/active-process.json",
              {"started": "2026-12-06T00:02:30+00:00"})
        task = {"id": "this-attempt", "status": "Cancelled", "reason": "File IPC coordinator unavailable",
                "startedAt": "2026-12-06T00:01:00+00:00", "endedAt": "2026-12-06T00:03:00+00:00"}
        write(self.root / "broker-result.json", {"task": task})
        plan = {"candidateSha256": "core", "environment": {}, "samples": {
            "grass": {"sourceTreeSha256": None, "editor": {"action": "Execute", "launches": ["baseline"]},
                      "player": {"action": "NotScheduled"}}}}

        result = progress.summarize(self.root, plan)

        self.assertEqual(result["stages"], {"environment": "Passed", "shaders": "Passed",
                                            "render": "Interrupted", "samples": "NotRun"})
        self.assertEqual(result["stageInterruption"], {"stage": "render", "sample": "grass",
            "evidence": str(marker.relative_to(self.root)), "taskId": "this-attempt",
            "status": "Cancelled", "reason": "File IPC coordinator unavailable"})
        self.assertEqual(result["remaining"]["detail"]["externalWait"], "UnresolvedGate")
        self.assertEqual(progress.read(report_file)["stages"]["render"]["status"], "NotRun")

    def test_early_interruption_does_not_override_a_newer_waiting_attempt(self):
        write(self.root / "report.json", {"inputs": {"requested": ["grass"]},
                                         "stages": {"environment": {"status": "NotRun"}}})
        write(self.root / "environment-earlier/results/grass/active-process.json",
              {"started": "2026-12-06T00:02:00+00:00"})
        tasks = [
            {"status": "Cancelled", "startedAt": "2026-12-06T00:01:00+00:00",
             "endedAt": "2026-12-06T00:03:00+00:00"},
            {"status": "Waiting", "submittedAt": "2026-12-06T00:05:00+00:00"},
        ]

        result = progress.summarize(self.root, broker_status="Waiting", broker_tasks=tasks)

        self.assertIsNone(result["stageInterruption"])
        self.assertEqual(result["stages"]["environment"], "NotRun")


if __name__ == "__main__":
    unittest.main()

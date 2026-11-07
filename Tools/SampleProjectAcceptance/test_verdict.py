"""Control tests for the release verdict and the candidate receipt (synthetic evidence, no Unity)."""
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
from unittest import mock

import accept
import provenance
import verdict

SAMPLES = ["base", "grass"]


def write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data), encoding="utf-8")


def archive(path, revision="abc"):
    body = json.dumps({"name": "com.omni.rendering", "version": "0.1.0",
                       "repository": {"revision": revision}}).encode()
    with tarfile.open(path, "w:gz") as tar:
        info = tarfile.TarInfo("package/package.json")
        info.size = len(body)
        tar.addfile(info, io.BytesIO(body))


class Fixture:
    def __init__(self, root):
        self.root = Path(root)
        self.results = self.root / "results"
        self.archive = self.root / "Omni.tgz"
        archive(self.archive)
        self.sha = provenance.sha(self.archive)
        self.catalog = self.root / "samples.json"
        write(self.catalog, {"samples": [{"name": n, "role": "convert"} for n in SAMPLES]
                             + [{"name": "hdrp", "role": "exclude"}]})
        self.receipt = self.root / "receipt.json"
        write(self.receipt, {"packageSha256": self.sha, "signed": True, "sourceClean": True,
                             "packageRevision": "abc", "commit": "abc"})
        self.run = self.make_run("formal")
        evidence = self.root / "manual.txt"
        evidence.write_text("ok", encoding="utf-8")
        manual = {key: {"evidence": str(evidence), "sha256": verdict.sha_file(evidence),
                        "recordedBy": "user", "recordedAt": "2026-11-07"} for key in verdict.MANUAL}
        self.scope = {"receipt": str(self.receipt), "archive": str(self.archive), "formalRun": str(self.run),
                      "runs": [], "classifiedFailures": [], "manual": manual}

    def make_run(self, name, attempts=()):
        run = self.results / name
        run.mkdir(parents=True)
        (run / "Omni.tgz").write_bytes(self.archive.read_bytes())
        stages = {}
        for stage in accept.STAGES:
            proof = run / (stage + "-1")
            if stage == "samples":
                for sample in SAMPLES:
                    write(proof / "results" / sample / "visual-parity.json", {"outcome": "Passed"})
            elif stage == "player":
                for sample in SAMPLES:
                    write(proof / "results" / sample / "player-check.json", {"outcome": "Passed"})
            else:
                write(proof / "ok.json", {})
            stages[stage] = {"status": "Passed", "evidence": str(proof), "sha256": accept.digest_tree(proof)}
        inputs = {"packageSha256": self.sha, "full": True, "requested": SAMPLES, "editorPrefs": {},
                  "catalogSha256": verdict.sha_file(self.catalog),
                  "harness": {n: verdict.sha_file(verdict.HERE / n) for n in verdict.HARNESS}}
        write(run / "report.json", {"inputs": inputs, "stages": stages})
        write(run / "sample-attempts.json", list(attempts))
        return run

    def judge(self):
        with mock.patch.object(verdict, "harness_committed", return_value=[]):
            return verdict.evaluate(self.scope, self.results, self.catalog)


class VerdictTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.fixture = Fixture(self.folder.name)

    def tearDown(self):
        self.folder.cleanup()

    def failed(self, result):
        return sorted(k for k, v in result["requirements"].items() if v["outcome"] != "Passed")

    def test_complete_evidence_is_releasable(self):
        result = self.fixture.judge()
        self.assertTrue(result["releasable"], result["requirements"])
        self.assertEqual(len(result["requirements"]), 12)

    def test_earlier_run_of_same_candidate_cannot_be_hidden(self):
        self.fixture.make_run("earlier", attempts=[{"stage": "samples", "sample": "base", "outcome": "Failed"}])
        self.assertIn("R5", self.failed(self.fixture.judge()))
        self.fixture.scope["runs"] = [str(self.fixture.results / "earlier")]
        self.assertIn("R5", self.failed(self.fixture.judge()))  # listed, but the failure is unclassified
        self.fixture.scope["classifiedFailures"] = [{"run": "earlier", "sample": "base", "stage": "samples",
                                                     "kind": "environment", "reason": "disk full"}]
        self.assertTrue(self.fixture.judge()["releasable"])
        self.fixture.scope["classifiedFailures"][0]["kind"] = "product"
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_changed_evidence_fails(self):
        (self.fixture.run / "render-1" / "ok.json").write_text("{\"x\":1}", encoding="utf-8")
        self.assertIn("R4", self.failed(self.fixture.judge()))

    def test_visual_unavailable_and_player_failure_block(self):
        write(self.fixture.run / "samples-1/results/grass/visual-parity.json", {"outcome": "Unavailable"})
        write(self.fixture.run / "player-1/results/base/player-check.json", {"outcome": "Failed"})
        failed = self.failed(self.fixture.judge())
        self.assertIn("R6", failed)
        self.assertIn("R8", failed)

    def test_unsigned_or_dirty_candidate_blocks(self):
        write(self.fixture.receipt, {"packageSha256": self.fixture.sha, "signed": False, "sourceClean": False,
                                     "packageRevision": "abc", "commit": "def"})
        self.assertIn("R1", self.failed(self.fixture.judge()))

    def test_reduced_scope_and_partial_run_block(self):
        report = accept.read(self.fixture.run / "report.json")
        report["inputs"]["requested"] = ["base"]
        report["inputs"]["full"] = False
        write(self.fixture.run / "report.json", report)
        self.assertIn("R5", self.failed(self.fixture.judge()))

    def test_different_harness_blocks(self):
        report = accept.read(self.fixture.run / "report.json")
        report["inputs"]["harness"]["visual-policy.json"] = "0" * 64
        write(self.fixture.run / "report.json", report)
        self.assertIn("R2", self.failed(self.fixture.judge()))

    def test_missing_manual_evidence_blocks(self):
        del self.fixture.scope["manual"]["R10"]
        self.assertIn("R10", self.failed(self.fixture.judge()))


class ReceiptTests(unittest.TestCase):
    def test_receipt_requires_matching_archive(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "a.tgz"
            archive(path)
            receipt = {"packageSha256": provenance.sha(path), "signed": True, "sourceClean": True,
                       "packageRevision": "r", "commit": "r"}
            self.assertEqual(provenance.verify(receipt, path, release=True), [])
            archive(path, revision="other")
            self.assertTrue(provenance.verify(receipt, path))

    def test_make_rejects_manifest_for_another_archive(self):
        with tempfile.TemporaryDirectory() as folder:
            path, manifest = Path(folder) / "a.tgz", Path(folder) / "m.json"
            archive(path)
            write(manifest, {"packageSha256": "0" * 64, "signed": True})
            with self.assertRaises(ValueError):
                provenance.make(path, manifest)


class ProgressTests(unittest.TestCase):
    def test_counts_finished_running_and_remaining_from_receipts(self):
        import progress
        with tempfile.TemporaryDirectory() as folder:
            run = Path(folder)
            write(run / "report.json", {"inputs": {"requested": ["a", "b", "c"], "packageSha256": "x"},
                                        "stages": {"samples": {"status": "NotRun"}}})
            results = run / "samples-1" / "results"
            for step in progress.STEPS:
                write(results / "a" / (step + ".process.json"),
                      {"started": "2026-11-07T00:00:00+00:00", "ended": "2026-11-07T00:01:00+00:00"})
            write(results / "b" / "baseline.process.json",
                  {"started": "2026-11-07T00:00:00+00:00", "ended": "2026-11-07T00:01:00+00:00"})
            write(run / "sample-attempts.json", [{"stage": "samples", "sample": "a", "outcome": "Failed", "reason": "r"}])
            report = progress.summarize(run)
            self.assertEqual((report["progress"]["failed"], report["progress"]["running"], report["progress"]["notRun"]),
                             (1, "b", 1))
            self.assertEqual(report["remaining"]["execution"], 14)  # 7 min per sample x 2 left
            self.assertEqual(report["remaining"]["unmeasured"], ["player"])


if __name__ == "__main__":
    unittest.main()

import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import accept
import sample_dependencies


SCENE = "Assets/ConversionTests/Scenes/Decals.unity"
ROOT = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/BlobShadow"
MATERIAL = ("ecee61e47a05b47ca91f89049a9cb014", f"{ROOT}/BlobShadow_Mat.mat")
GRAPH = ("0bb4596125b68476b9ce0035f4d8b8cf", f"{ROOT}/BlobShadow_Graph.shadergraph")


class SampleDependencyTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.write(SCENE, f"m_Material: {{fileID: 2100000, guid: {MATERIAL[0]}, type: 2}}\n")

    def write(self, relative, contents):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(contents, encoding="utf-8")

    def inspect(self):
        return sample_dependencies.inspect({"convrg": self.root}, "17.6.0")

    def test_reports_direct_and_transitive_files_before_import(self):
        result = self.inspect()
        self.assertEqual(result["status"], "Unavailable")
        self.assertEqual(result["failedReferences"], 2)
        material, graph = result["scenes"][0]["checks"]
        self.assertEqual(material["referencedBy"], SCENE)
        self.assertEqual(graph["referencedBy"], MATERIAL[1])
        self.assertEqual(graph["missingFiles"], [GRAPH[1], GRAPH[1] + ".meta"])

        for guid, relative in (MATERIAL, GRAPH):
            self.write(relative, "Asset")
            self.write(relative + ".meta", f"fileFormatVersion: 2\nguid: {guid}\n")
        self.assertEqual(self.inspect()["status"], "Passed")

        self.write(GRAPH[1] + ".meta", "fileFormatVersion: 2\nguid: " + "1" * 32)
        mismatched = self.inspect()["scenes"][0]["checks"][1]
        self.assertEqual(mismatched["outcome"], "GuidMismatch")
        self.assertEqual(mismatched["observedGuid"], "1" * 32)

    def test_unrelated_package_references_are_outside_the_policy(self):
        self.write(SCENE, "m_Asset: {fileID: 1, guid: " + "1" * 32 + ", type: 2}")
        self.assertEqual(self.inspect()["status"], "NotApplicable")

    def test_acceptance_stops_before_guard_or_gpu_and_saves_the_receipt(self):
        command = ["OmniRelease", "--config", str(self.root / "host.json"), "--run-id", "missing-input",
                   "--sha256", "a" * 64, "--samples", "convrg"]
        with patch.object(accept, "paths", return_value={"results": self.root}), \
             patch.object(accept, "select_profile", return_value={"urp": "17.6.0"}), \
             patch.object(accept, "preflight", return_value=({"convrg": self.root}, ["convrg"])), \
             patch.object(accept, "broker_status") as broker, \
             patch.object(accept, "guard_call") as guard, \
             contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(accept.main(command), 2)
        broker.assert_not_called()
        guard.assert_not_called()
        receipt = self.root / "missing-input" / "sample-dependencies.json"
        report = json.loads(receipt.read_text(encoding="utf-8"))
        self.assertEqual(report, json.loads(output.getvalue())["sampleDependencies"])
        self.assertEqual(report["failedReferences"], 2)

    def test_isolated_copy_rechecks_meta_before_using_project(self):
        for guid, relative in (MATERIAL, GRAPH):
            self.write(relative, "Asset")
            self.write(relative + ".meta", f"guid: {guid}\n")
        self.assertEqual(self.inspect()["status"], "Passed")

        execution = accept.Execution.__new__(accept.Execution)
        execution.config = {}
        execution.sources = {"convrg": self.root}
        execution.names = ["convrg"]
        execution.profile = {"urp": "17.6.0"}
        execution.inputs = {"sources": {"convrg": {"sha256": "a" * 64}}}
        execution.temp = self.root / "work"
        run = self.root / "run"
        project = self.root / "isolated"
        for relative in (SCENE, MATERIAL[1], GRAPH[1], MATERIAL[1] + ".meta"):
            self.write(f"isolated/{relative}", (self.root / relative).read_text(encoding="utf-8"))

        with patch.object(accept, "create_project", return_value=project), \
             patch.object(accept.harness, "normalize_owned_sample"):
            with self.assertRaises(accept.SharedInfrastructureError):
                execution.new_project(run, "convrg")

        report = run / "results/convrg/sample-dependencies.json"
        result = json.loads(report.read_text(encoding="utf-8"))
        self.assertEqual(result["failedReferences"], 1)
        self.assertEqual(result["scenes"][0]["checks"][1]["missingFiles"], [GRAPH[1] + ".meta"])

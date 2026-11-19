"""参照の区別と、再棚卸し時の差分検出を確認する。"""

import importlib.util
import json
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch


tools = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("tool_audit", tools / "Audit-OmniVerificationTools.py")
tool_audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(tool_audit)


class ToolAuditTests(unittest.TestCase):
    def test_references_duplicates_and_incremental_changes(self):
        parent = tools.parent / "TestResults" / "VerificationTooling" / "Acceptance"
        parent.mkdir(parents=True, exist_ok=True)
        with TemporaryDirectory(prefix="inventory-fixture-", dir=parent) as raw:
            project = Path(raw).resolve()
            self.assertEqual(project.parent, parent.resolve())
            (project / "scratch" / "copy").mkdir(parents=True)
            (project / "scratch" / "worker.py").write_text("print('proof')", encoding="utf-8")
            (project / "scratch" / "copy" / "worker.py").write_text("print('proof')", encoding="utf-8")
            (project / "scratch" / "helper.dll").write_bytes(b"helper fixture")
            (project / "config.json").write_text(r'{"command":"G:\\Project\\scratch\\worker.py"}', encoding="utf-8")
            changed = []
            grep_calls = []

            def fake_git(_project, operation, *args, input_bytes=None):
                if operation == "ls-files":
                    return ["config.json", "scratch/worker.py"]
                if operation == "rev-parse":
                    return ["fixture-head\n"]
                if operation == "diff":
                    return changed
                if operation == "grep":
                    grep_calls.append(input_bytes)
                    return ["config.json"]
                self.fail(f"Unexpected Git operation: {operation} {args}")

            output = project / "inventory.json"
            with patch.object(tool_audit, "git", side_effect=fake_git):
                first = tool_audit.audit(project, [project / "scratch"], output)
                self.assertEqual(first["summary"]["tools"], 3)
                self.assertEqual(first["summary"]["duplicateGroups"], 1)
                edges = {edge["target"]: edge["evidence"] for edge in first["references"]}
                self.assertEqual(edges, {"scratch/copy/worker.py": "name", "scratch/worker.py": "path"})
                self.assertEqual(first["eligibleForAutomaticRemoval"], [])
                self.assertEqual(first["processAndExternalReferences"], "unverified")
                self.assertEqual(first["summary"]["tracked"], 1)

                (project / "scratch" / "copy" / "worker.py").write_text("print('new proof')", encoding="utf-8")
                (project / "config.json").write_text('{"command":"other.py"}', encoding="utf-8")
                changed.append("config.json")
                second = tool_audit.audit(project, [project / "scratch"], output)
                self.assertEqual(second["summary"]["reusedHashes"], 2)
                self.assertEqual(second["summary"]["duplicateGroups"], 0)
                self.assertEqual(second["references"], [])
                self.assertEqual(len(grep_calls), 1)

    def test_scope_cannot_leave_workspace(self):
        with self.assertRaises(ValueError):
            tool_audit.checked_directory(tools.parent, "../outside")

    @unittest.skipUnless(os.name == "nt", "Windows process inventory")
    def test_process_report_preserves_only_candidate_edges(self):
        result = subprocess.CompletedProcess(
            [], 0, stdout=json.dumps({"unreadable": 3, "references": [
                {"pid": 42, "target": "scratch/worker.py", "evidence": "command-path", "other": "private"},
                {"pid": 43, "target": "elsewhere.py", "evidence": "command-name"},
            ]}).encode(),
        )
        with patch.object(tool_audit.subprocess, "run", return_value=result) as run:
            observed = tool_audit.observe_processes(tools.parent, ["scratch/worker.py"])
        self.assertEqual(observed, {"status": "observed", "unreadableProcesses": 3, "references": [
            {"pid": 42, "target": "scratch/worker.py", "evidence": "command-path"},
        ]})
        self.assertEqual(json.loads(run.call_args.kwargs["input"])["paths"], ["scratch/worker.py"])

    @unittest.skipUnless(os.name == "nt", "Windows process inventory")
    def test_unavailable_process_report_keeps_failure_details_private(self):
        failure = subprocess.CalledProcessError(1, [], stderr=b"private")
        with patch.object(tool_audit.subprocess, "run", side_effect=failure):
            observed = tool_audit.observe_processes(tools.parent, ["scratch/worker.py"])
        self.assertEqual(observed["status"], "unavailable")
        self.assertEqual(observed["references"], [])
        self.assertNotIn("private", json.dumps(observed))


if __name__ == "__main__":
    unittest.main()

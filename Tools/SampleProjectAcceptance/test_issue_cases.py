import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

import issue_cases as cases

ROOT = Path(__file__).resolve().parents[2]


class ReportedIssueTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cli = ROOT / "Developer/Omni.Developer.Cli.csproj"
        subprocess.run(["dotnet", "build", str(cli), "-c", "Release", "--nologo"], cwd=ROOT,
                       env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1"), capture_output=True, check=True)

    def register(self, report, catalog, issue):
        return subprocess.run(["dotnet", "Developer/bin/Release/net10.0/Omni.Developer.Cli.dll",
                               "acceptance", "register-issue", str(report), "--issue", issue,
                               "--fixed-converter", "converter", "--fixed-rule", "rule", "--catalog", str(catalog)],
                              cwd=ROOT, capture_output=True, encoding="utf-8")

    def test_register_and_replay_reviewed_scene(self):
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp)
            report, catalog = base / "report", base / "catalog"
            repro = report / "reproduction"
            repro.mkdir(parents=True)
            def write(path, data):
                path.write_text(json.dumps(data), encoding="utf-8")
            (repro / cases.SCENE).write_bytes(b"synthetic scene for registration test")
            (repro / (cases.SCENE + ".meta")).write_text("meta")
            (repro / "private.shader").write_text("private")
            write(report / "manifest.json", dict(level=3, reproduction="Reproduced"))
            write(report / "environment.json", dict(urp="17.6.0", omni="0.1.0", omniBuild="build"))
            original = dict(schema=1, status="Reproduced", width=360, height=480, sceneSha256=cases.sha(repro / cases.SCENE),
                            roi=dict(x=1, y=2, width=3, height=4), threshold=5,
                            first=12, repeat=11, withoutTargets=0, targetContribution=20, originalImageMean=14,
                            graphicsApi="Direct3D12", colorSpace="Linear", pipelineProfile="DefaultUrp/1")
            write(repro / "validation.json", original)
            self.register(report, catalog, "OMNI-1").check_returncode()
            dest = catalog / "OMNI-1"
            self.assertFalse((dest / "private.shader").exists())
            project, evidence = base / "work", base / "evidence"
            (project / "ProjectSettings").mkdir(parents=True)
            (project / "Assets").mkdir()
            evidence.mkdir()
            def invoke(step, args):
                self.assertEqual(step, "issue-OMNI-1")
                self.assertIn("1,2,3,4", args)
                write(project / "issue-validation.json", dict(original, status="Fixed", expectFixed=True, first=0, repeat=0))
            cases.replay(dest / "case.json", project, invoke, evidence)
            self.assertTrue((evidence / "issue-OMNI-1.json").is_file())
            self.assertFalse((project / "Assets" / cases.SCENE).exists())
            (repro / cases.SCENE).write_bytes(b"changed")
            rejected = self.register(report, catalog, "OMNI-2")
            self.assertEqual(rejected.returncode, 2)
            self.assertIn("differs", rejected.stderr)
            with self.assertRaises(ValueError):
                cases.valid_id("../elsewhere")

    def test_rejects_empty_or_unstable_visual_evidence(self):
        base = dict(schema=1, status="Reproduced", threshold=5, first=10, repeat=5, withoutTargets=0,
                    targetContribution=10, roi=dict(x=0, y=0, width=1, height=1))
        for changed in (dict(targetContribution=0), dict(repeat=0), dict(withoutTargets=5), dict(threshold=float("nan"))):
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                cases.measurement(dict(base, **changed), "Reproduced")

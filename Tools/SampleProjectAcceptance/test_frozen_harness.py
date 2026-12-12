"""Check the actual corpus-runner adaptations still preserve failure semantics."""
import argparse
import importlib.util
import os
import sys
import tempfile
import unittest
from pathlib import Path


REPO = Path(__file__).resolve().parents[2]
DEFAULT_CORPUS = Path(os.environ.get("OMNI_ACCEPT_CORPUS") or REPO.parent / "SampleProjects")


def check(corpus, output):
    maintenance = (corpus / "_maintenance").resolve()
    runner = maintenance / "run_conversion.py"
    if not runner.is_file():
        raise FileNotFoundError(f"SampleProjects corpus runner is missing: {runner}")
    sys.path.insert(0, str(maintenance))
    try:
        spec = importlib.util.spec_from_file_location("omni_test_corpus_runner", runner)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        module.OMNI = REPO
        module.load_harness(output)
    finally:
        sys.path.pop(0)
    text = (output / "harness/SampleAcceptance.cs").read_text(encoding="utf-8")
    if text.count("static RenderPipelineAsset ResolveSceneQualityPipeline(") != 1:
        raise AssertionError("Expected exactly one per-scene pipeline resolver")
    if text.count("public string scenePipeline;") != 1:
        raise AssertionError("Expected exactly one scene pipeline observation")
    if "bool onlyOutOfScope = false;" not in text:
        raise AssertionError("Frozen harness lost the unapproved-exclusion guard")
    if "&& !onlyOutOfScope && !record.noSwitchTargetsObserved" not in text:
        raise AssertionError("Expected corpus-runner failure decision not found")
    if text.count("HistoryCapture.RestoreQualityPipeline(previousQualityPipeline);") != 1:
        raise AssertionError("Frozen harness lost the native history pipeline restoration")
    seed = text.find("if (fixedRsuvInput) UnityEngine.Random.InitState(RsuvSeed);")
    scene_open = text.find("Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);")
    loader = text.find("bool isFantasyLoader = AssetDatabase.AssetPathToGUID(path)")
    if not 0 <= seed < scene_open < loader:
        raise AssertionError("Frozen harness must preserve RSUV seeding before scene open and observe the Fantasy Loader after it")
    for old in ('"HDRPFeatureExampleScene"', '"sample explicitly targets another pipeline"'):
        if old in text:
            raise AssertionError("Frozen harness still contains a name-only scene exclusion")


class FrozenHarnessTests(unittest.TestCase):
    def test_corpus_adapter_preserves_the_strict_conversion_boundary(self):
        with tempfile.TemporaryDirectory(prefix="omni-frozen-harness-") as directory:
            check(DEFAULT_CORPUS, Path(directory))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run_id", nargs="?", default="20261106-frozen-harness-scope-01")
    parser.add_argument("--corpus", type=Path, default=DEFAULT_CORPUS)
    args = parser.parse_args()
    if not args.run_id.startswith("20261106-frozen-harness-") or any(c in args.run_id for c in "/\\:"):
        parser.error("Invalid isolated test run ID")
    output = REPO / "TestResults/SampleProjects" / args.run_id
    output.mkdir(parents=True, exist_ok=False)
    check(args.corpus, output)
    print("Passed: current corpus-runner adaptations preserve strict conversion errors and include named scenes")


if __name__ == "__main__":
    main()

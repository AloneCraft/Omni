"""Check the actual corpus-runner adaptations still preserve failure semantics."""
import importlib.util
import sys
from pathlib import Path

repo = Path(__file__).resolve().parents[2]
maintenance = Path(r'G:\Unity\6.3\SampleProjects\_maintenance')
run_id = sys.argv[1] if len(sys.argv) > 1 else '20261106-frozen-harness-scope-01'
if not run_id.startswith('20261106-frozen-harness-') or any(c in run_id for c in '/\\:'):
    raise ValueError('Invalid isolated test run ID')
out = repo / 'TestResults/SampleProjects' / run_id
out.mkdir(parents=True, exist_ok=False)
sys.path.insert(0, str(maintenance))
spec = importlib.util.spec_from_file_location('omni_test_corpus_runner', maintenance / 'run_conversion.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
module.OMNI = repo
module.load_harness(out)
text = (out / 'harness/SampleAcceptance.cs').read_text(encoding='utf-8')
if 'bool onlyOutOfScope = false;' not in text:
    raise RuntimeError('Frozen harness lost the unapproved-exclusion guard')
if '&& !onlyOutOfScope && !record.noSwitchTargetsObserved' not in text:
    raise RuntimeError('Expected corpus-runner failure decision not found')
for old in ('"HDRPFeatureExampleScene"', '"sample explicitly targets another pipeline"'):
    if old in text:
        raise RuntimeError('Frozen harness still contains a name-only scene exclusion')
print('Passed: current corpus-runner adaptations preserve strict conversion errors and include named scenes')

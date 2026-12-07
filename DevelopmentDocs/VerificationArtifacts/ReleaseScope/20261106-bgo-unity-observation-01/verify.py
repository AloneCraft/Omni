import hashlib,importlib.util,json
from pathlib import Path
root=Path(r'G:\Unity\6.6\Omni'); candidate=root/'TestResults/SampleProjects/20261106-bgo-isolated-render-adapter-101'; tasks=root/'UserSettings/BgoMailboxOmni2/tasks'
verifier=root/'TestResults/SampleProjects/20261106-bgo-isolated-render-adapter-97/tests/verify_unity_probe.py'
specmod=importlib.util.spec_from_file_location('verify_unity_probe',verifier); mod=importlib.util.module_from_spec(specmod); specmod.loader.exec_module(mod)
def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
runid='8a349ba3dc4a41babe3c3af6b1d48cc7'; run=candidate/'artifacts'/('unity-isolated-probe-'+runid); taskdir=tasks/'473031913ab34b8c8dd6097772fce09f'; pr=run/'project/ProbeResult'
task=json.loads((taskdir/'result.json').read_text(encoding='utf-8')); obs=json.loads((taskdir/'isolation-observation.json').read_text(encoding='utf-8')); receipt=json.loads((pr/'receipt.json').read_text(encoding='utf-8')); spec=json.loads((run/'spec.json').read_text(encoding='utf-8')); inputs=json.loads((run/'inputs.json').read_text(encoding='utf-8'))
normalized=(tasks/'fb2ca7b4d44940b78a98d41ddffb5e02/stdout.log').read_text(encoding='utf-8').strip()
errors=mod.verify(task,obs,receipt)+mod.verify_images(pr/'target-off.png',pr/'target-on.png',receipt)+mod.verify_artifact_locations(task,spec,taskdir/'isolation-observation.json',pr/'receipt.json',pr/'target-off.png',pr/'target-on.png')+mod.verify_normalized_spec_hash(task,normalized)
errors += ['spec input SHA mismatch'] if sha(run/'spec.json') != inputs['specSha256'] else []
for rel,h in inputs['files'].items():
 if sha(run/'project'/rel)!=h: errors.append('input changed: '+rel)
other=[]
for ident in ('c4d79bd8c03047338b0e2596a9fb1d32','d32cf7f3de724b9589a3291c3611761d'):
 d=tasks/ident; t=json.loads((d/'result.json').read_text(encoding='utf-8')); o=json.loads((d/'isolation-observation.json').read_text(encoding='utf-8')); other.append({'taskId':ident,'status':t['status'],'reason':t['reason'],'observation':o,'resultSha256':sha(d/'result.json'),'observationSha256':sha(d/'isolation-observation.json')})
files=[taskdir/'result.json',taskdir/'isolation-observation.json',run/'spec.json',run/'inputs.json',pr/'receipt.json',pr/'target-off.png',pr/'target-on.png',verifier]
result={'scope':'Bounded historical Editor GPU probe. Not formal shared adapter, input or Player acceptance. Current binary hash is not proof of the binary used at execution.','status':'Passed' if not errors else 'Failed','errors':errors,'normalTask':task['id'],'normalizedSpecSha256':normalized,'observation':obs,'receipt':receipt,'otherTasks':other,'currentCandidateExeSha256':sha(candidate/'src/BackgroundOps/bin/Release/net10.0-windows/BackgroundOps.exe'),'evidenceSha256':{str(p):sha(p) for p in files}}
Path(__file__).with_name('result.json').write_text(json.dumps(result,indent=2,ensure_ascii=False),encoding='utf-8'); print(json.dumps({'status':result['status'],'errors':errors,'samples':obs['samples'],'other':[(x['status'],x['observation']['samples']) for x in other]})); raise SystemExit(1 if errors else 0)

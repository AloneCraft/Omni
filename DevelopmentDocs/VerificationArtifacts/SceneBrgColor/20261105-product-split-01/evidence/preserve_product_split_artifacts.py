"""Audit original captured pixels and preserve the product gate without changing images."""
import datetime
import hashlib
import json
from pathlib import Path
import shutil

import numpy as np
from PIL import Image

repo = Path(r'G:\Unity\6.6\Omni')
runs = repo / 'TestResults/SampleProjects'
run = runs / '20261105-tree-product-split-01-result'
captures = run / 'radial/captures'
candidate = runs / '20261105-tree-product-split-01'
destination = repo / 'DevelopmentDocs/VerificationArtifacts/SceneBrgColor/20261105-product-split-01'


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def compare(left, right):
    a = np.asarray(Image.open(captures / left).convert('RGBA'), dtype=np.int16)
    b = np.asarray(Image.open(captures / right).convert('RGBA'), dtype=np.int16)
    assert a.shape == b.shape
    difference = np.abs(a - b)
    maximum = difference[:, :, :3].max(axis=2)
    return dict(rgbPixelsOver2=int(np.count_nonzero(maximum > 2)),
                rgbPixelsOver16=int(np.count_nonzero(maximum > 16)),
                rgbaDifferent=int(np.count_nonzero(difference.max(axis=2) > 0)),
                maximumRgbDifference=int(maximum.max()),
                meanAbsoluteRgbDifference=float(difference[:, :, :3].mean()))


def difference(left, right):
    if isinstance(left, dict):
        return max((difference(left[key], right[key]) for key in left), default=0)
    if isinstance(left, list):
        return max((difference(a, b) for a, b in zip(left, right)), default=0)
    return abs(left - right)


assert not destination.exists(), 'Never overwrite the permanent evidence of an existing run'
metrics = read_json(captures / 'product-render-comparison.json')
states = {item['condition']: item for item in read_json(captures / 'radial-state.json')['states']}
audit = dict(createdAt=datetime.datetime.now().astimezone().isoformat(),
             method='Read original PNG bytes only; no image correction or editing. '
                    'Thresholds use the maximum per-channel absolute difference in 8-bit samples. '
                    'Visible-tree control is all versus shadow-only; shadows remain enabled. '
                    'Shadow control is shadow-only versus trees-off.', stages=[],
             hugeVersusNear=compare('radial-near-all.png', 'radial-huge-all.png'))
for stage in ['near', 'far', 'huge']:
    actual = states[stage + '-all']
    native = states.get(stage + '-native-original')
    original = next(item for item in metrics['stages'] if item['stage'] == stage)
    item = dict(stage=stage,
                visibleTrees=compare('radial-' + stage + '-all.png', 'radial-' + stage + '-shadow-only.png'),
                shadows=compare('radial-' + stage + '-shadow-only.png', 'radial-' + stage + '-trees-off.png'),
                time=actual['time'], cameraLogicalPosition=actual['cameraLogicalPosition'],
                renderNear=actual['renderNear'], renderFar=actual['renderFar'],
                splitProjection=actual['splitProjection'], shadowStrength=actual['shadowParams']['x'],
                features=actual['features'])
    assert item['visibleTrees']['rgbPixelsOver2'] > 1000 and item['shadows']['rgbPixelsOver2'] > 1000
    assert item['shadows']['rgbPixelsOver2'] == original['shadowPixels']
    assert item['shadowStrength'] > 0
    assert all(next(feature for feature in actual['features'] if feature['name'] == name)['active']
               for name in ['HeightFog', 'CubeMapFog', 'ScreenSpaceAmbientOcclusion'])
    if native:
        item['nativeComparison'] = compare('radial-' + stage + '-native-original.png', 'radial-' + stage + '-all.png')
        assert item['nativeComparison']['rgbPixelsOver16'] == 0
        assert item['nativeComparison']['maximumRgbDifference'] == original['native']['maximumRgbDifference']
        assert item['nativeComparison']['rgbaDifferent'] == original['native']['rgbaDifferent']
        item['cascadeSphereMaxDifference'] = difference(actual['cascadeSpheres'], native['cascadeSpheres'])
        item['shadowMatrixMaxDifference'] = difference(actual['shadowMatrices'], native['shadowMatrices'])
        assert item['cascadeSphereMaxDifference'] == 0
    audit['stages'].append(item)
assert audit['hugeVersusNear']['rgbaDifferent'] == 0
assert len({item['time'] for item in audit['stages']}) == 1
summary = read_json(run / 'comparison.json')
assert summary['allInputsRestored'] and summary['radial']['status'] == 'Passed'
export = read_json(candidate / 'exported.json')
archive = candidate / 'dist/Omni-0.1.0.tgz'
assert hashlib.sha256(archive.read_bytes()).hexdigest() == export['sha256']
destination.mkdir(parents=True)
for folder in ['controls', 'evidence', 'candidate']:
    (destination / folder).mkdir()
images = {'radial-near-native-original.png': '01-standard-near.png',
          'radial-near-all.png': '02-omni-near.png',
          'radial-far-all.png': '03-omni-100m.png',
          'radial-huge-all.png': '04-omni-common-1e21.png',
          'radial-far-native-original.png': '05-standard-100m-reference.png'}
for path in captures.glob('*.png'):
    shutil.copy2(path, destination / images.get(path.name, 'controls/' + path.name))
for name in ['product-render-comparison.json', 'radial-state.json', 'radial.json']:
    shutil.copy2(captures / name, destination / 'evidence' / name)
for source, name in [(run / 'radial/results.xml', 'playmode-results.xml'),
                     (run / 'comparison.json', 'full-run-comparison.json'),
                     (runs / '20261105-main-split-compile-result/comparison.json', 'main-compile-export.json'),
                     (runs / '20261105-split-source-representatives-result/comparison.json', 'shader-representatives.json'),
                     (runs / '20261105-split-camera-contract-tests-result/results.xml', 'camera-contract-results.xml')]:
    shutil.copy2(source, destination / 'evidence' / name)
shutil.copy2(archive, destination / 'candidate' / archive.name)
shutil.copy2(candidate / 'exported.json', destination / 'candidate/exported.json')
for path in [candidate / 'purpose.json', candidate / 'fixture-sha256.json', Path(__file__)]:
    shutil.copy2(path, destination / 'evidence' / path.name)
(destination / 'comparison-audit.json').write_text(json.dumps(audit, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
provenance = dict(runId=candidate.name, coreSha256=export['sha256'], sourceCoreSha256=export['sourceCoreSha256'],
                  editor='6000.6.6f1', urp='17.6.0', graphicsApi='Direct3D12',
                  captureApi='RenderPipeline.SubmitRenderRequest(StandardRequest)', size=[960, 540],
                  sameTime=True, sameProcessNativeNearAnd100mReferences=True,
                  noExperimentalCameraOrGlobalProjectionOverride=True, directDrawTreeEntries=4,
                  exclusionMarkers=0, brgResidents=1, allInputsRestored=True,
                  playmodeFullname='SpeedTreeObservationTests.Radial', testPassed=1, testTotal=1,
                  bgoTaskId='f6f1de5ab17b46cea7c23ff6069636c4', sourceResult=str(run), primaryImages=images,
                  scope='Product path for aligned automatic mono perspective cameras whose physical frustum '
                        'contains the mapped frustum. Other camera classes retain their previous mapped path. '
                        'No XR, arbitrary custom feature or Player acceptance inferred.')
(destination / 'provenance.json').write_text(json.dumps(provenance, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
hashes = {path.relative_to(destination).as_posix(): hashlib.sha256(path.read_bytes()).hexdigest()
          for path in sorted(destination.rglob('*')) if path.is_file()}
(destination / 'sha256.json').write_text(json.dumps(hashes, indent=2) + '\n', encoding='utf-8')
print(json.dumps(dict(permanent=str(destination), files=len(hashes) + 1, coreSha256=export['sha256'],
                      stages=[dict(stage=item['stage'], native=item.get('nativeComparison'),
                                   visibleTrees=item['visibleTrees']['rgbPixelsOver2'],
                                   shadows=item['shadows']['rgbPixelsOver2']) for item in audit['stages']],
                      hugeVersusNear=audit['hugeVersusNear']), ensure_ascii=False))

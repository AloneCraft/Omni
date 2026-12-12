"""Regression tests for missing/false-positive acceptance evidence."""
import tempfile
import json
import hashlib
import functools
import os
import subprocess
import unittest
from pathlib import Path
from PIL import Image

REPO = Path(__file__).resolve().parents[2]


@functools.lru_cache(maxsize=1)
def developer_cli():
    developer = REPO / 'Developer'
    subprocess.run(['dotnet', 'build', str(developer / 'Omni.Developer.Cli.csproj'), '--nologo', '--configuration', 'Release'],
                   cwd=REPO, env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT='1'),
                   capture_output=True, encoding='utf-8', check=True)
    return developer / 'bin/Release/net10.0/Omni.Developer.Cli.dll'


def summarize(run):
    subprocess.run(['dotnet', str(developer_cli()), 'acceptance', 'summarize', str(run)],
                   cwd=REPO, capture_output=True, encoding='utf-8', check=True)
    return json.loads((run / 'summary.json').read_text(encoding='utf-8'))


def classify_stage(receipt, data, step):
    with tempfile.TemporaryDirectory() as temporary:
        run = Path(temporary)
        sample = run / 'results' / 'sample'
        sample.mkdir(parents=True)
        for value, suffix in ((receipt, '.process.json'), (data, '.json')):
            if value is not None:
                (sample / (step + suffix)).write_text(json.dumps(value), encoding='utf-8')
        return summarize(run)['sample']['stages'][step]


def compare(first, second):
    with tempfile.TemporaryDirectory() as temporary:
        run = Path(temporary)
        sample = run / 'results' / 'sample'
        sample.mkdir(parents=True)
        for step, image in (('baseline', first), ('restore', second)):
            scene = {'path': 'Scene.unity', 'captures': [str(image)], 'materials': []}
            (sample / (step + '.json')).write_text(json.dumps({'scenes': [scene]}), encoding='utf-8')
        proof = {'Scene.unity#0': {'subjectsVisible': True,
                  'baselineSha256': hashlib.sha256(first.read_bytes()).hexdigest(),
                  'restoreSha256': hashlib.sha256(second.read_bytes()).hexdigest()}}
        (sample / 'visibility.json').write_text(json.dumps(proof), encoding='utf-8')
        return summarize(run)['sample']['restorationComparisons'][0]


class EvidenceTests(unittest.TestCase):
    def test_missing_receipt_is_unavailable(self):
        self.assertEqual('Unavailable', classify_stage(None, {'scenes': []}, 'baseline')['outcome'])

    def test_failed_build_is_not_passed_even_with_zero_exit(self):
        self.assertEqual('Failed', classify_stage({'exitCode': 0}, {'result': 'Failed', 'errors': 1, 'scenes': ['a']}, 'build')['outcome'])

    def test_all_excluded_is_unavailable(self):
        self.assertEqual('Unavailable', classify_stage({'exitCode': 0}, {'scenes': [{'exclusion': 'other pipeline'}]}, 'baseline')['outcome'])

    def test_empty_subject_is_unavailable(self):
        scene = {'path': 'x', 'activeRenderers': 0, 'captures': []}
        self.assertEqual('Unavailable', classify_stage({'exitCode': 0}, {'scenes': [scene]}, 'baseline')['outcome'])

    def test_rejected_conversion_fails(self):
        scene = {'outcome': 'Rejected', 'switchSucceeded': False, 'activeRenderers': 1}
        self.assertEqual('Failed', classify_stage({'exitCode': 0}, {'scenes': [scene]}, 'convert')['outcome'])

    def test_unapproved_out_of_scope_conversion_errors_fail(self):
        with tempfile.TemporaryDirectory() as temporary:
            image = Path(temporary)/'capture.png'
            Image.new('RGB', (16, 16), '#123456').save(image)
            shader = 'Assets/Mirror/FaceOrientation.shader'
            scene = {'outcome': 'CompletedWithConversionErrors', 'switchSucceeded': False, 'conversionErrors': 1,
                     'outOfScopeConversionErrors': ['BuiltInRenderPipelineOnlyShader: Unlit/FaceOrientation (' + shader + ')'],
                     'activeRenderers': 1, 'captures': [str(image)]}
            data = {'scenes': [scene], 'errors': ['[OmniShaderGen] cannot be converted. Path=' + shader,
                                                  '[RadialSwitch] diagnostic display']}
            self.assertEqual('Failed', classify_stage({'exitCode': 0}, data, 'convert')['outcome'])
            scene['conversionErrors'] = 2
            self.assertEqual('Failed', classify_stage({'exitCode': 0}, data, 'convert')['outcome'])

    def test_shutdown_exception_after_zero_exit_fails(self):
        with tempfile.TemporaryDirectory() as temporary:
            log = Path(temporary)/'editor.log'
            log.write_text('[SAMPLE] DONE\nNullReferenceException: original cleanup failed\n', encoding='utf-8')
            self.assertEqual('Failed', classify_stage({'exitCode': 0, 'log': str(log)}, {'scenes': []}, 'baseline')['outcome'])

    def test_blank_identical_images_are_not_a_pass(self):
        with tempfile.TemporaryDirectory() as temporary:
            first, second = Path(temporary)/'first.png', Path(temporary)/'second.png'
            Image.new('RGB', (16,16), '#456789').save(first)
            Image.new('RGB', (16,16), '#456789').save(second)
            self.assertEqual('Unavailable', compare(first, second)['outcome'])

    def test_identical_nonblank_images_still_require_review(self):
        with tempfile.TemporaryDirectory() as temporary:
            first, second = Path(temporary)/'first.png', Path(temporary)/'second.png'
            image = Image.new('RGB', (16,16), 'black')
            for x in range(8):
                for y in range(16): image.putpixel((x,y), (255,255,255))
            image.save(first); image.save(second)
            self.assertEqual('RequiresVisualReview', compare(first, second)['outcome'])


    def test_restoration_checks_second_camera_too(self):
        with tempfile.TemporaryDirectory() as temporary:
            run = Path(temporary); folder = run/'results'/'sample'; folder.mkdir(parents=True)
            image = Image.new('RGB', (16,16), 'black')
            for x in range(8):
                for y in range(16): image.putpixel((x,y), (255,255,255))
            a,b,c = run/'a.png',run/'b.png',run/'c.png';image.save(a);image.save(b)
            Image.new('RGB',(16,16),'red').save(c)
            for step,captures in [('baseline',[str(a),str(b)]),('restore',[str(a),str(c)])]:
                scene = {'path':'Scene.unity','activeRenderers':1,'captures':captures,'materials':[],
                         'outcome':'Completed','switchSucceeded':True}
                (folder/(step+'.json')).write_text(json.dumps({'scenes':[scene]}),encoding='utf-8')
                (folder/(step+'.process.json')).write_text(json.dumps({'exitCode':0}),encoding='utf-8')
            proof = {'Scene.unity#0': {'subjectsVisible':True,'baselineSha256':hashlib.sha256(a.read_bytes()).hexdigest(),'restoreSha256':hashlib.sha256(a.read_bytes()).hexdigest()},
                     'Scene.unity#1': {'subjectsVisible':True,'baselineSha256':hashlib.sha256(b.read_bytes()).hexdigest(),'restoreSha256':hashlib.sha256(c.read_bytes()).hexdigest()}}
            unverified = summarize(run)['sample']['restorationComparisons']
            self.assertTrue(all(v['outcome']=='Unavailable' and 'changedFractionOver16' not in v for v in unverified))
            (folder/'visibility.json').write_text(json.dumps(proof),encoding='utf-8')
            result = summarize(run)['sample']['restorationComparisons']
            self.assertEqual(2,len(result))
            self.assertEqual(0,result[0]['changedFractionOver16'])
            self.assertGreater(result[1]['changedFractionOver16'],0)


if __name__ == '__main__':
    unittest.main()

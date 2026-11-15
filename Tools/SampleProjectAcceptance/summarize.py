"""Summarize evidence without promoting missing/partial observations to passes."""
import argparse
import json
import hashlib
import re
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

STEPS = ['baseline', 'baseline-build', 'import', 'installed', 'convert', 'repeat', 'restore', 'reenter', 'build']


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig')) if path.exists() else None


def compare(first, second):
    if not first.exists() or not second.exists():
        return {'outcome': 'Unavailable', 'reason': 'Missing image'}
    a, b = np.asarray(Image.open(first).convert('RGB'), dtype=float), np.asarray(Image.open(second).convert('RGB'), dtype=float)
    if a.shape != b.shape:
        return {'outcome': 'Unavailable', 'reason': 'Resolution mismatch'}
    # Nonblank is a necessary precondition, never proof that the intended subject renders.
    spatial_sd = float(np.std(a.mean(axis=2)))
    if spatial_sd < 2:
        return {'outcome': 'Unavailable', 'reason': 'Reference is spatially blank', 'referenceSpatialSD': spatial_sd}
    difference = np.abs(a - b).mean(axis=2)
    return {'outcome': 'RequiresVisualReview', 'meanAbsoluteDifference': float(difference.mean()),
            'changedFractionOver16': float((difference > 16).mean()), 'referenceSpatialSD': spatial_sd,
            'reason': 'Camera.Render comparison; subject visibility and scene determinism require separate review'}


def classify_stage(receipt, data, step):
    """Structural result plus explicit evidence gaps; never certify visual correctness."""
    status, details = 'Passed', 'Process and structured observations completed'
    if receipt is None or receipt.get('exitCode') is None:
        return {'outcome': 'Unavailable', 'details': 'No completed process receipt', 'sceneCount': 0}
    if receipt.get('compileErrors') or receipt['exitCode'] != 0:
        return {'outcome': 'Failed', 'details': f"Process exit={receipt['exitCode']}; compile errors={len(receipt.get('compileErrors', []))}", 'sceneCount': 0}
    log = Path(receipt['log']) if receipt.get('log') else None
    # Without the console log the exception/shader/assert scan cannot run, so no pass may be claimed.
    log_missing = log is None or not log.is_file()
    post_errors = []
    if not log_missing:
        post_errors = re.findall(r'^(?:[\w.]*Exception:|Shader error in|Assertion failed).*$',
                                 log.read_text(encoding='utf-8', errors='replace'), re.M)
    if post_errors:
        return {'outcome': 'Failed', 'details': f'Exception/shader/assert log entries={len(post_errors)} (includes shutdown)',
                'sceneCount': len(data.get('scenes', [])) if data else 0, 'logErrors': post_errors}
    if step == 'import':
        if log_missing:
            return {'outcome': 'Unavailable', 'details': 'Console log missing; exception check not performed', 'sceneCount': 0}
        return {'outcome': 'Passed', 'details': 'Process completed; identity checked in installed stage', 'sceneCount': 0}
    if data is None:
        return {'outcome': 'Unavailable', 'details': 'No structured stage report', 'sceneCount': 0}
    scenes = data.get('scenes', [])
    if 'result' in data:
        if data.get('result') != 'Succeeded' or data.get('errors', 0):
            status, details = 'Failed', f"Build result={data.get('result')}; errors={data.get('errors')}"
        elif not scenes:
            status, details = 'Unavailable', 'Build contains no scenes'
        elif log_missing:
            status, details = 'Unavailable', 'Console log missing; exception check not performed'
        return {'outcome': status, 'details': details, 'sceneCount': len(scenes)}
    if not scenes or not all(isinstance(s, dict) for s in scenes):
        return {'outcome': 'Unavailable', 'details': 'No scene observations', 'sceneCount': len(scenes)}
    eligible = [s for s in scenes if not s.get('exclusion')]
    if not eligible:
        return {'outcome': 'Unavailable', 'details': 'All discovered scenes were excluded', 'sceneCount': 0,
                'excludedSceneCount': len(scenes)}
    # Shader names and tags alone do not establish an agreed exclusion.
    errors = len(data.get('errors', []))
    defects = sum(bool(s.get('exception')) or s.get('missingScripts', 0) > 0
                  or bool(s.get('shaderErrors')) or s.get('nullMaterials', 0) > 0 for s in eligible)
    switches = [s for s in eligible if s.get('outcome')]
    rejected = sum(not s.get('switchSucceeded') or s.get('conversionErrors', 0) > 0
                   for s in switches)
    needs_switch = step in ['convert', 'repeat', 'restore', 'reenter', 'project-convert', 'project-restore']
    missing_switches = len(eligible) - len(switches) if needs_switch else 0
    missing_images = sum(not s.get('captures') or not all(Path(p).is_file() for p in s['captures']) for s in eligible)
    no_subject_observation = sum(s.get('activeRenderers', 0) == 0 for s in eligible)
    details = (f'logged errors={errors}; rejected={rejected}; defects={defects}; missing actions={missing_switches}; '
               f'missing captures={missing_images}; no active Renderer observations={no_subject_observation}')
    if log_missing:
        details += '; console log missing, exception check not performed'
    if errors or defects or rejected:
        status = 'Failed'
    elif missing_switches or missing_images or no_subject_observation or log_missing:
        status = 'Unavailable'
    return {'outcome': status, 'details': details, 'sceneCount': len(eligible),
            'excludedSceneCount': len(scenes)-len(eligible),
            'visualOutcome': 'Unavailable' if missing_images or no_subject_observation else 'RequiresVisualReview',
            'visualCaveat': 'Procedural/ECS/VFX subjects require separate observations; Renderer count is not universal visibility proof'}


def summarize(run):
    results = {}
    lines = ['# SampleProjects acceptance', '', f'Run: `{run.name}`', '',
             '構造・実行の結果。画像による受入は別途必要。未実行・中断・比較不能を合格に数えない。', '',
             '| Sample | Stage | Structural result | Observed scenes | Details |', '|---|---|---|---:|---|']
    for folder in sorted((run / 'results').glob('*')):
        if not folder.is_dir():
            continue
        stages = {}
        for step in STEPS:
            data = read(folder / f'{step}.json')
            stage = classify_stage(read(folder / f'{step}.process.json'), data, step)
            stages[step] = stage
            lines.append(f"| {folder.name} | {step} | {stage['outcome']} | {stage['sceneCount']} | {stage['details']} |")
        baseline, restored = read(folder / 'baseline.json'), read(folder / 'restore.json')
        comparisons = []
        visibility = read(folder / 'visibility.json') or {}
        if baseline and restored:
            reference = {s['path']: s for s in baseline['scenes']}
            for scene in restored['scenes']:
                before = reference.get(scene['path'])
                if before:
                    left, right = before.get('captures', []), scene.get('captures', [])
                    for index in range(max(len(left), len(right))):
                        if index >= len(left) or index >= len(right):
                            comparison = {'outcome': 'Unavailable', 'reason': 'Missing matching camera capture'}
                        else:
                            key = scene['path'] + '#' + str(index)
                            proof = visibility.get(key, {})
                            hashes = [hashlib.sha256(Path(p).read_bytes()).hexdigest() if Path(p).is_file() else None
                                      for p in [left[index], right[index]]]
                            if proof.get('subjectsVisible') is True and proof.get('baselineSha256') == hashes[0] and proof.get('restoreSha256') == hashes[1]:
                                comparison = compare(Path(left[index]), Path(right[index]))
                            else:
                                comparison = {'outcome': 'Unavailable', 'reason': 'Subject visibility not verified in both exact captures'}
                        comparison['scene'] = scene['path']
                        comparison['cameraIndex'] = index
                        comparison['materialReferencesEqual'] = before['materials'] == scene['materials']
                        comparisons.append(comparison)
        results[folder.name] = {'stages': stages, 'restorationComparisons': comparisons,
                                'overallAcceptance': 'RequiresSeparateVisualAndPlayerReview'}
    (run / 'summary.json').write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding='utf-8')
    (run / 'summary.md').write_text('\n'.join(lines) + '\n', encoding='utf-8')
    return results


def contact_sheet(run, name):
    result = run / 'results' / name
    steps = ['baseline', 'installed', 'convert', 'restore', 'reenter']
    rows = {}
    for step in steps:
        data = read(result / f'{step}.json')
        if data:
            for scene in data.get('scenes', []):
                for index, capture in enumerate(scene.get('captures', [])):
                    notes = scene.get('captureNotes', [])
                    camera = notes[index].split(';')[0].replace('Camera.Render: ', '') if index < len(notes) else f'camera {index}'
                    rows.setdefault((scene['path'], index), {})[step] = (Path(capture), camera)
    # Paged sheets remain readable for projects with many scenes.
    items = list(rows.items())
    for page in range(0, len(items), 6):
        selected = items[page:page + 6]
        canvas = Image.new('RGB', (320 * len(steps), 220 * len(selected)), '#222222')
        draw = ImageDraw.Draw(canvas)
        for row, ((scene, camera_index), images) in enumerate(selected):
            for col, step in enumerate(steps):
                camera = images[step][1] if step in images else f'camera {camera_index}'
                draw.text((col * 320 + 4, row * 220 + 4), f'{step}: {Path(scene).stem} / {camera}', fill='white')
                if step in images and images[step][0].exists():
                    picture = Image.open(images[step][0]).convert('RGB')
                    picture.thumbnail((320, 180))
                    canvas.paste(picture, (col * 320, row * 220 + 24))
        canvas.save(result / f'contact-{page // 6:02}.png')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run', type=Path)
    args = parser.parse_args()
    summarize(args.run)
    for folder in (args.run / 'results').glob('*'):
        if folder.is_dir():
            contact_sheet(args.run, folder.name)

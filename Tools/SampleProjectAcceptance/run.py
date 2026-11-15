"""Isolated, resumable acceptance of the distributed Omni package in real samples.

No source sample or existing omni_* directory is modified. Unity owns all .meta files.
"""
from __future__ import annotations

import argparse
import ctypes
from ctypes import wintypes
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time

REPO = Path(__file__).resolve().parents[2]
SAMPLES = Path(r"G:\Unity\6.6\SampleProjects")
def unity_version():
    """prepare() が複製へ写す ProjectSettings/ProjectVersion.txt を、実行する Editor の版の唯一の出どころにする。"""
    text = (REPO / 'ProjectSettings/ProjectVersion.txt').read_text(encoding='utf-8-sig')
    match = re.search(r'^m_EditorVersion:\s*(\S+)', text, re.M)
    if not match:
        raise RuntimeError('ProjectVersion.txt has no m_EditorVersion')
    return match.group(1)


def default_editor():
    # import時には読まない（凍結runtimeはREPOを持たず、editor=を明示して呼ぶため）。
    return Path(r"C:\Program Files\Unity\Hub\Editor") / unity_version() / 'Editor' / 'Unity.exe'
NAMES = ['outline', 'base', 'urp', 'shadergraph', 'vfx', 'ecs', 'water',
         'shadingrate', 'toon', 'mml', 'fantasy', 'BoatAttack']


def process_start_filetime(process):
    """Read creation time from the launched process handle before it can be reused."""
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    kernel.GetProcessTimes.restype = wintypes.BOOL
    created, exited, kernel_time, user_time = (wintypes.FILETIME() for _ in range(4))
    if not kernel.GetProcessTimes(int(process._handle), ctypes.byref(created), ctypes.byref(exited),
                                  ctypes.byref(kernel_time), ctypes.byref(user_time)):
        raise ctypes.WinError(ctypes.get_last_error())
    return (created.dwHighDateTime << 32) | created.dwLowDateTime


def start_time_or_stop(process):
    try:
        return process_start_filetime(process)
    except Exception:
        process.kill()
        process.wait()
        raise


def write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_suffix(path.suffix + '.tmp')
    temp.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf-8')
    temp.replace(path)


def sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def memory_load():
    class Status(ctypes.Structure):
        _fields_ = [('length', ctypes.c_ulong), ('load', ctypes.c_ulong)] + [
            (name, ctypes.c_ulonglong) for name in ['total', 'available', 'tp', 'ap', 'tv', 'av', 'ex']]
    status = Status()
    status.length = ctypes.sizeof(status)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
        raise OSError('GlobalMemoryStatusEx failed')
    return status.load


def snapshot(project):
    result = {}
    for root in ['Assets', 'Packages', 'ProjectSettings']:
        for path in sorted((project / root).rglob('*')):
            if path.is_file():
                result[path.relative_to(project).as_posix()] = sha(path)
    return result


def source_project(name):
    """通常の入力配置と、台帳でsource/配下を指定した配置の双方を解決する。"""
    root = SAMPLES.resolve()
    source = root / name
    catalog = root / '_maintenance/samples.json'
    if not (source / 'ProjectSettings/ProjectVersion.txt').is_file() and catalog.is_file():
        matches = [row for row in json.loads(catalog.read_text(encoding='utf-8'))['samples']
                   if row['name'] == name]
        if len(matches) != 1:
            raise RuntimeError('Source registry must resolve exactly one project: ' + name)
        source = (root / matches[0]['path']).resolve()
    if not source.resolve().is_relative_to(root):
        raise RuntimeError('Source registry escaped its sample root')
    return source


def normalize_owned_sample(project, run, name, *, source=None):
    """原本を保った検証用コピーで、既知の互換修正とcaseの描画条件を明記する。"""
    source = source if source is not None else source_project(name)
    if project.resolve() == source.resolve():
        raise RuntimeError('Refusing to normalize the source project')
    changes = []
    relative = 'Assets/Scenes/Cockpit/Scripts/Skybox3D.cs'
    skybox = project / relative
    if skybox.is_file():
        original = skybox.read_bytes()
        expected = '3f3aad1fad29a79c7c53c4c17652f64e6198215b37118149df52f3017bdf6c4f'
        if hashlib.sha256(original).hexdigest() == expected:
            text = original.decode('utf-8')
            for declaration, allocation in (
                    ('static ShaderTagId[] s_ShaderTagValues;',
                     'static ShaderTagId[] s_ShaderTagValues = new ShaderTagId[1];'),
                    ('static RenderStateBlock[] s_RenderStateBlocks;',
                     'static RenderStateBlock[] s_RenderStateBlocks = new RenderStateBlock[1];')):
                if text.count(declaration) != 1:
                    raise RuntimeError('Known Skybox3D source no longer matches its repair')
                text = text.replace(declaration, allocation)
            normalized = text.encode('utf-8')
            skybox.write_bytes(normalized)
            changes.append({'path': relative, 'beforeSha256': expected,
                            'afterSha256': hashlib.sha256(normalized).hexdigest(),
                            'reason': 'Initialize renderer-list arrays before RenderGraph as well as compatibility execution.'})
    # 元のGraphics/Quality設定が空のconversion caseにも、検証対象を名前の意図に従って明示する。
    # アルファベット順で最初のDecals assetを選び、Forward+等の検証と誤認しない。
    cases = {'conv2d': 'URP2D', 'convdef': 'URP3D_Deferred',
             'convfwd': 'URP3D_Forward', 'convfplus': 'URP3D_ForwardPlus',
             'convlarge': 'URP3D_Forward', 'convxr': 'URP3D_Forward',
             'convdecal': 'Decals_URP', 'convrg': 'RenderGraphTint_URP',
             'convssao': 'SSAO_URP', 'convsss': 'ScreenSpaceShadows_URP',
             'convsssfp': 'ScreenSpaceShadows_URP', 'convsssfwd': 'ScreenSpaceShadows_URP',
             'convsssoff': 'URP3D_Forward'}
    pipeline = None
    if name in cases:
        pipeline = 'Assets/ConversionTests/Pipelines/' + cases[name] + '.asset'
        if not (project / pipeline).is_file():
            raise RuntimeError('The declared conversion-case pipeline does not exist: ' + pipeline)
        write(project / 'Assets/OmniAcceptance/case-configuration.json',
              {'sourceCase': name, 'pipeline': pipeline,
               'reason': 'Explicit acceptance-case policy; not an assertion that the original default pipeline was assigned.'})
    evidence = {'source': str(source), 'project': str(project),
                'sourceFilesModified': False, 'copyOnlyRepairs': changes,
                'casePipeline': pipeline}
    write(run / 'results' / name / 'source-normalization.json', evidence)
    return evidence


def prepare(run, name, work_root=None):
    project = (work_root if work_root else run / 'projects') / name
    marker = project / 'acceptance-prepared.json'
    if marker.exists():
        for source, target in [('SampleAcceptance.cs', 'Assets/OmniAcceptance/Editor/SampleAcceptance.cs'),
                               ('SamplePlayerAcceptance.cs', 'Assets/OmniAcceptance/SamplePlayerAcceptance.cs')]:
            harness, source_harness = project / target, Path(__file__).with_name(source)
            if harness.read_bytes() != source_harness.read_bytes():
                shutil.copyfile(source_harness, harness)
        return project
    if project.exists():
        raise RuntimeError(f'Incomplete preparation requires inspection: {project}')
    source = source_project(name)
    print(f'PREPARE {name}', flush=True)
    project.mkdir(parents=True)
    for folder in ['Assets', 'Packages', 'ProjectSettings']:
        shutil.copytree(source / folder, project / folder)
    manifest_path = project / 'Packages/manifest.json'
    manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
    before = dict(manifest['dependencies'])
    reference = json.loads((REPO / 'Packages/manifest.json').read_text(encoding='utf-8-sig'))['dependencies']
    for key in list(manifest['dependencies']):
        if key in reference:
            manifest['dependencies'][key] = reference[key]
    embedded = []
    for definition in sorted((project / 'Packages').glob('*/package.json')):
        data = json.loads(definition.read_text(encoding='utf-8-sig'))
        package_name = data.get('name', '')
        if (package_name.startswith('com.unity.render-pipelines.') or package_name in
                ['com.unity.shadergraph', 'com.unity.visualeffectgraph']):
            # Embedded packages override manifest versions. Preserve the copied input,
            # outside Packages, and let UPM resolve the selected current environment.
            source_embedded = definition.parent.resolve()
            archive = (project / 'AcceptanceOriginalEmbedded' / definition.parent.name).resolve()
            if (not source_embedded.is_relative_to(project.resolve() / 'Packages')
                    or not archive.is_relative_to(project.resolve()) or source_embedded.is_symlink()):
                raise RuntimeError('Embedded package archive escaped the disposable project')
            archive.parent.mkdir(exist_ok=True)
            source_embedded.rename(archive)
            embedded.append({'name': package_name, 'version': data.get('version'), 'archivedAt': str(archive)})
    # Existing samples occasionally contain an older test package reference.
    manifest['dependencies'].pop('com.omni.rendering', None)
    write(manifest_path, manifest)
    lock = project / 'Packages/packages-lock.json'
    if lock.exists():
        lock.unlink()  # Only the new throwaway copy; resolve the explicitly aligned manifest.
    shutil.copyfile(REPO / 'ProjectSettings/ProjectVersion.txt', project / 'ProjectSettings/ProjectVersion.txt')
    editor = project / 'Assets/OmniAcceptance/Editor'
    editor.mkdir(parents=True)
    shutil.copyfile(Path(__file__).with_name('SampleAcceptance.cs'), editor / 'SampleAcceptance.cs')
    runtime = project / 'Assets/OmniAcceptance/SamplePlayerAcceptance.cs'
    shutil.copyfile(Path(__file__).with_name('SamplePlayerAcceptance.cs'), runtime)
    # Retain supplied build helpers for sample-specific resource preparation; the new
    # harness owns scene enumeration and does not inherit their substring exclusions.
    normalization = normalize_owned_sample(project, run, name)
    write(marker, {'source': str(source), 'sourceManifest': before,
                   'alignedManifest': manifest['dependencies'], 'unity': unity_version(),
                   'archivedEmbeddedPackages': embedded, 'sourceNormalization': normalization})
    return project


class MemoryPrerequisiteError(RuntimeError):
    """The system-wide memory limit was exceeded immediately before launch."""


def unity(run, name, project, step, method=None, extra=(), *, temp_root=None, editor=None):
    result = run / 'results' / name
    result.mkdir(parents=True, exist_ok=True)
    receipt = result / f'{step}.process.json'
    if receipt.exists():
        return json.loads(receipt.read_text(encoding='utf-8'))
    load = memory_load()
    if load >= 80:
        raise MemoryPrerequisiteError(f'Memory prerequisite not met: {load}% >= 80%; no Unity started')
    log = result / f'{step}.log'
    args = [str(editor or default_editor()), '-batchmode', '-projectPath', str(project), '-logFile', str(log),
            '-job-worker-count', '4', '-background-job-worker-count', '2',
            '-acceptanceOutput', str(result), '-acceptanceStep', step]
    if '-nographics' not in extra:
        args += ['-force-d3d12']
    if method:
        args += ['-executeMethod', method if '.' in method else 'SampleAcceptance.' + method]
    elif '-runTests' not in extra:
        args += ['-quit']
    args += list(extra)
    print(f'START {name} {step} memory={load}%', flush=True)
    started = dt.datetime.now(dt.timezone.utc).isoformat()
    env = os.environ.copy()
    temp_root = temp_root or Path(r'D:\CodexTemp\OmniSampleAcceptance') / run.name
    env['TEMP'] = env['TMP'] = str(temp_root)
    env['PYTHONDONTWRITEBYTECODE'] = '1'
    # Unity's documented Bee driver setting controls child compiler processes; the
    # JobSystem worker count alone does not keep Bee within the broker's process quota.
    env['BEE_BUILD_THREADS'] = '2'
    temp_root.mkdir(parents=True, exist_ok=True)
    with (result / f'{step}.stdout.log').open('w', encoding='utf-8') as output:
        proc = subprocess.Popen(args, cwd=project, env=env, stdout=output, stderr=subprocess.STDOUT,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        process_start = start_time_or_stop(proc)
        write(result / 'active-process.json', {'pid': proc.pid, 'started': started, 'args': args})
        try:
            code = proc.wait(timeout=7200)
        except subprocess.TimeoutExpired:
            # The process is ours, but never terminate unrelated editors/import workers.
            proc.kill()
            proc.wait()
            code = -1
    content = log.read_text(encoding='utf-8', errors='replace') if log.exists() else ''
    errors = sorted(set(re.findall(r'^.*error CS\d+.*$', content, re.M)))
    summary = {'exitCode': code, 'processId': proc.pid, 'processStartFileTimeUtc': process_start, 'started': started, 'ended': dt.datetime.now(dt.timezone.utc).isoformat(),
               'log': str(log), 'compileErrors': errors,
               'tundraSuccessCount': content.count('Tundra build success'),
               'lastTundraSuccess': content.rfind('Tundra build success'),
               'lastCompileError': max([m.start() for m in re.finditer(r'error CS\d+', content)], default=-1),
               'args': args}
    write(receipt, summary)
    print(f'END {name} {step} exit={code} errorCS={len(errors)}', flush=True)
    return summary


def run_sample(run, name, package, stop_after, work_root=None):
    project = prepare(run, name, work_root)
    result = run / 'results' / name
    for step, method in [('baseline', 'Baseline')]:
        outcome = unity(run, name, project, step, method)
        if outcome['compileErrors'] or not (result / 'baseline.json').exists():
            return
    if stop_after == 'baseline':
        return
    if stop_after == 'build':
        baseline_build = unity(run, name, project, 'baseline-build', 'Build')
        if baseline_build['exitCode'] == 0:
            player(run, name, project, 'baseline-build')
    baseline_snapshot = result / 'baseline-snapshot.json'
    if not baseline_snapshot.exists():
        write(baseline_snapshot, snapshot(project))
    # Run-specific archive path prevents Package Manager from reusing an older tarball
    # with the same product version. Archive bytes are frozen for the entire run.
    install_core(project, package)
    imported = unity(run, name, project, 'import')
    if imported['exitCode'] != 0 or imported['compileErrors']:
        return
    for step, method in [('installed', 'Installed'), ('convert', 'Convert'), ('repeat', 'Convert'),
                         ('restore', 'Restore'), ('reenter', 'Convert')]:
        outcome = unity(run, name, project, step, method)
        # A product failure is retained but does not prevent independent scene diagnosis.
        if outcome['compileErrors'] or outcome['exitCode'] not in [0, 1]:
            return
    if stop_after == 'convert':
        return
    built = unity(run, name, project, 'build', 'Build')
    if built['exitCode'] == 0:
        player(run, name, project, 'build')


def install_core(project, package):
    manifest_path = project / 'Packages/manifest.json'
    manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
    manifest['dependencies']['com.omni.rendering'] = 'file:' + package.as_posix()
    write(manifest_path, manifest)


def player(run, name, project, build_step, *, temp_root=None):
    result = run / 'results' / name
    record = json.loads((result / f'{build_step}.json').read_text(encoding='utf-8-sig'))
    executable = Path(record['executable'])
    output = result / (build_step + '-player')
    receipt = output / 'process.json'
    if receipt.exists():
        return
    output.mkdir(exist_ok=True)
    args = [str(executable), '-batchmode', '-force-d3d12', '-screen-width', '1280',
            '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', str(output / 'player.log'),
            '-sampleAcceptanceOutput', str(output)]
    print(f'START {name} {build_step} Player', flush=True)
    env = os.environ.copy()
    env['TEMP'] = env['TMP'] = str(temp_root or Path(r'D:\CodexTemp\OmniSampleAcceptance') / run.name)
    with (output / 'stdout.log').open('w', encoding='utf-8') as stream:
        process = subprocess.Popen(args, cwd=project, env=env, stdout=stream, stderr=subprocess.STDOUT,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
        process_start = start_time_or_stop(process)
        try:
            code = process.wait(timeout=1200)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
            code = -1
    write(receipt, {'exitCode': code, 'processId': process.pid, 'processStartFileTimeUtc': process_start, 'executable': str(executable), 'sha256': sha(executable), 'args': args})
    print(f'END {name} {build_step} Player exit={code}', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--run', required=True, type=Path)
    parser.add_argument('--samples', nargs='+', choices=NAMES, default=NAMES)
    parser.add_argument('--package', type=Path)
    parser.add_argument('--stop-after', choices=['baseline', 'convert', 'build'], default='convert')
    parser.add_argument('--prepare-only', action='store_true')
    parser.add_argument('--work-root', type=Path, help='Optional SSD root for the disposable projects')
    parser.add_argument('--only-step', choices=['probe', 'build', 'restore', 'convert', 'project-convert',
                                               'project-restore', 'ai-prepare', 'ai-ingest', 'store-tests', 'vfx-tests'])
    parser.add_argument('--ai-shader')
    parser.add_argument('--seed-project', type=Path, help='Fork an owned disposable project before an AI experiment')
    args = parser.parse_args()
    run = args.run.resolve()
    if not run.is_relative_to(REPO / 'TestResults/SampleProjects'):
        raise RuntimeError('Run directory must be inside TestResults/SampleProjects')
    run.mkdir(parents=True, exist_ok=True)
    if args.work_root:
        work = args.work_root.resolve()
        if not work.is_relative_to(Path(r'D:\CodexTemp\OmniSampleAcceptance')):
            raise RuntimeError('External working projects must stay in D:/CodexTemp/OmniSampleAcceptance')
        write(run / 'project-locations.json', {name: str(work / name) for name in args.samples})
    if args.seed_project:
        if len(args.samples) != 1 or args.work_root is None:
            raise RuntimeError('A fork requires one sample and an explicit working root')
        source = args.seed_project.resolve()
        target = args.work_root.resolve() / args.samples[0]
        if not source.is_relative_to(Path(r'D:\CodexTemp\OmniSampleAcceptance')) or target.exists():
            raise RuntimeError('Fork source must be an owned disposable project and destination must be new')
        target.mkdir(parents=True)
        for folder in ['Assets', 'Packages', 'ProjectSettings']:
            shutil.copytree(source / folder, target / folder)
        marker = json.loads((source / 'acceptance-prepared.json').read_text(encoding='utf-8'))
        marker['seededFrom'] = str(source)
        write(target / 'acceptance-prepared.json', marker)
    package = run / 'package/com.omni.rendering-0.1.0.tgz'
    if args.package and not package.exists():
        package.parent.mkdir(exist_ok=True)
        shutil.copyfile(args.package, package)
        write(run / 'package/package.json', {'source': str(args.package.resolve()), 'sha256': sha(package)})
    elif args.package and sha(args.package) != sha(package):
        raise RuntimeError('The run package is immutable; use a new Run ID for a different archive')
    if not args.prepare_only and not package.exists() and args.stop_after != 'baseline':
        raise RuntimeError('Specify --package for the first run')
    for name in args.samples:
        if args.only_step:
            project = prepare(run, name, args.work_root)
            manifest_path = project / 'Packages/manifest.json'
            manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
            manifest['dependencies']['com.omni.rendering'] = 'file:' + package.as_posix()
            write(manifest_path, manifest)
            light = args.only_step in ['store-tests', 'ai-prepare']
            imported = unity(run, name, project, 'import', extra=['-nographics'] if light else [])
            if imported['exitCode'] != 0 or imported['compileErrors']:
                continue
            if args.only_step in ['store-tests', 'vfx-tests']:
                tests = project / 'Assets/OmniAcceptance/Tests/Editor'
                tests.mkdir(parents=True, exist_ok=True)
                fixture = 'OmniAiConversionStoreTests' if args.only_step == 'store-tests' else 'RadialVfxPhysicalLightingContractTests'
                shutil.copyfile(REPO / ('Assets/Omni/Development/Tests/EditMode/OmniManager/' + fixture + '.cs'),
                                tests / (fixture + '.cs'))
                write(tests / 'Omni.SampleAcceptance.Tests.asmdef', {'name': 'Omni.SampleAcceptance.Tests',
                    'references': ['Omni.Manager'], 'includePlatforms': ['Editor'],
                    'optionalUnityReferences': ['TestAssemblies']})
                method = None
                extra = ['-runTests', '-testPlatform', 'EditMode', '-assemblyNames', 'Omni.SampleAcceptance.Tests',
                         '-testFilter', 'Omni.Editor.Manager.Tests.' + fixture,
                         '-testResults', str(run / 'results' / name / (args.only_step + '.xml'))]
                if args.only_step == 'store-tests':
                    extra += ['-nographics']
            else:
                method = {'ai-prepare': 'AiPrepare', 'ai-ingest': 'AiIngest', 'project-convert': 'ProjectConvert',
                          'project-restore': 'ProjectRestore'}.get(args.only_step, args.only_step.capitalize())
                extra = ['-aiShader', args.ai_shader] if args.ai_shader else []
                if light:
                    extra += ['-nographics']
            outcome = unity(run, name, project, args.only_step, method, extra)
            if args.only_step == 'build' and outcome['exitCode'] == 0:
                player(run, name, project, 'build')
        elif args.prepare_only:
            prepare(run, name, args.work_root)
        else:
            run_sample(run, name, package, args.stop_after, args.work_root)
    if not args.prepare_only:
        required = ['import', args.only_step] if args.only_step else ['baseline'] if args.stop_after == 'baseline' else [
            'baseline', 'import', 'installed', 'convert', 'repeat', 'restore', 'reenter']
        if args.stop_after == 'build' and not args.only_step:
            required += ['baseline-build', 'build']
        observations = []
        for name in args.samples:
            for step in required:
                receipt = run / 'results' / name / f'{step}.process.json'
                data = json.loads(receipt.read_text(encoding='utf-8')) if receipt.exists() else None
                observations.append({'sample': name, 'step': step, 'process': data})
            if (args.stop_after == 'build' and not args.only_step) or args.only_step == 'build':
                for step in (['build'] if args.only_step else ['baseline-build', 'build']):
                    receipt = run / 'results' / name / (step + '-player') / 'process.json'
                    data = json.loads(receipt.read_text(encoding='utf-8')) if receipt.exists() else None
                    observations.append({'sample': name, 'step': step + '-player', 'process': data})
        failed = any(o['process'] and o['process']['exitCode'] != 0 for o in observations)
        missing = any(o['process'] is None for o in observations)
        write(run / 'execution.json', {'outcome': 'Failed' if failed else 'Unavailable' if missing else 'Passed',
                                       'observations': observations})
        return 1 if failed else 2 if missing else 0
    return 0


if __name__ == '__main__':
    sys.exit(main())

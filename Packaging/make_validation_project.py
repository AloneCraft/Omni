#!/usr/bin/env python3
"""配布物を Unity へ入れて検査するための、使い捨てのプロジェクトを作る(検査は Packaging/unity-validation のテスト)。

  python Packaging/make_validation_project.py core --urp-template <URP-blank.tgz> --dist dist --tag v0.1.0 --out work/validate-core
  python Packaging/make_validation_project.py packages --dist dist --tag v0.1.0 --out work/validate-packages
  python Packaging/make_validation_project.py demo     --dist dist --tag v0.1.0 --out work/validate-demo

core    : 空の URP 設定で Core と標準カメラの描画を検証する。
packages: 空のプロジェクトに Core、Timeline、Experimental、旧 Samples の .tgz を file: 依存で入れる(Package Manager の「Add package from tarball」と同じ解決)。
demo    : Omni.Demo-<ver>.zip を展開した、そのままのプロジェクト。

どちらにも検査のテストと期待値(OmniExpected.json)を足す。実行は
  Unity -batchmode -projectPath <out> -runTests -testPlatform EditMode -assemblyNames Omni.PackageValidation.Tests -testResults result.xml
"""
import argparse
import json
import os
import shutil
import tarfile
from pathlib import Path
import sys
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402

TEST_FRAMEWORK = 'com.unity.test-framework'


def add_tests(project, expected):
    source = os.path.join(op.repo_root(), 'Packaging', 'unity-validation', 'Assets', 'OmniValidation')
    target = os.path.join(project, 'Assets', 'OmniValidation')
    if os.path.isdir(target):
        shutil.rmtree(target)
    shutil.copytree(source, target)
    with open(os.path.join(project, 'OmniExpected.json'), 'w', encoding='utf-8') as handle:
        json.dump(expected, handle, indent=2)


def set_manifest(project, extra):
    path = os.path.join(project, 'Packages', 'manifest.json')
    manifest = {'dependencies': {}}
    if os.path.isfile(path):
        with open(path, encoding='utf-8') as handle:
            manifest = json.load(handle)
    manifest['dependencies'].update(extra)
    manifest['dependencies'] = dict(sorted(manifest['dependencies'].items()))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8') as handle:
        json.dump(manifest, handle, indent=2)
        handle.write('\n')


def install_urp_settings(project, template):
    """Use the clean URP template settings without bringing in its optional packages or sample scenes."""
    prefix = 'package/ProjectData~/'
    copied = set()
    with tarfile.open(template, 'r:gz') as archive:
        for member in archive:
            if not member.isfile() or not member.name.startswith(prefix):
                continue
            parts = member.name[len(prefix):].split('/')
            if any(part in ('', '.', '..') or ':' in part or '\\' in part for part in parts):
                raise op.PackagingError('Invalid template path: ' + member.name)
            name = '/'.join(parts)
            if name not in ('Assets/Settings.meta', 'ProjectSettings/GraphicsSettings.asset',
                            'ProjectSettings/QualitySettings.asset') and parts[:2] != ['Assets', 'Settings']:
                continue
            path = Path(project).joinpath(*parts)
            path.parent.mkdir(parents=True, exist_ok=True)
            with path.open('wb') as output:
                shutil.copyfileobj(archive.extractfile(member), output)
            copied.add(name)
    if not {'ProjectSettings/GraphicsSettings.asset', 'ProjectSettings/QualitySettings.asset'}.issubset(copied):
        raise op.PackagingError('The URP template does not contain graphics and quality settings.')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('kind', choices=['core', 'packages', 'demo'])
    parser.add_argument('--dist', default='dist')
    parser.add_argument('--urp-template', default=os.environ.get('OMNI_URP_TEMPLATE'),
                        help='Core: the Editor-supplied com.unity.template.urp-blank tarball.')
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'))
    parser.add_argument('--version')
    parser.add_argument('--out', required=True)
    args = parser.parse_args(argv)
    try:
        root = op.repo_root()
        config = op.load_config(root)
        version = args.version or op.version_from_tag(args.tag)
        full_unity, unity, release = op.unity_version(root)
        versions = op.manifest_versions(root)
        dist = os.path.abspath(args.dist)
        out = os.path.abspath(args.out)
        if args.kind == 'core' and not (args.urp_template and os.path.isfile(args.urp_template)):
            raise op.PackagingError('Core rendering validation requires --urp-template or OMNI_URP_TEMPLATE.')
        if os.path.exists(out):
            shutil.rmtree(out)
        os.makedirs(out)

        if args.kind in ('core', 'packages'):
            artifacts = {'core': 'Omni'}
            if args.kind == 'packages':
                artifacts.update(samples='Omni.Samples', experimental='Omni.Experimental', timeline='Omni.Timeline')
            os.makedirs(os.path.join(out, 'Packages'))
            dependencies = {TEST_FRAMEWORK: versions.get(TEST_FRAMEWORK, '1.5.1')}
            for key, prefix in artifacts.items():
                filename = '%s-%s.tgz' % (prefix, version)
                path = os.path.join(dist, filename)
                if not os.path.isfile(path):
                    raise op.PackagingError('Missing: %s' % path)
                shutil.copy(path, os.path.join(out, 'Packages'))
                dependencies[config[key]['name']] = 'file:' + filename
            os.makedirs(os.path.join(out, 'ProjectSettings'))
            with open(os.path.join(out, 'ProjectSettings', 'ProjectVersion.txt'), 'w', encoding='ascii') as handle:
                handle.write('m_EditorVersion: %s\n' % full_unity)
            if args.kind == 'core':
                install_urp_settings(out, args.urp_template)
            set_manifest(out, dependencies)
            add_tests(out, {'version': version, 'core': True, 'samples': args.kind == 'packages',
                            'coreOnly': args.kind == 'core', 'demo': False})
        else:
            demo = os.path.join(dist, 'Omni.Demo-%s.zip' % version)
            if not os.path.isfile(demo):
                raise op.PackagingError('Missing: %s' % demo)
            with zipfile.ZipFile(demo) as archive:
                archive.extractall(out)
            project = os.path.join(out, 'Omni.Demo-%s' % version)
            set_manifest(project, {TEST_FRAMEWORK: versions.get(TEST_FRAMEWORK, '1.5.1')})
            add_tests(project, {'version': version, 'core': True, 'samples': False, 'demo': True})
            out = project
        print(out)
        return 0
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

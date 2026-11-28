#!/usr/bin/env python3
"""配布物を Unity へ入れて検査するための、使い捨てのプロジェクトを作る(検査は Packaging/unity-validation のテスト)。

  python Packaging/make_validation_project.py packages --dist dist --tag v0.1.0 --out work/validate-packages
  python Packaging/make_validation_project.py demo     --dist dist --tag v0.1.0 --out work/validate-demo

packages: 空のプロジェクトに Core と Samples の .tgz を file: 依存で入れる(Package Manager の「Add package from tarball」と同じ解決)。
demo    : Omni.Demo-<ver>.zip を展開した、そのままのプロジェクト。

どちらにも検査のテストと期待値(OmniExpected.json)を足す。実行は
  Unity -batchmode -projectPath <out> -runTests -testPlatform EditMode -assemblyNames Omni.PackageValidation.Tests -testResults result.xml
"""
import argparse
import json
import os
import shutil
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


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('kind', choices=['packages', 'demo'])
    parser.add_argument('--dist', default='dist')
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
        if os.path.exists(out):
            shutil.rmtree(out)
        os.makedirs(out)

        if args.kind == 'packages':
            core = os.path.join(dist, 'Omni-%s.tgz' % version)
            samples = os.path.join(dist, 'Omni.Samples-%s.tgz' % version)
            experimental = os.path.join(dist, 'Omni.Experimental-%s.tgz' % version)
            for path in (core, samples, experimental):
                if not os.path.isfile(path):
                    raise op.PackagingError('Missing: %s' % path)
            os.makedirs(os.path.join(out, 'Packages'))
            shutil.copy(core, os.path.join(out, 'Packages'))
            shutil.copy(samples, os.path.join(out, 'Packages'))
            shutil.copy(experimental, os.path.join(out, 'Packages'))
            os.makedirs(os.path.join(out, 'ProjectSettings'))
            with open(os.path.join(out, 'ProjectSettings', 'ProjectVersion.txt'), 'w', encoding='ascii') as handle:
                handle.write('m_EditorVersion: %s\n' % full_unity)
            set_manifest(out, {
                config['core']['name']: 'file:Omni-%s.tgz' % version,
                config['samples']['name']: 'file:Omni.Samples-%s.tgz' % version,
                config['experimental']['name']: 'file:Omni.Experimental-%s.tgz' % version,
                TEST_FRAMEWORK: versions.get(TEST_FRAMEWORK, '1.5.1'),
            })
            add_tests(out, {'version': version, 'core': True, 'samples': True, 'demo': False})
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

#!/usr/bin/env python3
"""Omni の配布物を作る。

  python Packaging/build_packages.py all  --tag v0.1.0
  python Packaging/build_packages.py core --version 0.1.0 --out dist

作るもの(dist/ へ):
  Omni-<ver>.tgz                 Core。Unity Package Manager へ入れる UPM パッケージ(com.omni.rendering)
  Omni.Experimental-<ver>.tgz    Experimental。Core に依存する別の UPM パッケージ(com.omni.rendering.experimental。正式サポート外)
  Omni.Samples-<ver>.tgz         Samples。Core に依存する別の UPM パッケージ(com.omni.rendering.samples)
  Omni.Demo-<ver>.zip            デモを入れた Unity プロジェクト(Core の .tgz を同梱して file: で参照する)
  Omni.DemoSamples-<ver>.tgz     既存 Core に依存する別配布サンプル(要 demoSample 設定、all には含めない)
  SHA256SUMS.txt / release-manifest.json

バージョンはGitのタグだけから決まる。Git LFS のポインタが残っていたら失敗する(git lfs pull が必要)。
GitHub Actions(.github/workflows/release.yml)も、ローカルも、同じこのスクリプトを使う。
"""
import argparse
from functools import lru_cache
import json
import os
from pathlib import Path
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402


PROJECT_ROOT = Path(__file__).resolve().parents[1]


def build_core(root, config, version, out_dir, epoch):
    return build_companion('core', 'Omni', root, config, version, out_dir, epoch)

@lru_cache(maxsize=1)
def developer_cli():
    developer = PROJECT_ROOT / 'Developer'
    project = developer / 'Omni.Developer.Cli.csproj'
    try:
        subprocess.run(['dotnet', 'build', str(project), '--configuration', 'Release', '--nologo'],
                       check=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    except subprocess.CalledProcessError as error:
        raise op.PackagingError(error.stdout.decode('utf-8', errors='replace').strip()) from error
    except FileNotFoundError as error:
        raise op.PackagingError('The packaging tools require the .NET 10 SDK.') from error
    return developer / 'bin' / 'Release' / 'net10.0' / 'Omni.Developer.Cli.dll'


def developer_release(*args, payload=None):
    command = ['dotnet', str(developer_cli()), 'release', *args]
    try:
        subprocess.run(command, cwd=PROJECT_ROOT, input=payload,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=True)
    except subprocess.CalledProcessError as error:
        raise op.PackagingError(error.stdout.decode('utf-8', errors='replace').strip()) from error


def build_companion(kind, label, root, config, version, out_dir, epoch):
    path = os.path.join(out_dir, '%s-%s.tgz' % (label, version))
    developer_release('build', kind, '--root', os.path.abspath(root), '--out', os.path.abspath(out_dir),
                      '--version', version, '--epoch', str(epoch), '--config-stdin',
                      payload=json.dumps(config).encode('ascii'))
    return path


def build_timeline(root, config, version, out_dir, epoch):
    return build_companion('timeline', 'Omni.Timeline', root, config, version, out_dir, epoch)


def build_samples(root, config, version, out_dir, epoch):
    return build_companion('samples', 'Omni.Samples', root, config, version, out_dir, epoch)


def build_experimental(root, config, version, out_dir, epoch):
    return build_companion('experimental', 'Omni.Experimental', root, config, version, out_dir, epoch)

def build_installable_demo(root, config, version, out_dir, epoch, core_tgz, expected_core_sha256):
    inputs = [arg for option, value in (('--core-tgz', os.path.abspath(core_tgz) if core_tgz else None),
                                        ('--core-sha256', expected_core_sha256))
              if value for arg in (option, value)]
    developer_release('build', 'demo-samples', '--root', os.path.abspath(root), '--version', version,
                      '--out', os.path.abspath(out_dir), '--epoch', str(epoch), '--config-stdin',
                      *inputs, payload=json.dumps(config).encode('ascii'))
    return os.path.join(out_dir, 'Omni.DemoSamples-%s.tgz' % version)

def build_demo_unitypackage(root, config, version, out_dir, epoch):
    developer_release('build', 'demo-unitypackage', '--root', os.path.abspath(root),
                      '--version', version, '--out', os.path.abspath(out_dir), '--epoch', str(epoch),
                      '--config-stdin', payload=json.dumps(config).encode('ascii'))
    return os.path.join(out_dir, 'Omni-Demos-%s.unitypackage' % version)


def build_demo(root, config, version, out_dir, epoch, core_tgz, experimental_tgz):
    inputs = [arg for option, path in (('--core-tgz', core_tgz), ('--experimental-tgz', experimental_tgz))
              if path for arg in (option, os.path.abspath(path))]
    developer_release('build', 'demo', '--root', os.path.abspath(root), '--version', version,
                      '--out', os.path.abspath(out_dir), '--epoch', str(epoch), '--config-stdin',
                      *inputs, payload=json.dumps(config).encode('ascii'))
    return os.path.join(out_dir, 'Omni.Demo-%s.zip' % version)

def write_manifest(out_dir, version, files):
    archives = [arg for path in files for arg in ('--archive', os.path.abspath(path))]
    developer_release('manifest', '--root', op.repo_root(), '--version', version, '--out', os.path.abspath(out_dir), *archives)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('target', choices=['core', 'timeline', 'experimental', 'samples', 'demo', 'demo-samples', 'demo-unitypackage', 'all'])
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'),
                        help='Gitのタグ(v0.1.0)。バージョンの唯一の元。')
    parser.add_argument('--version', help='タグの代わりにバージョンを直接指定(ローカル用)。')
    parser.add_argument('--out', default='dist')
    parser.add_argument('--core-tgz', help='demo だけを作るときの Core の .tgz。')
    parser.add_argument('--experimental-tgz', help='demo だけを作るときの Experimental の .tgz。')
    parser.add_argument('--core-sha256', help='demo-samples が対象とする受入済み Core の SHA-256。')
    parser.add_argument('--epoch', type=int, default=int(os.environ.get('SOURCE_DATE_EPOCH', '0')))
    args = parser.parse_args(argv)

    try:
        root = op.repo_root()
        config = op.load_config(root)
        version = args.version if args.version else op.version_from_tag(args.tag)
        if not op.SEMVER.match(version):
            raise op.PackagingError('Not a semantic version: %s' % version)
        out_dir = os.path.abspath(args.out)
        os.makedirs(out_dir, exist_ok=True)
        built = []
        core_tgz = args.core_tgz
        if args.target in ('core', 'all'):
            core_tgz = build_core(root, config, version, out_dir, args.epoch)
            built.append(core_tgz)
        if args.target in ('timeline', 'all'):
            built.append(build_timeline(root, config, version, out_dir, args.epoch))
        experimental_tgz = args.experimental_tgz
        if args.target in ('experimental', 'all'):
            experimental_tgz = build_experimental(root, config, version, out_dir, args.epoch)
            built.append(experimental_tgz)
        if args.target in ('samples', 'all'):
            built.append(build_samples(root, config, version, out_dir, args.epoch))
        if args.target in ('demo', 'all'):
            built.append(build_demo(root, config, version, out_dir, args.epoch, core_tgz, experimental_tgz))
        if args.target in ('demo-unitypackage', 'all'):
            built.append(build_demo_unitypackage(root, config, version, out_dir, args.epoch))
        if args.target == 'demo-samples':
            built.append(build_installable_demo(root, config, version, out_dir, args.epoch, core_tgz, args.core_sha256))
        if args.target == 'all':
            write_manifest(out_dir, version, built)
        op.log('version %s' % version)
        return 0
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

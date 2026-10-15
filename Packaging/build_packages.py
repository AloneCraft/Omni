#!/usr/bin/env python3
"""Omni の配布物を作る。

  python Packaging/build_packages.py all  --tag v0.1.0
  python Packaging/build_packages.py core --version 0.1.0 --out dist

作るもの(dist/ へ):
  Omni-<ver>.tgz                 Core。Unity Package Manager へ入れる UPM パッケージ(com.omni.rendering)
  Omni.Samples-<ver>.tgz         Samples。Core に依存する別の UPM パッケージ(com.omni.rendering.samples)
  Omni.Demo-<ver>.zip            デモを入れた Unity プロジェクト(Core の .tgz を同梱して file: で参照する)
  SHA256SUMS.txt / release-manifest.json

バージョンはGitのタグだけから決まる。Git LFS のポインタが残っていたら失敗する(git lfs pull が必要)。
GitHub Actions(.github/workflows/release.yml)も、ローカルも、同じこのスクリプトを使う。
"""
import argparse
import hashlib
import json
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402


def core_target(asset, cfg):
    return asset[len(op.DEVELOPMENT_ROOT) + 1:]


def deterministic_meta(package_name, relative):
    """生成するファイルの .meta(GUID はパスから決まるので、作り直しても変わらない)。"""
    guid = hashlib.md5((package_name + '/' + relative).encode('utf-8')).hexdigest()
    return ('fileFormatVersion: 2\nguid: %s\nTextScriptImporter:\n  externalObjects: {}\n  userData: \n'
            '  assetBundleName: \n  assetBundleVariant: \n' % guid).encode('ascii')


def dependencies_for(names, versions):
    result = {}
    for name in names:
        if name not in versions:
            raise op.PackagingError('Dependency %s is not in Packages/manifest.json.' % name)
        result[name] = versions[name]
    return result


def package_json(cfg_pkg, version, unity, unity_release, dependencies, repository, samples=None, license_text=None):
    data = {
        'name': cfg_pkg['name'],
        'displayName': cfg_pkg['displayName'],
        'version': version,
        'unity': unity,
        'unityRelease': unity_release,
        'description': cfg_pkg['description'],
        'keywords': cfg_pkg['keywords'],
        'dependencies': dependencies,
    }
    if license_text:
        data['license'] = license_text
    if repository:
        data['repository'] = {'type': 'git', 'url': 'https://github.com/%s.git' % repository}
        data['changelogUrl'] = 'https://github.com/%s/blob/v%s/CHANGELOG.md' % (repository, version)
    if samples:
        data['samples'] = samples
    return (json.dumps(data, indent=2, ensure_ascii=False) + '\n').encode('utf-8')


def text_for(entry, config, demo_root, rewrite_code, package_name):
    """書き出す本文。読み替えが要らない/バイナリなら None(元のファイルをそのまま書く)。"""
    ext = os.path.splitext(entry.target)[1].lower()
    if ext not in config['textExtensions']:
        return None
    if os.path.getsize(entry.source_path) == 0 or os.path.getsize(entry.source_path) > 64 * 1024 * 1024:
        return None
    raw = op.read_file(entry.source_path)
    if b'\x00' in raw:
        return None
    text = raw.decode('utf-8-sig')
    bom = raw.startswith(b'\xef\xbb\xbf')
    rewritten = text
    if rewrite_code or ext not in config['codeExtensions']:
        rewritten = op.rewrite_paths(text, demo_root, package_name)
    for marker in config['personalMarkers']:
        if marker in rewritten:
            raise op.PackagingError('Personal name or user folder ("%s") in shipped text: %s' % (marker, entry.source_asset))
    if rewritten == text:
        return None
    return (b'\xef\xbb\xbf' if bom else b'') + rewritten.encode('utf-8')


def write_entry(writer, prefix, entry, config, demo_root, rewrite_code, package_name, meta_name=None):
    name = prefix + entry.target
    if not entry.is_folder:
        data = text_for(entry, config, demo_root, rewrite_code, package_name)
        if data is not None:
            writer.add_bytes(name, data)
        else:
            op.read_file(entry.source_path)  # LFSポインタの検出
            writer.add_file(name, entry.source_path)
    if entry.meta_path is not None:
        writer.add_file(name + '.meta', entry.meta_path)


def common_files(root, out_dir_files):
    """CHANGELOG.md と LICENSE があれば、パッケージの直下へ入れる。"""
    result = []
    for name in ('CHANGELOG.md', 'LICENSE.md', 'LICENSE', 'LICENSE.txt'):
        path = os.path.join(root, name)
        if os.path.isfile(path):
            result.append((name, open(path, 'rb').read()))
    return result


def build_core(root, config, version, out_dir, epoch):
    cfg = config['core']
    _, unity, release = op.minimum_unity_version(config)
    versions = op.manifest_versions(root)
    entries, seen = [], set()
    mapper = lambda asset: core_target(asset, cfg)  # noqa: E731

    for relative in cfg['roots']:
        asset_root = '%s/%s' % (cfg['sourceRoot'], relative)
        parts = relative.split('/')
        current = cfg['sourceRoot']
        for part in parts[:-1]:  # 親フォルダの .meta
            current += '/' + part
            op._add(root, current, True, mapper, entries, seen)
        op.collect_tree(root, asset_root, mapper, entries, seen)
    for relative in cfg['files']:
        op._add(root, '%s/%s' % (cfg['sourceRoot'], relative), False, mapper, entries, seen)

    by_asset = {e.source_asset: e for e in entries}
    for product, stand_in in cfg['standIns'].items():
        entry = by_asset.get(product)
        stand_in_path = os.path.join(root, stand_in)
        if entry is None or not os.path.isfile(stand_in_path):
            raise op.PackagingError('Stand-in scene is missing: %s (run build-package-sample-scenes in Unity)' % stand_in)
        entry.source_path = stand_in_path
        entry.dependency_asset = stand_in
    op.remove_empty_folders(entries)

    targets = {e.target for e in entries if not e.is_folder}
    for required in cfg['requiredFiles']:
        if required not in targets:
            raise op.PackagingError('Required file is missing from the package: %s' % required)

    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    path = os.path.join(out_dir, 'Omni-%s.tgz' % version)
    writer = op.TarGzWriter(path, epoch)
    try:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, 'package/', entry, config, demo_root, False, cfg['name'])
        deps = dependencies_for(cfg['dependencies'], versions)
        writer.add_bytes('package/package.json', package_json(
            cfg, version, unity, release, deps, config.get('repository'), license_text=config.get('license')))
        writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
        for name, data in common_files(root, None):
            writer.add_bytes('package/' + name, data)
            writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
    finally:
        writer.close()
    op.log('core: %s (%d bytes, %d entries)' % (path, os.path.getsize(path), len(entries)))
    return path


def build_samples(root, config, version, out_dir, epoch):
    cfg = config['samples']
    core = config['core']
    _, unity, release = op.minimum_unity_version(config)
    sample_list, entries, seen = [], [], set()
    for item in cfg['items']:
        source = item['source']
        folder = item['folder']
        mapper = lambda asset, s=source, f=folder: 'Samples~/%s%s' % (f, asset[len(s):])  # noqa: E731
        op.collect_tree(root, source, mapper, entries, seen)
        sample_list.append({'displayName': item['displayName'], 'description': item['description'],
                            'path': 'Samples~/%s' % folder})
    op.remove_empty_folders(entries)
    path = os.path.join(out_dir, 'Omni.Samples-%s.tgz' % version)
    writer = op.TarGzWriter(path, epoch)
    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    try:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, 'package/', entry, config, demo_root, False, core['name'])
        deps = {core['name']: version}
        writer.add_bytes('package/package.json', package_json(
            cfg, version, unity, release, deps, config.get('repository'), sample_list, config.get('license')))
        writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
        readme = ('# %s\n\nSamples for [Omni](https://github.com/%s). Install the Omni package (`%s` %s) first, '
                  'then import the samples from the Samples tab of this package in the Package Manager.\n'
                  % (cfg['displayName'], config.get('repository', ''), core['name'], version)).encode('utf-8')
        writer.add_bytes('package/README.md', readme)
        writer.add_bytes('package/README.md.meta', deterministic_meta(cfg['name'], 'README.md'))
        for name, data in common_files(root, None):
            writer.add_bytes('package/' + name, data)
            writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
    finally:
        writer.close()
    op.log('samples: %s (%d bytes, %d entries)' % (path, os.path.getsize(path), len(entries)))
    return path


def build_demo(root, config, version, out_dir, epoch, core_tgz):
    cfg = config['demo']
    core = config['core']
    if not core_tgz or not os.path.isfile(core_tgz):
        raise op.PackagingError('The demo project embeds the Core package. Build it first or pass --core-tgz.')
    full_unity, unity, release = op.unity_version(root)
    versions = op.manifest_versions(root)
    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    entries, seen = [], set()
    source = cfg['source']
    mapper = lambda asset: demo_root + asset[len(source):]  # noqa: E731
    op.collect_tree(root, source, mapper, entries, seen)

    folder = 'Omni.Demo-%s/' % version
    path = os.path.join(out_dir, 'Omni.Demo-%s.zip' % version)
    writer = op.ZipWriter(path)
    try:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, folder, entry, config, demo_root, True, core['name'])

        # プロジェクトの雛形(ProjectSettings など)を重ねる。
        template = os.path.join(root, cfg['projectTemplate'])
        if os.path.isdir(template):
            for current, dirs, files in os.walk(template):
                dirs.sort()
                for name in sorted(files):
                    full = os.path.join(current, name)
                    rel = os.path.relpath(full, template).replace('\\', '/')
                    if rel in ('ProjectSettings/ProjectVersion.txt', 'Packages/manifest.json'):
                        continue  # 生成するもの
                    writer.add_file(folder + rel, full)
        writer.add_bytes(folder + 'ProjectSettings/ProjectVersion.txt',
                         ('m_EditorVersion: %s\n' % full_unity).encode('ascii'))
        deps = dependencies_for(cfg['dependencies'], versions)
        tgz_name = os.path.basename(core_tgz)
        deps[core['name']] = 'file:' + tgz_name
        manifest = {'dependencies': dict(sorted(deps.items()))}
        writer.add_bytes(folder + 'Packages/manifest.json', (json.dumps(manifest, indent=2) + '\n').encode('utf-8'))
        writer.add_file(folder + 'Packages/' + tgz_name, core_tgz)
        # The demos ship in the standard rendering state (the logarithmic shaders are generated for each project),
        # so the README has to say how to switch before Play.
        readme = ('# Omni Demo %s\n\nA Unity %s project with the Omni demos (EarthToMoon, SolarSystem, CosmicScale).\n\n'
                  '1. Open this folder with Unity %s in Unity Hub.\n'
                  '2. Open a scene under `Assets/Samples/Omni/%s/Demos`.\n'
                  '3. The demos are saved in the standard rendering state. Open Omni Manager from the Omni overlay in the Scene View '
                  'and choose **Logarithmic Rendering**: Omni generates the logarithmic shaders for this project and switches the '
                  'materials. Choose **Standard Rendering** to switch back.\n'
                  '4. Press Play.\n\n'
                  'The Omni package (%s) is installed from `Packages/%s`.\n'
                  % (version, unity, full_unity, version, core['name'], tgz_name)).encode('utf-8')
        writer.add_bytes(folder + 'README.md', readme)
        license_path = os.path.join(root, 'LICENSE.md')
        if config.get('license'):
            if not os.path.isfile(license_path):
                raise op.PackagingError('packages.json declares a license, but LICENSE.md is missing.')
            writer.add_file(folder + 'LICENSE.md', license_path)
    finally:
        writer.close()
    op.log('demo: %s (%d bytes, %d entries)' % (path, os.path.getsize(path), len(entries)))
    return path


def write_manifest(out_dir, version, files):
    full_unity, unity, release = op.unity_version(op.repo_root())
    info = {'version': version, 'unity': full_unity, 'files': []}
    sums = []
    for path in files:
        digest = op.sha256_file(path)
        info['files'].append({'name': os.path.basename(path), 'bytes': os.path.getsize(path), 'sha256': digest})
        sums.append('%s  %s' % (digest, os.path.basename(path)))
    with open(os.path.join(out_dir, 'release-manifest.json'), 'w', encoding='utf-8') as handle:
        json.dump(info, handle, indent=2)
        handle.write('\n')
    with open(os.path.join(out_dir, 'SHA256SUMS.txt'), 'w', encoding='utf-8', newline='\n') as handle:
        handle.write('\n'.join(sums) + '\n')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('target', choices=['core', 'samples', 'demo', 'all'])
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'),
                        help='Gitのタグ(v0.1.0)。バージョンの唯一の元。')
    parser.add_argument('--version', help='タグの代わりにバージョンを直接指定(ローカル用)。')
    parser.add_argument('--out', default='dist')
    parser.add_argument('--core-tgz', help='demo だけを作るときの Core の .tgz。')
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
        if args.target in ('samples', 'all'):
            built.append(build_samples(root, config, version, out_dir, args.epoch))
        if args.target in ('demo', 'all'):
            built.append(build_demo(root, config, version, out_dir, args.epoch, core_tgz))
        if args.target == 'all':
            write_manifest(out_dir, version, built)
        op.log('version %s' % version)
        return 0
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

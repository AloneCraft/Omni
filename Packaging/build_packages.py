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
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import sys
import tarfile
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402
import urp_profile_layers


def core_target(asset, cfg):
    relative = asset[len(op.DEVELOPMENT_ROOT) + 1:]
    observer = 'Runtime/Observer/Prefabs'
    if relative == observer or relative.startswith(observer + '/'):
        return 'Samples~/CinemachineObserver' + relative[len(observer):]
    return relative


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


def text_for(entry, config, demo_root, rewrite_code, package_name, extra_rewrites=(), exact_rewrites=()):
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
        for source, target in extra_rewrites:
            rewritten = rewritten.replace(source, target)
        for source, target in exact_rewrites:
            if rewritten.count(source) != 1:
                raise op.PackagingError('demoSample document rewrite source is missing or ambiguous: %s' % entry.source_asset)
            rewritten = rewritten.replace(source, target)
    for marker in config['personalMarkers']:
        if marker in rewritten:
            raise op.PackagingError('Personal name or user folder ("%s") in shipped text: %s' % (marker, entry.source_asset))
    if rewritten == text:
        return None
    return (b'\xef\xbb\xbf' if bom else b'') + rewritten.encode('utf-8')


def write_entry(writer, prefix, entry, config, demo_root, rewrite_code, package_name, meta_name=None, extra_rewrites=(), exact_rewrites=()):
    name = prefix + entry.target
    if not entry.is_folder:
        data = text_for(entry, config, demo_root, rewrite_code, package_name, extra_rewrites, exact_rewrites)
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
            with open(path, 'rb') as handle:
                result.append((name, handle.read()))
    return result


def build_core(root, config, version, out_dir, epoch):
    profile_root = os.path.join(root, config['core']['sourceRoot'], 'VersionedUrp~')
    try:
        urp_profile_layers.validate(urp_profile_layers.read_tree(Path(profile_root)),
                                    require_profiles=Path(profile_root).is_dir())
    except (OSError, ValueError, KeyError) as error:
        raise op.PackagingError(str(error)) from error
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

    timeline_source = config['timeline']['source']
    entries[:] = [e for e in entries if e.source_asset != timeline_source
                  and not e.source_asset.startswith(timeline_source + '/')]
    quick_start = config['samples']['items'][0]
    origin = quick_start['source']
    sample_target = 'Samples~/' + quick_start['folder']
    op.collect_tree(root, origin, lambda asset: sample_target + asset[len(origin):], entries, seen)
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
        if required.startswith('VersionedUrp~/') and os.path.isfile(os.path.join(root, cfg['sourceRoot'], required)):
            continue
        if required not in targets:
            raise op.PackagingError('Required file is missing from the package: %s' % required)

    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    path = os.path.join(out_dir, 'Omni-%s.tgz' % version)
    writer = op.TarGzWriter(path, epoch)
    try:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, 'package/', entry, config, demo_root, False, cfg['name'])
        # This directory contains pre-hashed payloads, including .meta data used on activation.
        if 'Runtime' in cfg['roots'] and os.path.isdir(profile_root):
            for directory, dirs, files in os.walk(profile_root):
                dirs.sort()
                for filename in sorted(files):
                    path_to_file = os.path.join(directory, filename)
                    relative = os.path.relpath(path_to_file, profile_root).replace(os.sep, '/')
                    writer.add_bytes('package/VersionedUrp~/' + relative, op.read_file(path_to_file))
        deps = dependencies_for(cfg['dependencies'], versions)
        sample = {k: quick_start[k] for k in ('displayName', 'description')}
        sample['path'] = sample_target
        observer = {'displayName': 'Cinemachine Observer', 'description': 'Observer rig for Unity Cinemachine.',
                    'path': 'Samples~/CinemachineObserver'}
        writer.add_bytes('package/package.json', package_json(
            cfg, version, unity, release, deps, config.get('repository'), [sample, observer], config.get('license')))
        writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
        for name, data in common_files(root, None):
            writer.add_bytes('package/' + name, data)
            writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
    finally:
        writer.close()
    op.log('core: %s (%d bytes, %d entries)' % (path, os.path.getsize(path), len(entries)))
    return path


def build_timeline(root, config, version, out_dir, epoch):
    cfg = config['timeline']
    source = cfg['source']
    entries = []
    op.collect_tree(root, source, lambda asset: 'Runtime' + asset[len(source):], entries, set())
    deps = dependencies_for(cfg['dependencies'], op.manifest_versions(root))
    deps[config['core']['name']] = version
    _, unity, release = op.minimum_unity_version(config)
    path = os.path.join(out_dir, 'Omni.Timeline-%s.tgz' % version)
    with closing(op.TarGzWriter(path, epoch)) as writer:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, 'package/', entry, config, '', False, cfg['name'])
        writer.add_bytes('package/package.json', package_json(
            cfg, version, unity, release, deps, config.get('repository'), license_text=config.get('license')))
        writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
        for name, data in common_files(root, None):
            writer.add_bytes('package/' + name, data)
            writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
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


def experimental_rewrites(config, version, with_samples=False):
    """Experimental の置き場所(Assets/Omni/Experimental/...)を書いた本文を、配布先の配置へ読み替える組。"""
    exp = config['experimental']
    rewrites = [(op.EXPERIMENTAL_DEVELOPMENT_ROOT, 'Packages/' + exp['name'])]
    if with_samples:
        for item in exp['samples']:
            sample_root = 'Assets/Samples/%s/%s/%s' % (exp['displayName'], version, item['displayName'])
            for part in item['sources']:
                rewrites.append((part['source'], sample_root + '/' + part['folder']))
    return rewrites


def build_experimental(root, config, version, out_dir, epoch):
    """Experimental(com.omni.rendering.experimental)。Experimental/Core をパッケージ本体、Experimental/Demos を Samples~ にする。
    Experimental/Development は収録しない。"""
    cfg = config['experimental']
    core = config['core']
    _, unity, release = op.minimum_unity_version(config)
    versions = op.resolved_versions(root)
    entries, seen = [], set()
    source_root = cfg['sourceRoot']
    mapper = lambda asset: asset[len(source_root) + 1:]  # noqa: E731

    for relative in cfg['roots']:
        op.collect_tree(root, '%s/%s' % (source_root, relative), mapper, entries, seen)
    sample_list = []
    for item in cfg['samples']:
        for part in item['sources']:
            origin, folder = part['source'], part['folder']
            if not origin.startswith(op.EXPERIMENTAL_DEMO_ROOT + '/'):
                raise op.PackagingError('experimental: a sample source must be under %s: %s' % (op.EXPERIMENTAL_DEMO_ROOT, origin))
            target = 'Samples~/%s/%s' % (item['folder'], folder)
            op.collect_tree(root, origin, lambda asset, o=origin, t=target: t + asset[len(o):], entries, seen)
        sample_list.append({'displayName': item['displayName'], 'description': item['description'],
                            'path': 'Samples~/%s' % item['folder']})
    op.remove_empty_folders(entries)

    targets = {e.target for e in entries if not e.is_folder}
    for required in cfg['requiredFiles']:
        if required not in targets:
            raise op.PackagingError('Required file is missing from the experimental package: %s' % required)
    if len(targets) != len([e for e in entries if not e.is_folder]):
        raise op.PackagingError('experimental: asset paths collide.')

    rewrites = experimental_rewrites(config, version, True)
    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    path = os.path.join(out_dir, 'Omni.Experimental-%s.tgz' % version)
    writer = op.TarGzWriter(path, epoch)
    try:
        for entry in sorted(entries, key=lambda e: e.target):
            write_entry(writer, 'package/', entry, config, demo_root, True, core['name'], extra_rewrites=rewrites)
        deps = dependencies_for(cfg['dependencies'], versions)
        deps[core['name']] = version
        writer.add_bytes('package/package.json', package_json(
            cfg, version, unity, release, dict(sorted(deps.items())), config.get('repository'), sample_list, config.get('license')))
        writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
        readme = ('# %s\n\nExperimental and **unsupported**: building blocks and demos that show the logarithmic rendering of '
                  '[Omni](https://github.com/%s). APIs and behavior may change, and a part may move into Omni later.\n\n'
                  'Install the Omni package (`%s` %s) first, then this package. The demos are in the Samples tab of this package. '
                  'The Void Debris and DOTS Radial demos need Entities (and Unity Physics, Entities Graphics); without them they are not compiled.\n'
                  % (cfg['displayName'], config.get('repository', ''), core['name'], version)).encode('utf-8')
        writer.add_bytes('package/README.md', readme)
        writer.add_bytes('package/README.md.meta', deterministic_meta(cfg['name'], 'README.md'))
        for name, data in common_files(root, None):
            writer.add_bytes('package/' + name, data)
            writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
    finally:
        writer.close()
    op.log('experimental: %s (%d bytes, %d entries)' % (path, os.path.getsize(path), len(entries)))
    return path


def drop_folders(entries, folders):
    """開発用のフォルダ(中身ごと)を配布物から外す。"""
    for folder in folders:
        if not any(e.source_asset == folder for e in entries):
            raise op.PackagingError('excludeFolders entry is missing: %s' % folder)
    entries[:] = [e for e in entries
                  if not any(e.source_asset == f or e.source_asset.startswith(f + '/') for f in folders)]


def build_installable_demo(root, config, version, out_dir, epoch, core_tgz, expected_core_sha256):
    """Build an independent sample package that depends on the installed Core."""
    cfg = config.get('demoSample')
    if not isinstance(cfg, dict):
        raise op.PackagingError('demoSample configuration is required.')
    if not op.PACKAGE_NAME.fullmatch(cfg.get('name', '')):
        raise op.PackagingError('demoSample package name is invalid.')
    if cfg.get('license') != 'LicenseRef-Omni-Demo-NonCommercial':
        raise op.PackagingError('demoSample requires its separate non-commercial license.')
    for key in ('displayName', 'sampleName'):
        value = cfg.get(key)
        if not isinstance(value, str) or not value.strip() or any(c in value for c in '/\\<>:"|?*\r\n') or value in ('.', '..'):
            raise op.PackagingError('demoSample %s is invalid.' % key)

    def source_path(value):
        if not isinstance(value, str) or not value or os.path.isabs(value) or '\\' in value or ':' in value:
            raise op.PackagingError('demoSample source path is invalid.')
        if any(part in ('', '.', '..') for part in value.split('/')):
            raise op.PackagingError('demoSample source path is invalid: %s' % value)
        candidate = os.path.realpath(os.path.join(root, value))
        if os.path.commonpath((os.path.realpath(root), candidate)) != os.path.realpath(root):
            raise op.PackagingError('demoSample source escapes the project: %s' % value)
        return candidate

    legal = {'LICENSE.md': cfg.get('licenseFile')}
    notices = cfg.get('noticeFiles')
    if not isinstance(notices, dict) or not notices:
        raise op.PackagingError('demoSample third-party notices are required.')
    for name, source in notices.items():
        if (not isinstance(name, str) or os.path.basename(name) != name or
                name in legal or name in ('README.md', 'package.json', 'core-identity.json') or name.endswith('.meta')):
            raise op.PackagingError('demoSample notice name is invalid or duplicated.')
        legal[name] = source
    legal_data = {}
    for name, source in legal.items():
        path = source_path(source)
        if not os.path.isfile(path):
            raise op.PackagingError('demoSample license or notice is missing: %s' % source)
        legal_data[name] = op.read_file(path)

    core_name = config['core']['name']
    if (not isinstance(expected_core_sha256, str) or not re.fullmatch(r'[0-9a-f]{64}', expected_core_sha256)
            or not core_tgz or not os.path.isfile(core_tgz) or op.sha256_file(core_tgz) != expected_core_sha256):
        raise op.PackagingError('demoSample Core archive or SHA-256 is invalid.')
    try:
        with tarfile.open(core_tgz, 'r:gz') as archive:
            manifests = [item for item in archive.getmembers() if item.name == 'package/package.json' and item.isfile()]
            if len(manifests) != 1 or manifests[0].size > 1024 * 1024:
                raise op.PackagingError('demoSample Core package manifest is missing or ambiguous.')
            core_manifest = json.load(archive.extractfile(manifests[0]))
    except (OSError, ValueError, tarfile.TarError) as error:
        raise op.PackagingError('demoSample Core archive is invalid.') from error
    if not isinstance(core_manifest, dict) or core_manifest.get('name') != core_name or core_manifest.get('version') != version:
        raise op.PackagingError('demoSample Core package identity does not match the sample.')

    _, unity, release = op.minimum_unity_version(config)
    versions = op.manifest_versions(root)
    dependencies = dependencies_for(cfg.get('dependencies', []), versions)
    dependencies[core_name] = version
    dependencies[config['experimental']['name']] = version
    dependencies[config['timeline']['name']] = version
    sample_root = 'Assets/Samples/%s/%s/%s' % (cfg['displayName'], version, cfg['sampleName'])
    source = cfg.get('source')
    source_path(source)
    if source != op.DEMO_DEVELOPMENT_ROOT:
        raise op.PackagingError('demoSample source must be the configured demo root.')
    entries, seen = [], set()
    op.collect_tree(root, source, lambda asset: 'Samples~/Demo/Demos' + asset[len(source):], entries, seen)
    drop_folders(entries, cfg.get('excludeFolders', []))
    # 開発専用の C# は明示列挙したものだけを除外し、typo や範囲外は拒否する。
    excluded = cfg.get('excludeAssets', [])
    if not isinstance(excluded, list):
        raise op.PackagingError('demoSample excludeAssets must be a list.')
    excluded_set = set()
    available = {entry.source_asset: entry for entry in entries}
    for asset in excluded:
        source_path(asset)
        if (not asset.startswith(source + '/') or not asset.endswith('.cs') or
                asset in excluded_set or asset not in available or available[asset].is_folder):
            raise op.PackagingError('demoSample exclusion is invalid, duplicated or missing: %s' % asset)
        excluded_set.add(asset)
    entries[:] = [entry for entry in entries if entry.source_asset not in excluded_set]
    rewrites = experimental_rewrites(config, version)
    # 利用上の説明を残し、明示された README の特定文字列だけを置き換える。
    document_items = cfg.get('documentRewrites', [])
    if not isinstance(document_items, list):
        raise op.PackagingError('demoSample documentRewrites must be a list.')
    available = {entry.source_asset: entry for entry in entries}
    document_rewrites = {}
    for item in document_items:
        if not isinstance(item, dict):
            raise op.PackagingError('demoSample document rewrite is invalid.')
        asset, old, new = item.get('asset'), item.get('old'), item.get('new')
        source_path(asset)
        if (not asset.startswith(source + '/') or
                os.path.basename(asset) != 'README.md' or asset not in available or available[asset].is_folder or
                asset in document_rewrites or not isinstance(old, str) or not isinstance(new, str) or
                not old or not new or old == new or len(old) > 4096 or len(new) > 4096 or
                any(c in old + new for c in '\x00\r\n')):
            raise op.PackagingError('demoSample document rewrite is invalid: %s' % asset)
        document_rewrites[asset] = [(old, new)]
    op.remove_empty_folders(entries)
    if len({e.target for e in entries}) != len(entries):
        raise op.PackagingError('demoSample asset paths collide.')
    path = os.path.join(out_dir, 'Omni.DemoSamples-%s.tgz' % version)
    temporary = path + '.tmp'
    if os.path.exists(path) or os.path.exists(temporary):
        raise op.PackagingError('demoSample output already exists.')
    writer = op.TarGzWriter(temporary, epoch)
    try:
        try:
            for entry in sorted(entries, key=lambda e: e.target):
                write_entry(writer, 'package/', entry, config, sample_root + '/Demos', True, core_name,
                            extra_rewrites=rewrites, exact_rewrites=document_rewrites.get(entry.source_asset, ()))
            sample = [{'displayName': cfg['sampleName'], 'description': cfg['description'], 'path': 'Samples~/Demo'}]
            writer.add_bytes('package/package.json', package_json(cfg, version, unity, release, dependencies,
                             config.get('repository'), sample, cfg['license']))
            writer.add_bytes('package/package.json.meta', deterministic_meta(cfg['name'], 'package.json'))
            identity = {'name': core_name, 'version': version, 'sha256': expected_core_sha256}
            writer.add_bytes('package/core-identity.json', (json.dumps(identity, indent=2) + '\n').encode('utf-8'))
            writer.add_bytes('package/core-identity.json.meta', deterministic_meta(cfg['name'], 'core-identity.json'))
            readme = ('# %s\n\nInstall Omni Core %s in the existing project, add this package, '
                      'then import the sample from its Package Manager Samples tab. '
                      'Check the Core archive SHA-256 in core-identity.json against the accepted release. '
                      'The sample is non-commercial; see LICENSE.md and the third-party notices.\n'
                      % (cfg['displayName'], version)).encode('utf-8')
            writer.add_bytes('package/README.md', readme)
            writer.add_bytes('package/README.md.meta', deterministic_meta(cfg['name'], 'README.md'))
            for name, data in legal_data.items():
                writer.add_bytes('package/' + name, data)
                writer.add_bytes('package/' + name + '.meta', deterministic_meta(cfg['name'], name))
        finally:
            writer.close()
        if op.sha256_file(core_tgz) != expected_core_sha256:
            raise op.PackagingError('demoSample Core archive changed during packaging.')
        # Do not replace an archive another process may have created after the initial check.
        try:
            os.link(temporary, path)
        except OSError as error:
            raise op.PackagingError('demoSample output could not be created without replacing an existing file.') from error
        os.unlink(temporary)
    except BaseException:
        if os.path.exists(temporary):
            os.unlink(temporary)
        raise
    return path


def build_demo_unitypackage(root, config, version, out_dir, epoch):
    """Build importable GUID/asset records with dependencies resolved by the installed packages."""
    cfg = config['demo']
    source = cfg['source']
    target = 'Assets/Samples/Omni/%s/Demos' % version
    entries = []
    op.collect_tree(root, source, lambda path: target + path[len(source):], entries, set())
    drop_folders(entries, cfg['excludeFolders'])
    notices = dict(cfg['noticeFiles'], **{'LICENSE.md': cfg['licenseFile'], 'CORE-LICENSE.md': 'LICENSE.md'})
    names = {entry.target for entry in entries}
    if any(target + '/' + name in names for name in notices):
        raise op.PackagingError('Demo legal files collide with a demo asset')
    package = 'Omni-Demos-%s.unitypackage' % version
    guids = set()

    def header(writer, pathname, meta):
        guid = op.read_meta_guid(meta)
        if not guid or guid in guids:
            raise op.PackagingError('Missing or duplicate Unity GUID: ' + pathname)
        guids.add(guid)
        writer.add_bytes(guid + '/pathname', pathname.encode('utf-8'))
        writer.add_bytes(guid + '/asset.meta', meta)
        return guid + '/asset'

    with tempfile.TemporaryDirectory(dir=out_dir, prefix='.omni-samples-') as staging:
        temporary = os.path.join(staging, package)
        with closing(op.TarGzWriter(temporary, epoch)) as writer:
            for entry in sorted(entries, key=lambda item: item.target):
                if entry.meta_path is None:
                    raise op.PackagingError('Demo asset has no importable metadata: ' + entry.target)
                member = header(writer, entry.target, op.read_file(entry.meta_path))
                if not entry.is_folder:
                    data = text_for(entry, config, target, True, config['core']['name'],
                                    extra_rewrites=experimental_rewrites(config, version))
                    if data is None:
                        with open(entry.source_path, 'rb') as handle:
                            if op.is_lfs_pointer(handle.read(1024)):
                                raise op.PackagingError('Git LFS pointer in demo: ' + entry.target)
                        writer.add_file(member, entry.source_path)
                    else:
                        writer.add_bytes(member, data)
            for name, path in sorted(notices.items()):
                pathname = target + '/' + name
                member = header(writer, pathname, deterministic_meta(config['core']['name'], pathname))
                writer.add_bytes(member, op.read_file(os.path.join(root, path)))
        output = os.path.join(out_dir, package)
        os.replace(temporary, output)
    return output


def build_demo(root, config, version, out_dir, epoch, core_tgz, experimental_tgz):
    cfg = config['demo']
    core = config['core']
    # デモは NC、同梱 Core は商用ライセンスを維持する。欠落時は ZIP を開く前に止める。
    if cfg.get('license') != 'LicenseRef-Omni-Demo-NonCommercial' or not cfg.get('licenseFile'):
        raise op.PackagingError('demo: a separate non-commercial license must be declared in packages.json.')
    legal_sources = {'LICENSE.md': cfg['licenseFile'], 'CORE-LICENSE.md': 'LICENSE.md'}
    notices = cfg.get('noticeFiles', {})
    if not all(name in notices for name in ('Third-Party Notices.md', 'Third-Party Notices.txt')):
        raise op.PackagingError('demo: both third-party notices must be declared in packages.json.')
    legal_sources.update(notices)
    legal_files = {}
    for name, source_path in legal_sources.items():
        path = os.path.join(root, source_path)
        if not os.path.isfile(path):
            raise op.PackagingError('demo: required license or notice is missing: %s' % source_path)
        legal_files[name] = op.read_file(path)
    if legal_files['LICENSE.md'] == legal_files['CORE-LICENSE.md']:
        raise op.PackagingError('demo: the demo license must differ from the Core commercial license.')
    if not core_tgz or not os.path.isfile(core_tgz):
        raise op.PackagingError('The demo project embeds the Core package. Build it first or pass --core-tgz.')
    if not experimental_tgz or not os.path.isfile(experimental_tgz):
        raise op.PackagingError('The demo project embeds the Experimental package. Build it first or pass --experimental-tgz.')
    timeline_tgz = os.path.join(out_dir, 'Omni.Timeline-%s.tgz' % version)
    if not os.path.isfile(timeline_tgz):
        raise op.PackagingError('Build the matching Timeline package in the output directory before the demo.')
    experimental_name = config['experimental']['name']
    full_unity, unity, release = op.unity_version(root)
    versions = op.manifest_versions(root)
    demo_root = 'Assets/Samples/Omni/%s/Demos' % version
    entries, seen = [], set()
    source = cfg['source']
    mapper = lambda asset: demo_root + asset[len(source):]  # noqa: E731
    op.collect_tree(root, source, mapper, entries, seen)
    drop_folders(entries, cfg.get('excludeFolders', []))

    folder = 'Omni.Demo-%s/' % version
    path = os.path.join(out_dir, 'Omni.Demo-%s.zip' % version)
    with tempfile.TemporaryDirectory(dir=out_dir, prefix='.omni-demo-') as staging:
        temporary = os.path.join(staging, os.path.basename(path))
        with closing(op.ZipWriter(temporary)) as writer:
            for entry in sorted(entries, key=lambda e: e.target):
                write_entry(writer, folder, entry, config, demo_root, True, core['name'],
                            extra_rewrites=experimental_rewrites(config, version))

            # プロジェクトの雛形(ProjectSettings など)を重ねる。
            template = os.path.join(root, cfg['projectTemplate'])
            if os.path.isdir(template):
                for current, dirs, files in os.walk(template):
                    dirs.sort()
                    for name in sorted(files):
                        full = os.path.join(current, name)
                        rel = os.path.relpath(full, template).replace('\\', '/')
                        if rel in ('ProjectSettings/ProjectVersion.txt', 'Packages/manifest.json', 'README.md') or rel in legal_files:
                            continue  # 生成するもの
                        writer.add_file(folder + rel, full)
            writer.add_bytes(folder + 'ProjectSettings/ProjectVersion.txt',
                             ('m_EditorVersion: %s\n' % full_unity).encode('ascii'))
            deps = dependencies_for(cfg['dependencies'], versions)
            tgz_name = os.path.basename(core_tgz)
            deps[core['name']] = 'file:' + tgz_name
            experimental_tgz_name = os.path.basename(experimental_tgz)
            deps[experimental_name] = 'file:' + experimental_tgz_name
            deps[config['timeline']['name']] = 'file:' + os.path.basename(timeline_tgz)
            manifest = {'dependencies': dict(sorted(deps.items()))}
            writer.add_bytes(folder + 'Packages/manifest.json', (json.dumps(manifest, indent=2) + '\n').encode('utf-8'))
            writer.add_file(folder + 'Packages/' + tgz_name, core_tgz)
            writer.add_file(folder + 'Packages/' + experimental_tgz_name, experimental_tgz)
            writer.add_file(folder + 'Packages/' + os.path.basename(timeline_tgz), timeline_tgz)
            # The demos ship in the standard rendering state (the logarithmic shaders are generated for each project),
            # so the README has to say how to switch before Play.
            readme = ('# Omni Demo %s\n\nA Unity %s project with the Omni demos (EarthToMoon, SolarSystem, CosmicScale).\n\n'
                      '1. Open this folder with Unity %s in Unity Hub.\n'
                      '2. Open a scene under `Assets/Samples/Omni/%s/Demos`.\n'
                      '3. The demos are saved in the standard rendering state. Open Omni Manager from the Omni overlay in the Scene View '
                      'and choose **Logarithmic Rendering**: Omni generates the logarithmic shaders for this project and switches the '
                      'materials. Choose **Standard Rendering** to switch back.\n'
                      '4. Press Play.\n\n'
                      'The Omni package (%s) is installed from `Packages/%s`.\n\n'
                      '**Non-commercial demo and derived datasets only.** See `LICENSE.md`. '
                      'The embedded Core package retains its commercial license (`CORE-LICENSE.md`).\n\n'
                      'Mars imagery: ESA, J. Carter; ESA/Mars Express/OMEGA (PI J.-P. Bibring, IAS), Ody et al. (2012). '
                      'Adapted from the [ESA Planetary Science Archive](https://psa.esa.int/), '
                      'under [CC BY-NC 3.0 IGO](https://creativecommons.org/licenses/by-nc/3.0/igo/) and '
                      '[ESA archive terms](https://www.cosmos.esa.int/web/esdc/terms-and-conditions). '
                      'Changes: missing-data fill, stripe reduction, albedo-based false colour, resampling and tile baking. '
                      'See `Third-Party Notices.md` and `Third-Party Notices.txt` for full credits.\n'
                      % (version, unity, full_unity, version, core['name'], tgz_name)).encode('utf-8')
            writer.add_bytes(folder + 'README.md', readme)
            for name, data in legal_files.items():
                writer.add_bytes(folder + name, data)
        os.replace(temporary, path)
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

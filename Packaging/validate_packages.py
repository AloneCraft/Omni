#!/usr/bin/env python3
"""Developer CLI が作った配布物を、Unity を使わずに検査する(Unity での検査は Packaging/unity-validation)。

  python Packaging/validate_packages.py --dir dist --tag v0.1.0

失敗したら終了コード1。検査の内容:
  - 3つのファイル名・package.json の version・タグが全て一致し、unity／unityRelease が packages.json の minimumUnity と一致する
  - package.json が JSON として正しく、name/version/依存/samples が正しい
  - 禁止のパス(Library/Temp/Logs/obj/Build/UserSettings/.git)が無い、Git LFS のポインタが残っていない
  - 個人名・利用者のフォルダが本文に無い
  - 全ての資産に .meta があり、GUID が重複しない(Core・Samples・Demo をまたいで)
  - asmdef の参照が、パッケージ内の asmdef か Unity 標準の assembly に解決できる
  - C# の開発メニュー(Window/Omni Development/)は、開発プロジェクトだけが定義する OMNI_DEVELOPMENT の中でしか登録されていない(利用者のメニューへ出さない)
  - Experimental は Core と同じバージョンの Core に依存し、Development を含まず、DOTS を参照する Samples の asmdef が defineConstraints で守られている
  - Samples の依存が Core と同じバージョン、samples の path が実在する
  - Demo は Unity プロジェクトとして開ける構造(Assets/Packages/ProjectSettings、開発環境の ProjectVersion.txt と同じ Unity バージョン、Core の .tgz を同梱)
"""
import argparse
import hashlib
import io
import json
import os
import re
import sys
import tarfile
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402
import urp_profile_layers

# Unity が提供する assembly(asmdef の参照を解決できなくても許す接頭辞)。
UNITY_ASSEMBLY_PREFIXES = ('Unity.', 'UnityEngine', 'UnityEditor', 'System', 'mscorlib', 'nunit.')


class Report:
    def __init__(self):
        self.errors = []
        self.notes = []

    def error(self, message):
        self.errors.append(message)

    def note(self, message):
        self.notes.append(message)


def forbidden(path, config):
    """プロジェクト/パッケージの直下にあってはいけないもの(Library など)と、どこにあってもいけないもの(.git など)。"""
    segments = path.split('/')
    return segments[0] in config['forbiddenRootParts'] or any(part in segments for part in config['forbiddenAnywhere'])


def read_tar(path, report, label):
    """tgz の (名前→内容) を返す。大きいファイルは先頭だけ。"""
    members = {}
    with tarfile.open(path, 'r:gz') as archive:
        for member in archive:
            if not member.isfile():
                continue
            data = archive.extractfile(member).read() if member.size <= 8 * 1024 * 1024 else b''
            members[member.name] = (member.size, data)
    if not members:
        report.error('%s: the archive is empty' % label)
    return members


def check_common_files(files, root_prefix, config, report, label, check_meta=True):
    """files: 名前→(size, data)。root_prefix は 'package/' など。"""
    guids = {}
    names = set(files)
    for name, (size, data) in files.items():
        rel = name[len(root_prefix):] if name.startswith(root_prefix) else name
        if forbidden(rel, config):
            report.error('%s: forbidden path: %s' % (label, name))
        if op.is_lfs_pointer(data):
            report.error('%s: Git LFS pointer instead of content: %s' % (label, name))
        ext = os.path.splitext(name)[1].lower()
        if ext in config['textExtensions'] and data:
            text = data.decode('utf-8', 'replace')
            for marker in config['personalMarkers']:
                if marker in text:
                    report.error('%s: personal name or user folder "%s" in %s' % (label, marker, name))
        if rel.startswith('VersionedUrp~/'):
            continue  # Profile data is imported only after selecting a matching converter.
        if name.endswith('.meta'):
            guid = op.read_meta_guid(data)
            if guid is None:
                report.error('%s: no guid in %s' % (label, name))
            elif guid in guids:
                report.error('%s: duplicate guid %s: %s and %s' % (label, guid, guids[guid], name))
            else:
                guids[guid] = name
        elif check_meta and not (label == 'core' and rel == '.attestation.p7m') and not any(
                part.endswith('~') for part in rel.split('/')[:-1]):
            if name + '.meta' not in names:
                report.error('%s: missing .meta for %s' % (label, name))
    return guids


def check_injection_fingerprint(files, report):
    prefix = 'package/Runtime/Sharders/'
    digest = hashlib.sha256()
    paths = [name[len(prefix):] for name in files if name.startswith(prefix)]
    for path in sorted(paths, key=lambda value: (value.lower().split('/'), value)):
        size, data = files[prefix + path]
        if len(data) != size:
            report.error('core: incomplete injection data: ' + path)
            return
        digest.update((path + '\0').encode('utf-8'))
        digest.update(hashlib.sha256(data).digest())
    for name, (_, data) in files.items():
        if name.startswith('package/VersionedUrp~/Compatibility/') and name.endswith('.json'):
            if json.loads(data)['injectionSha256'] != digest.hexdigest():
                report.error('core: injection fingerprint differs from ' + name)


def asmdef_check(files, root_prefix, report, label, extra_known=()):
    """package 内の asmdef の参照が解決できるか。"""
    asmdefs = {}
    definitions = []
    guid_to_name = {}
    for name, (size, data) in files.items():
        if name.startswith(root_prefix + 'VersionedUrp~/'):
            continue
        if name.endswith('.asmdef'):
            try:
                definition = json.loads(data.decode('utf-8-sig'))
            except ValueError:
                report.error('%s: invalid asmdef JSON: %s' % (label, name))
                continue
            assembly = definition.get('name') if isinstance(definition, dict) else None
            if not isinstance(assembly, str) or not assembly.strip():
                report.error('%s: invalid assembly name in %s' % (label, name))
                continue
            if assembly in asmdefs or assembly in extra_known:
                report.error('%s: duplicate assembly %s in %s' % (label, assembly, name))
            else:
                asmdefs[assembly] = name
            definitions.append((assembly, name, definition))
            meta = files.get(name + '.meta')
            if meta:
                guid = op.read_meta_guid(meta[1])
                if guid:
                    guid_to_name[guid] = assembly
    known = set(asmdefs) | set(extra_known)
    for name, path, definition in definitions:
        for reference in definition.get('references', []):
            if reference.startswith('GUID:'):
                if reference[5:] not in guid_to_name and not reference[5:].startswith('0000'):
                    report.note('%s: %s references a GUID outside the package (%s)' % (label, name, reference))
                continue
            if reference in known or reference.startswith(UNITY_ASSEMBLY_PREFIXES):
                continue
            report.error('%s: %s references unknown assembly %s' % (label, path, reference))
    return set(asmdefs)


def check_development_menus(files, report, label):
    """配布物の C# が、開発メニュー(Window/Omni Development/)を OMNI_DEVELOPMENT の外で登録していないこと(利用者のメニューへ出さない)。"""
    for name, (size, data) in files.items():
        if not name.endswith('.cs') or not data:
            continue
        for line, path in op.ungated_development_menus(data.decode('utf-8-sig', 'replace')):
            report.error('%s: development menu %s is registered outside #if %s: %s:%d'
                         % (label, path, op.DEVELOPMENT_SYMBOL, name, line))


def validate_package_json(data, expected_name, expected_version, config, report, label, expected_unity=None):
    try:
        package = json.loads(data.decode('utf-8'))
    except ValueError as error:
        report.error('%s: package.json is not valid JSON: %s' % (label, error))
        return None
    if package.get('name') != expected_name:
        report.error('%s: package name %r != %r' % (label, package.get('name'), expected_name))
    if not op.PACKAGE_NAME.match(str(package.get('name', ''))):
        report.error('%s: invalid package name %r' % (label, package.get('name')))
    if package.get('version') != expected_version:
        report.error('%s: package.json version %r != tag version %r' % (label, package.get('version'), expected_version))
    if not op.SEMVER.match(str(package.get('version', ''))):
        report.error('%s: invalid version %r' % (label, package.get('version')))
    if expected_unity and package.get('unity') != expected_unity[1]:
        report.error('%s: unity %r != %r (packages.json minimumUnity)' % (label, package.get('unity'), expected_unity[1]))
    if expected_unity and package.get('unityRelease') != expected_unity[2]:
        report.error('%s: unityRelease %r != %r (packages.json minimumUnity)' % (label, package.get('unityRelease'), expected_unity[2]))
    # Asset Store は author を必須とし、発行者名と同じにするよう求める。個人名などの別の値は通さない。
    if package.get('author') != {'name': config['publisherName']}:
        report.error('%s: package.json author %r must be exactly the publisher name %r (packages.json publisherName)'
                     % (label, package.get('author'), config['publisherName']))
    if config.get('license') and package.get('license') != config['license']:
        report.error('%s: package.json license %r != %r (packages.json license)' % (label, package.get('license'), config['license']))
    return package


def validate_demo_licenses(archive, folder, root, config, report):
    """デモ専用 NC ライセンスと Core の商用ライセンス・出典通知が実体まで一致するか確認する。"""
    cfg = config['demo']
    if cfg.get('license') != 'LicenseRef-Omni-Demo-NonCommercial' or not cfg.get('licenseFile'):
        report.error('demo: a separate non-commercial license must be declared in packages.json.')
        return
    sources = {'LICENSE.md': cfg['licenseFile'], 'CORE-LICENSE.md': 'LICENSE.md'}
    notices = cfg.get('noticeFiles', {})
    for name in ('Third-Party Notices.md', 'Third-Party Notices.txt'):
        if name not in notices:
            report.error('demo: required notice is not declared: %s' % name)
    sources.update(notices)
    for name, source_path in sources.items():
        try:
            actual = archive.read(folder + name)
        except KeyError:
            report.error('demo: required license or notice is missing: %s' % name)
            continue
        path = os.path.join(root, source_path)
        if not os.path.isfile(path):
            report.error('demo: license or notice source is missing: %s' % source_path)
        elif actual != op.read_file(path):
            report.error('demo: license or notice differs from its declared source: %s' % name)
    try:
        if archive.read(folder + 'LICENSE.md') == archive.read(folder + 'CORE-LICENSE.md'):
            report.error('demo: the demo license must differ from the Core commercial license.')
    except KeyError:
        pass  # 欠落は上で報告済み。


def check_demo_unitypackage(archive_path, version, report):
    root = 'Assets/Samples/Omni/%s/Demos' % version
    paths, records, folders = {}, {}, set()
    with tarfile.open(archive_path, 'r|gz') as archive:
        for member in archive:
            if member.isdir():
                continue
            parts = member.name.strip('/').split('/')
            if len(parts) != 2 or not member.isfile() or parts[1] not in ('asset', 'asset.meta', 'pathname', 'preview.png'):
                report.error('large samples: unexpected archive member: ' + member.name)
                continue
            guid, kind = parts
            members = records.setdefault(guid, set())
            if kind in members:
                report.error('large samples: duplicate member: ' + member.name)
            members.add(kind)
            if kind == 'pathname':
                path = archive.extractfile(member).read().decode('utf-8').rstrip('\\r\\n')
                if path != root and not path.startswith(root + '/') or any(part in ('', '.', '..') for part in path.split('/')) or '\\\\' in path:
                    report.error('large samples: invalid import path: ' + path)
                if path in paths:
                    report.error('large samples: duplicate import path: ' + path)
                paths[path] = guid
            elif kind == 'asset.meta':
                meta = archive.extractfile(member).read()
                if op.read_meta_guid(meta) != guid:
                    report.error('large samples: GUID differs from metadata: ' + guid)
                if b'folderAsset: yes' in meta.splitlines():
                    folders.add(guid)
    for guid, members in records.items():
        required = {'pathname', 'asset.meta'} if guid in folders else {'pathname', 'asset.meta', 'asset'}
        if not required.issubset(members):
            report.error('large samples: incomplete record: ' + guid)
    if sum(path.endswith('.unity') for path in paths) < 3:
        report.error('large samples: expected at least three scenes')
    for name in ('LICENSE.md', 'CORE-LICENSE.md', 'Third-Party Notices.md', 'Third-Party Notices.txt'):
        if root + '/' + name not in paths:
            report.error('large samples: missing ' + name)


def validate(directory, tag, out_report=None):
    root = op.repo_root()
    config = op.load_config(root)
    minimum_unity = op.minimum_unity_version(config)
    report = Report()
    version = op.version_from_tag(tag)
    unity = op.unity_version(root)
    core_cfg, samples_cfg = config['core'], config['samples']
    experimental_cfg = config['experimental']

    core_path = os.path.join(directory, 'Omni-%s.tgz' % version)
    samples_path = os.path.join(directory, 'Omni.Samples-%s.tgz' % version)
    demo_path = os.path.join(directory, 'Omni.Demo-%s.zip' % version)
    experimental_path = os.path.join(directory, 'Omni.Experimental-%s.tgz' % version)
    timeline_path = os.path.join(directory, 'Omni.Timeline-%s.tgz' % version)
    demos_archive = os.path.join(directory, 'Omni-Demos-%s.unitypackage' % version)
    for path in (core_path, experimental_path, samples_path, demo_path, timeline_path):
        if not os.path.isfile(path):
            report.error('Release asset is missing: %s' % os.path.basename(path))
    if report.errors:
        return report

    if os.path.isfile(demos_archive):
        check_demo_unitypackage(demos_archive, version, report)
    else:
        report.error('Release asset is missing: ' + os.path.basename(demos_archive))

    # --- Core ---
    if os.path.getsize(core_path) > config['limits']['tgzMaxBytes']:
        report.error('Core .tgz exceeds the UPM size limit')
    core_files = read_tar(core_path, report, 'core')
    if not all(name.startswith('package/') for name in core_files):
        report.error('core: every entry must be under package/')
    core_guids = check_common_files(core_files, 'package/', config, report, 'core')
    package = None
    if 'package/package.json' not in core_files:
        report.error('core: package/package.json is missing')
    else:
        package = validate_package_json(core_files['package/package.json'][1], core_cfg['name'], version, config,
                                        report, 'core', minimum_unity)
        if package:
            for name in core_cfg['dependencies']:
                if name not in package.get('dependencies', {}):
                    report.error('core: dependency %s is missing' % name)
    for required in core_cfg['requiredFiles']:
        if 'package/' + required not in core_files:
            report.error('core: required file is missing: %s' % required)
    if config.get('license'):
        if 'package/LICENSE.md' not in core_files:
            report.error('core: package/LICENSE.md is missing (packages.json declares a license)')
    check_injection_fingerprint(core_files, report)
    profile_prefix = 'package/VersionedUrp~/'
    try:
        urp_profile_layers.validate({name[len(profile_prefix):]: data
                                     for name, (_, data) in core_files.items()
                                     if name.startswith(profile_prefix)},
                                    require_profiles=any(name.startswith("VersionedUrp~/")
                                                         for name in core_cfg['requiredFiles']))
    except (ValueError, KeyError) as error:
        report.error(str(error))
    core_asm = asmdef_check(core_files, 'package/', report, 'core')
    check_development_menus(core_files, report, 'core')
    if not core_asm:
        report.error('core: no assembly definitions found')
    optional = {'com.unity.timeline', 'com.unity.cinemachine', 'com.unity.entities',
                config['timeline']['name'], config['experimental']['name']}
    if package and optional.intersection(package.get('dependencies', {})):
        report.error('core: optional packages must not be required')
    if any(name.startswith(('package/Verification/', 'package/Runtime/Sequencer/')) for name in core_files):
        report.error('core: verification or timeline assets leaked into Core')
    if 'package/Runtime/Observer/Prefabs/RadialObserverRig.prefab' in core_files:
        report.error('core: Cinemachine observer prefab is imported before Cinemachine is installed')
    timeline_files = read_tar(timeline_path, report, 'timeline')
    timeline_guids = check_common_files(timeline_files, 'package/', config, report, 'timeline')
    timeline_asm = asmdef_check(timeline_files, 'package/', report, 'timeline', core_asm)
    if 'Omni.Sequencer.Runtime' not in timeline_asm or set(core_guids).intersection(timeline_guids):
        report.error('timeline: missing sequencer assembly or GUID collision with Core')
    timeline_manifest = validate_package_json(timeline_files.get('package/package.json', (0, b'{}'))[1],
                                              config['timeline']['name'], version, config, report, 'timeline', minimum_unity)
    if timeline_manifest:
        deps = timeline_manifest.get('dependencies', {})
        if deps.get(core_cfg['name']) != version or 'com.unity.timeline' not in deps:
            report.error('timeline: missing same-version Core or Unity Timeline dependency')
    for name, (size, data) in core_files.items():
        if name.endswith('.cs') and b'Assets/Omni/' in data:
            pass  # コメントや文字列の説明。直書きの検査は C# 側のテストが行う

    # --- Experimental ---
    if os.path.getsize(experimental_path) > config['limits']['tgzMaxBytes']:
        report.error('experimental: the .tgz exceeds the UPM size limit')
    experimental_files = read_tar(experimental_path, report, 'experimental')
    if not all(name.startswith('package/') for name in experimental_files):
        report.error('experimental: every entry must be under package/')
    experimental_guids = check_common_files(experimental_files, 'package/', config, report, 'experimental')
    check_development_menus(experimental_files, report, 'experimental')
    if any(name.startswith('package/Development/') or '/Development/' in name for name in experimental_files):
        report.error('experimental: the Development folder must not be shipped')
    if config.get('license') and 'package/LICENSE.md' not in experimental_files:
        report.error('experimental: package/LICENSE.md is missing (packages.json declares a license)')
    if 'package/package.json' not in experimental_files:
        report.error('experimental: package/package.json is missing')
    else:
        package = validate_package_json(experimental_files['package/package.json'][1], experimental_cfg['name'], version,
                                        config, report, 'experimental', minimum_unity)
        if package:
            dependencies = package.get('dependencies', {})
            if dependencies.get(core_cfg['name']) != version:
                report.error('experimental: must depend on %s %s' % (core_cfg['name'], version))
            for name in experimental_cfg['dependencies']:
                if name not in dependencies:
                    report.error('experimental: dependency %s is missing' % name)
            for sample in package.get('samples', []):
                prefix = 'package/' + sample.get('path', '') + '/'
                if not any(n.startswith(prefix) for n in experimental_files):
                    report.error('experimental: sample path does not exist: %s' % sample.get('path'))
            if not package.get('samples'):
                report.error('experimental: package.json lists no samples')
    for required in experimental_cfg['requiredFiles']:
        if 'package/' + required not in experimental_files:
            report.error('experimental: required file is missing: %s' % required)
    # 本体の assembly を参照できる(本体に依存する)。本体と同名の assembly は重複として拒否する。
    experimental_asm = asmdef_check(experimental_files, 'package/', report, 'experimental', core_asm)
    if not experimental_asm:
        report.error('experimental: no assembly definitions found')
    if set(core_guids) & set(experimental_guids):
        report.error('GUIDs shared between core and experimental: %s' % sorted(set(core_guids) & set(experimental_guids))[:3])
    # Entities などの無い環境で Samples の asmdef が壊れないよう、DOTS を参照する asmdef は defineConstraints で守られていること。
    for name, (size, data) in experimental_files.items():
        if not name.endswith('.asmdef') or not name.startswith('package/Samples~/'):
            continue
        try:
            definition = json.loads(data.decode('utf-8-sig'))
        except ValueError:
            continue
        dots = [r for r in definition.get('references', []) if r.startswith(('Unity.Entities', 'Unity.Physics'))]
        if dots and not definition.get('defineConstraints'):
            report.error('experimental: %s references %s without defineConstraints (it breaks projects without Entities)' % (name, dots[0]))

    # --- Samples ---
    samples_files = read_tar(samples_path, report, 'samples')
    sample_guids = check_common_files(samples_files, 'package/', config, report, 'samples', check_meta=True)
    check_development_menus(samples_files, report, 'samples')
    if config.get('license') and 'package/LICENSE.md' not in samples_files:
        report.error('samples: package/LICENSE.md is missing (packages.json declares a license)')
    package = None
    if 'package/package.json' in samples_files:
        package = validate_package_json(samples_files['package/package.json'][1], samples_cfg['name'], version,
                                        config, report, 'samples', minimum_unity)
    else:
        report.error('samples: package/package.json is missing')
    if package:
        if package.get('dependencies', {}).get(core_cfg['name']) != version:
            report.error('samples: must depend on %s %s' % (core_cfg['name'], version))
        sample_entries = package.get('samples', [])
        if not sample_entries:
            report.error('samples: package.json lists no samples')
        for sample in sample_entries:
            prefix = 'package/' + sample.get('path', '') + '/'
            if not any(n.startswith(prefix) for n in samples_files):
                report.error('samples: path does not exist: %s' % sample.get('path'))
            for key in ('displayName', 'description', 'path'):
                if not sample.get(key):
                    report.error('samples: a sample is missing %s' % key)
    overlap = (set(core_guids) | set(experimental_guids)) & set(sample_guids)
    # The legacy package contains the same Quick Start sample until it is imported.
    overlap = {guid for guid in overlap if not (
        core_guids.get(guid, '').startswith('package/Samples~/QuickStart') and
        sample_guids[guid] == core_guids[guid] and
        samples_files[sample_guids[guid]] == core_files[core_guids[guid]])}
    if overlap:
        report.error('GUIDs shared between core and samples: %s' % sorted(overlap)[:3])

    # --- Demo project ---
    folder = 'Omni.Demo-%s/' % version
    if os.path.getsize(demo_path) > config['limits']['demoZipMaxBytes']:
        report.error('demo: the zip exceeds the GitHub release asset limit')
    with zipfile.ZipFile(demo_path) as archive:
        names = archive.namelist()
        if archive.testzip() is not None:
            report.error('demo: the zip is corrupt')
        for name in names:
            if not name.startswith(folder):
                report.error('demo: entry outside %s: %s' % (folder, name))
                break
        rel_names = [n[len(folder):] for n in names if n.startswith(folder)]
        validate_demo_licenses(archive, folder, root, config, report)
        for top in ('Assets/', 'Packages/', 'ProjectSettings/'):
            if not any(n.startswith(top) for n in rel_names):
                report.error('demo: %s is missing (not a Unity project)' % top)
        for name in rel_names:
            if forbidden(name, config):
                report.error('demo: forbidden path: %s' % name)
        try:
            version_text = archive.read(folder + 'ProjectSettings/ProjectVersion.txt').decode('utf-8')
            if unity[0] not in version_text:
                report.error('demo: ProjectVersion.txt is not %s' % unity[0])
        except KeyError:
            report.error('demo: ProjectSettings/ProjectVersion.txt is missing')
        try:
            manifest = json.loads(archive.read(folder + 'Packages/manifest.json').decode('utf-8'))
            dependency = manifest['dependencies'].get(core_cfg['name'])
            expected = 'file:Omni-%s.tgz' % version
            if dependency != expected:
                report.error('demo: manifest dependency %s is %r, expected %r' % (core_cfg['name'], dependency, expected))
            if folder + 'Packages/Omni-%s.tgz' % version not in names:
                report.error('demo: the Core .tgz is not embedded')
            else:
                embedded = archive.read(folder + 'Packages/Omni-%s.tgz' % version)
                with open(core_path, 'rb') as handle:
                    if handle.read() != embedded:
                        report.error('demo: the embedded Core .tgz differs from the release asset')
            timeline_filename = os.path.basename(timeline_path)
            if manifest['dependencies'].get(config['timeline']['name']) != 'file:' + timeline_filename:
                report.error('demo: missing matching Omni Timeline dependency')
            elif archive.read(folder + 'Packages/' + timeline_filename) != op.read_file(timeline_path):
                report.error('demo: embedded Timeline differs from the release asset')
            expected_experimental = 'file:Omni.Experimental-%s.tgz' % version
            if manifest['dependencies'].get(experimental_cfg['name']) != expected_experimental:
                report.error('demo: manifest dependency %s is not %r' % (experimental_cfg['name'], expected_experimental))
            elif folder + 'Packages/Omni.Experimental-%s.tgz' % version not in names:
                report.error('demo: the Experimental .tgz is not embedded')
            else:
                with open(experimental_path, 'rb') as handle:
                    if handle.read() != archive.read(folder + 'Packages/Omni.Experimental-%s.tgz' % version):
                        report.error('demo: the embedded Experimental .tgz differs from the release asset')
        except (KeyError, ValueError) as error:
            report.error('demo: Packages/manifest.json problem: %s' % error)
        demo_root = 'Assets/Samples/Omni/%s/Demos/' % version
        scenes = [n for n in rel_names if n.startswith(demo_root) and n.endswith('.unity')]
        if len(scenes) < 3:
            report.error('demo: expected at least 3 demo scenes, found %d' % len(scenes))
        demo_guids = {}
        for name in names:
            if not name.endswith('.meta') or not name.startswith(folder + 'Assets/'):
                continue
            guid = op.read_meta_guid(archive.read(name)[:4096])
            if guid is None:
                report.error('demo: no guid in %s' % name)
            elif guid in demo_guids:
                report.error('demo: duplicate guid %s' % guid)
            else:
                demo_guids[guid] = name
        shared = set(demo_guids) & (set(core_guids) | set(experimental_guids))
        if shared:
            report.error('GUIDs shared between demo and core: %s' % sorted(shared)[:3])
        for name in names:
            if name.endswith(('.cs', '.shader', '.hlsl')):
                head = archive.read(name)
                if op.is_lfs_pointer(head[:1024]):
                    report.error('demo: Git LFS pointer: %s' % name)
                    break
        check_development_menus({name: (0, archive.read(name)) for name in names if name.endswith('.cs')}, report, 'demo')
        # Demo 内と Core の assembly を合わせて照合し、重複も拒否する。
        asm_files = {name: (0, archive.read(name)) for name in names
                     if name.endswith(('.asmdef', '.asmdef.meta'))}
        asmdef_check(asm_files, folder, report, 'demo', set(core_asm) | set(experimental_asm) | set(timeline_asm))

    if out_report:
        with open(out_report, 'w', encoding='utf-8') as handle:
            json.dump({'version': version, 'errors': report.errors, 'notes': report.notes}, handle, indent=2)
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--dir', default='dist')
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'))
    parser.add_argument('--version', help='ローカル用: タグの代わりにバージョンを指定')
    parser.add_argument('--report')
    args = parser.parse_args(argv)
    try:
        tag = args.tag if not args.version else 'v' + args.version
        report = validate(os.path.abspath(args.dir), tag, args.report)
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1
    for note in report.notes:
        print('note: %s' % note)
    if report.errors:
        for error in report.errors:
            print('ERROR: %s' % error, file=sys.stderr)
        print('%d validation error(s).' % len(report.errors), file=sys.stderr)
        return 1
    print('Static validation passed.')
    return 0


if __name__ == '__main__':
    sys.exit(main())

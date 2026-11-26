"""Omni の配布物を作る・検査するための共通部品（標準ライブラリだけ。Windows でも Linux でも動く）。"""
import gzip
import hashlib
import io
import json
import os
import re
import sys
import tarfile
import zipfile

SEMVER = re.compile(r'^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$')
PACKAGE_NAME = re.compile(r'^[a-z0-9][a-z0-9-]*(\.[a-z0-9][a-z0-9-]*)+$')
UNITY_VERSION = re.compile(r'^(\d+)\.(\d+)\.(\d+)([a-z])(\d+)$')
UNITY_STAGES = 'abfp'
DEVELOPMENT_ROOT = 'Assets/Omni/Core'
DEMO_DEVELOPMENT_ROOT = 'Assets/Omni/Demos'
EXPERIMENTAL_DEVELOPMENT_ROOT = 'Assets/Omni/Experimental/Core'
EXPERIMENTAL_DEMO_ROOT = 'Assets/Omni/Experimental/Demos'
LFS_POINTER_PREFIX = b'version https://git-lfs.github.com/spec/'


class PackagingError(Exception):
    """検査に通らない、または入力が足りない。CI を失敗させる。"""


def repo_root():
    return os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))


def load_config(root=None):
    root = root or repo_root()
    with open(os.path.join(root, 'Packaging', 'packages.json'), encoding='utf-8') as handle:
        return json.load(handle)


def version_from_tag(tag):
    """Git のタグ(v0.1.0 または refs/tags/v0.1.0)からバージョンを取る。形式が違えば失敗する。"""
    if not tag:
        raise PackagingError('The Git tag is empty. Pass --tag vX.Y.Z or set GITHUB_REF_NAME.')
    name = tag[len('refs/tags/'):] if tag.startswith('refs/tags/') else tag
    if not name.startswith('v'):
        raise PackagingError('Tag "%s" does not start with "v".' % name)
    version = name[1:]
    if not SEMVER.match(version):
        raise PackagingError('Tag "%s" is not a semantic version (vMAJOR.MINOR.PATCH[-prerelease]).' % name)
    return version


def split_unity_version(full, source):
    """6000.6.0f1 → (6000.6.0f1, package.json の unity 欄 6000.6, unityRelease 0f1)。形式が違えば失敗する。"""
    parts = UNITY_VERSION.fullmatch(full) if isinstance(full, str) else None
    if not parts:
        raise PackagingError('Unexpected Unity version format in %s: %r' % (source, full))
    return full, '%s.%s' % (parts.group(1), parts.group(2)), '%s%s%s' % (parts.group(3), parts.group(4), parts.group(5))


def unity_version_key(full):
    """Unity のバージョンを大小比較できる形にする(a < b < f < p)。"""
    parts = UNITY_VERSION.fullmatch(full)
    if not parts or parts.group(4) not in UNITY_STAGES:
        raise PackagingError('Cannot compare Unity version: %s' % full)
    return (int(parts.group(1)), int(parts.group(2)), int(parts.group(3)),
            UNITY_STAGES.index(parts.group(4)), int(parts.group(5)))


def unity_version(root=None):
    """開発環境の ProjectSettings/ProjectVersion.txt から (完全なバージョン, unity 欄, unityRelease) を返す(デモのプロジェクトと Unity での検査の版)。"""
    root = root or repo_root()
    path = os.path.join(root, 'ProjectSettings', 'ProjectVersion.txt')
    if not os.path.isfile(path):
        raise PackagingError('ProjectSettings/ProjectVersion.txt was not found.')
    with open(path, encoding='utf-8') as handle:
        text = handle.read()
    match = re.search(r'm_EditorVersion:\s*(\S+)', text)
    if not match:
        raise PackagingError('m_EditorVersion was not found in ProjectVersion.txt.')
    return split_unity_version(match.group(1), 'ProjectVersion.txt')


def minimum_unity_version(config):
    """UPM パッケージが対応する Unity の最低版(package.json の unity／unityRelease)を packages.json の minimumUnity から返す。

    開発環境の ProjectVersion.txt から取らないのは、開発環境を上げただけで最低版も上がり、
    古いパッチ版のプロジェクトへ入らなくなるため。無ければ開発環境の版で代用せず失敗する。
    """
    if 'minimumUnity' not in config:
        raise PackagingError('packages.json has no "minimumUnity" (the oldest Unity the packages support, e.g. "6000.6.0f1").')
    return split_unity_version(config['minimumUnity'], 'packages.json minimumUnity')


def manifest_versions(root=None):
    """リポジトリの Packages/manifest.json の依存のバージョン(配布物の依存はここへ揃える)。"""
    root = root or repo_root()
    with open(os.path.join(root, 'Packages', 'manifest.json'), encoding='utf-8') as handle:
        return json.load(handle)['dependencies']


def resolved_versions(root=None):
    """manifest.json に直接書かれた依存に、packages-lock.json で解決済みの間接依存(Collections など)を足した版。manifest が優先。"""
    root = root or repo_root()
    versions = {}
    lock = os.path.join(root, 'Packages', 'packages-lock.json')
    if os.path.isfile(lock):
        with open(lock, encoding='utf-8') as handle:
            for name, info in json.load(handle).get('dependencies', {}).items():
                if isinstance(info, dict) and re.fullmatch(r'\d+\.\d+\.\d+.*', str(info.get('version', ''))):
                    versions[name] = info['version']
    versions.update(manifest_versions(root))
    return versions


def is_lfs_pointer(data):
    return len(data) < 1024 and data.startswith(LFS_POINTER_PREFIX)


def read_file(path, allow_lfs_pointers=False):
    with open(path, 'rb') as handle:
        data = handle.read()
    if not allow_lfs_pointers and is_lfs_pointer(data):
        raise PackagingError('Git LFS pointer found instead of the file content (run git lfs pull): %s' % path)
    return data


def rewrite_paths(text, demo_root, package_name):
    """開発プロジェクトの配置(Assets/Omni/Core と Assets/Omni/Demos)を書いた本文を、配布先の配置へ読み替える。"""
    return (text
            .replace(DEMO_DEVELOPMENT_ROOT, demo_root)
            .replace(DEVELOPMENT_ROOT, 'Packages/' + package_name))


def read_meta_guid(meta_bytes):
    match = re.search(rb'^guid: ([0-9a-f]{32})', meta_bytes, re.M)
    return match.group(1).decode('ascii') if match else None


DEVELOPMENT_SYMBOL = 'OMNI_DEVELOPMENT'
DEVELOPMENT_MENU_PREFIX = 'Window/Omni Development/'
_MENU_ITEM = re.compile(r'\b(?:UnityEditor\.)?MenuItem(?:Attribute)?\s*\(\s*("(?:[^"\\]|\\.)*"|[A-Za-z_][A-Za-z0-9_.]*)')
_CONST_STRING = re.compile(r'\bconst\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*("(?:[^"\\]|\\.)*")')
_DIRECTIVE = re.compile(r'^\s*#\s*(if|elif|else|endif)\b(.*)$')


def development_gate_lines(text):
    """C# の各行が `#if OMNI_DEVELOPMENT`(と、その `#if !OMNI_DEVELOPMENT` の `#else`)の中にあるかを、行ごとに返す。

    `#elif` と、OMNI_DEVELOPMENT を先頭に置かない条件は、囲まれていないものとして扱う(誤って通さない側に倒す)。
    """
    gated, stack = [], []
    for line in text.split('\n'):  # 行番号を text.count('\n') と揃えるため splitlines は使わない
        match = _DIRECTIVE.match(line)
        if match:
            kind, rest = match.group(1), match.group(2).split('//')[0].strip()
            if kind == 'if':
                # OMNI_DEVELOPMENT を `&&` でつなぐ条件だけを囲みとみなす。`||` を含む条件は、他の条件だけで真になり得るので囲みと見ない。
                stack.append([bool(re.fullmatch(DEVELOPMENT_SYMBOL + r'(\s*&&[^|]*)?', rest)),
                              bool(re.fullmatch(r'!\s*' + DEVELOPMENT_SYMBOL, rest))])
            elif kind == 'elif' and stack:
                stack[-1] = [False, False]
            elif kind == 'else' and stack:
                stack[-1] = [stack[-1][1], False]
            elif kind == 'endif' and stack:
                stack.pop()
        gated.append(any(entry[0] for entry in stack))
    return gated


def ungated_development_menus(text):
    """開発メニュー(`Window/Omni Development/...`)を `#if OMNI_DEVELOPMENT` の外で登録している [MenuItem] を (行番号, パス) で返す。

    配布の C# では、開発用のメニューを利用者のメニューへ出さないため、開発プロジェクトが定義する OMNI_DEVELOPMENT の中だけで登録する。
    パスは文字列リテラルか、同じファイルの const string から読む。読めない場合も開発メニューの可能性があるので返す。
    コメント(///を含む)の中の記述は数えない。
    """
    gated = development_gate_lines(text)
    constants = {name: literal[1:-1] for name, literal in _CONST_STRING.findall(text)}
    found = []
    for match in _MENU_ITEM.finditer(text):
        line_start = text.rfind('\n', 0, match.start()) + 1
        if text[line_start:match.start()].lstrip().startswith('//'):
            continue
        argument = match.group(1)
        path = argument[1:-1] if argument.startswith('"') else constants.get(argument.split('.')[-1])
        if path is not None and not path.startswith(DEVELOPMENT_MENU_PREFIX):
            continue
        line = text.count('\n', 0, match.start()) + 1
        if not gated[line - 1]:
            found.append((line, path if path is not None else '<%s: not a literal or a const in the same file>' % argument))
    return found


def sha256_file(path):
    digest = hashlib.sha256()
    with open(path, 'rb') as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()


class Entry:
    """配布するファイルまたはフォルダ1つ。"""

    def __init__(self, source_asset, source_path, is_folder, target, meta_path):
        self.source_asset = source_asset
        self.source_path = source_path
        self.is_folder = is_folder
        self.target = target
        self.meta_path = meta_path
        self.dependency_asset = None


def collect_tree(root, asset_root, mapper, entries, seen):
    """asset_root(Assets/... の相対)の下を、フォルダ・ファイル・.meta の組として集める。"""
    top = os.path.join(root, asset_root)
    if not os.path.isdir(top):
        raise PackagingError('Required folder is missing: %s' % asset_root)
    _add(root, asset_root, True, mapper, entries, seen)
    for current, dirs, files in os.walk(top):
        dirs.sort()
        for name in sorted(dirs):
            rel = os.path.relpath(os.path.join(current, name), root).replace('\\', '/')
            _add(root, rel, True, mapper, entries, seen)
        for name in sorted(files):
            if name.endswith('.meta'):
                continue
            # 保存の途中にUnityが作る一時ファイル(Scene~RF1234abcd.TMP)は含めない。
            if '~RF' in name and name.upper().endswith('.TMP'):
                continue
            rel = os.path.relpath(os.path.join(current, name), root).replace('\\', '/')
            _add(root, rel, False, mapper, entries, seen)


def is_under_hidden_folder(asset):
    """asset 自身かその上のフォルダの名前が ~ で終わるか(Unity はその中を取り込まない)。"""
    return any(part.endswith('~') for part in asset.replace(os.sep, '/').split('/'))


def _add(root, asset, is_folder, mapper, entries, seen):
    if asset in seen:
        return
    seen.add(asset)
    path = os.path.join(root, asset)
    # 名前が ~ で終わるフォルダの中は Unity が取り込まない(.meta を持たない)ので、.meta 無しで収録する。
    if is_under_hidden_folder(asset):
        meta = None
    else:
        meta = path + '.meta'
        if not os.path.isfile(meta):
            raise PackagingError('Missing .meta (open the project in Unity once): %s' % asset)
    entries.append(Entry(asset, path, is_folder, mapper(asset), meta))


def remove_empty_folders(entries):
    """中にファイルが無いフォルダはtarに入らない(.metaだけだと取り込みで警告になる)ので外す。"""
    has_file = set()
    for entry in entries:
        if not entry.is_folder:
            parts = entry.target.split('/')
            for i in range(1, len(parts)):
                has_file.add('/'.join(parts[:i]))
    entries[:] = [e for e in entries if not e.is_folder or e.target in has_file]


class TarGzWriter:
    """再現できる(時刻・所有者を固定した)tar.gz。名前が長すぎるときは失敗する(USTAR)。"""

    def __init__(self, path, epoch=0):
        self._file = open(path, 'wb')
        self._gzip = gzip.GzipFile(filename='', mode='wb', fileobj=self._file, compresslevel=9, mtime=epoch)
        self._tar = tarfile.open(fileobj=self._gzip, mode='w', format=tarfile.USTAR_FORMAT)
        self._epoch = epoch

    def add_bytes(self, name, data):
        info = tarfile.TarInfo(name)
        info.size = len(data)
        info.mtime = self._epoch
        info.mode = 0o644
        info.uid = info.gid = 0
        info.uname = info.gname = ''
        self._tar.addfile(info, io.BytesIO(data))

    def add_file(self, name, path):
        info = tarfile.TarInfo(name)
        info.size = os.path.getsize(path)
        info.mtime = self._epoch
        info.mode = 0o644
        info.uid = info.gid = 0
        info.uname = info.gname = ''
        with open(path, 'rb') as handle:
            self._tar.addfile(info, handle)

    def close(self):
        self._tar.close()
        self._gzip.close()
        self._file.close()


class ZipWriter:
    """再現できるzip(時刻を固定)。"""

    def __init__(self, path):
        self._zip = zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED, compresslevel=9, allowZip64=True)

    @staticmethod
    def _info(name):
        info = zipfile.ZipInfo(name, date_time=(2020, 1, 1, 0, 0, 0))
        info.compress_type = zipfile.ZIP_DEFLATED
        info.external_attr = 0o644 << 16
        return info

    def add_bytes(self, name, data):
        self._zip.writestr(self._info(name), data)

    def add_file(self, name, path):
        info = self._info(name)
        with open(path, 'rb') as source, self._zip.open(info, 'w', force_zip64=True) as target:
            for block in iter(lambda: source.read(1024 * 1024), b''):
                target.write(block)

    def close(self):
        self._zip.close()


def log(message):
    print(message, flush=True)


def fail(message):
    raise PackagingError(message)

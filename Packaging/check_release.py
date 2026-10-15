#!/usr/bin/env python3
"""リリース前の検査と、Actions へ渡す値(GITHUB_OUTPUT)を作る。

  python Packaging/check_release.py --tag v0.1.0

- タグが vMAJOR.MINOR.PATCH[-prerelease] か
- ProjectSettings/ProjectVersion.txt から Unity のバージョン(開発環境。Unity での検査に使う)が取れるか(取れなければ失敗)
- packages.json の minimumUnity(UPM パッケージが対応する最低版)が取れ、開発環境の版より新しくないか
- 正式版(prereleaseなし)なら CHANGELOG.md にそのバージョンの節があるか
- リポジトリに packages.json があり、パッケージ名が有効か
"""
import argparse
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402


def changelog_section(text, version):
    """CHANGELOG.md の「## [version]」の節の本文(次の「## 」まで)。無ければ None。"""
    pattern = re.compile(r'^##\s*\[?v?%s\]?[^\n]*\n(.*?)(?=^##\s|\Z)' % re.escape(version), re.M | re.S)
    match = pattern.search(text)
    return match.group(1).strip() if match else None


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'))
    args = parser.parse_args(argv)
    try:
        root = op.repo_root()
        config = op.load_config(root)
        version = op.version_from_tag(args.tag)
        full, unity, release = op.unity_version(root)
        minimum = op.minimum_unity_version(config)[0]
        # 開発環境より新しい最低版は、開発環境でもCIの Unity での検査でも確かめていない。
        if op.unity_version_key(minimum) > op.unity_version_key(full):
            raise op.PackagingError('packages.json minimumUnity %s is newer than ProjectVersion.txt %s.' % (minimum, full))
        for key in ('core', 'samples'):
            if not op.PACKAGE_NAME.match(config[key]['name']):
                raise op.PackagingError('Invalid package name in packages.json: %s' % config[key]['name'])
        prerelease = '-' in version
        changelog = os.path.join(root, 'CHANGELOG.md')
        section = None
        if os.path.isfile(changelog):
            section = changelog_section(open(changelog, encoding='utf-8').read(), version)
        if section is None and not prerelease:
            raise op.PackagingError('CHANGELOG.md has no "## [%s]" section for this release.' % version)
        print('tag=%s version=%s unity=%s minimumUnity=%s prerelease=%s changelog=%s' % (
            args.tag, version, full, minimum, str(prerelease).lower(), 'yes' if section else 'no'))
        output = os.environ.get('GITHUB_OUTPUT')
        if output:
            with open(output, 'a', encoding='utf-8') as handle:
                handle.write('version=%s\nunity=%s\nprerelease=%s\n' % (version, full, str(prerelease).lower()))
        return 0
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

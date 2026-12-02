#!/usr/bin/env python3
"""GitHub Release の説明文を作る(CHANGELOG の節、配布物の一覧とsha256、導入の手順)。

  python Packaging/release_notes.py --tag v0.1.0 --dist dist --repo AloneCraft/Omni --out notes.md

ダウンロードURLは、リポジトリ・タグ・配布物の名前から規則的に作る(固定値を書かない)。
"""
import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import omni_pkg as op  # noqa: E402
from check_release import changelog_section  # noqa: E402


def asset_url(repo, tag, name):
    return 'https://github.com/%s/releases/download/%s/%s' % (repo, tag, name)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--tag', default=os.environ.get('GITHUB_REF_NAME') or os.environ.get('OMNI_TAG'))
    parser.add_argument('--dist', default='dist')
    parser.add_argument('--repo', default=os.environ.get('GITHUB_REPOSITORY'))
    parser.add_argument('--out', default='release-notes.md')
    parser.add_argument('--unity-validation', default='',
                        help='validate-unity ジョブの結果(success / skipped など)。skipped なら説明に明記する。')
    args = parser.parse_args(argv)
    try:
        root = op.repo_root()
        config = op.load_config(root)
        version = op.version_from_tag(args.tag)
        repo = args.repo or config.get('repository')
        if not repo:
            raise op.PackagingError('The repository (owner/name) is unknown.')
        full_unity, unity, release = op.unity_version(root)
        minimum_unity = op.minimum_unity_version(config)[0]
        with open(os.path.join(args.dist, 'release-manifest.json'), encoding='utf-8') as handle:
            manifest = json.load(handle)
        core, samples, experimental = config['core'], config['samples'], config['experimental']
        changelog = os.path.join(root, 'CHANGELOG.md')
        section = None
        if os.path.isfile(changelog):
            section = changelog_section(open(changelog, encoding='utf-8').read(), version)

        lines = ['# Omni v%s' % version, '']
        lines += ['## Changes', '', section or 'See the commit history for this release.', '']
        lines += ['## Packages', '',
                  '| File | What it is |', '| --- | --- |',
                  '| `Omni-%s.tgz` | **Omni Core** (`%s`). Install this with the Unity Package Manager. |' % (version, core['name']),
                  '| `Omni.Experimental-%s.tgz` | **Omni Experimental** (`%s`). **Not formally supported.** Experimental building blocks and demos that show the logarithmic rendering; APIs may change. Requires Omni Core %s. |'
                  % (version, experimental['name'], version),
                  '| `Omni.Timeline-%s.tgz` | Optional high-precision tracks and clips for Unity Timeline. Requires matching Omni Core. |' % version,
                  '| `Omni-Demos-%s.unitypackage` | Large scenes for an existing project. Install matching Core, Timeline and Experimental plus Cinemachine first. |' % version,
                  '| `Omni.Samples-%s.tgz` | **Omni Samples** (`%s`). Requires Omni Core %s. Import the samples from the Samples tab. |'
                  % (version, samples['name'], version),
                  '| `Omni.Demo-%s.zip` | **Demo project**: a Unity %s project with the EarthToMoon, SolarSystem and CosmicScale demos. |'
                  % (version, full_unity), '']
        lines += ['## Installation', '',
                  '1. Download `Omni-%s.tgz` from the assets below.' % version,
                  '2. In Unity %s or later, open `Window > Package Management > Package Manager`.' % minimum_unity,
                  '3. Click `+` > `Add package from tarball...` and select `Omni-%s.tgz`.' % version,
                  '4. Select Omni and import Quick Start from its Samples tab. For Timeline tracks, add `Omni.Timeline-%s.tgz`.' % version,
                  '5. (Optional, unsupported) Install `Omni.Experimental-%s.tgz` after Omni Core, then import its demos from the Samples tab.' % version,
                  '6. (Optional) Unzip `Omni.Demo-%s.zip` and open the folder with Unity %s.' % (version, full_unity), '',
                  'Unity Package Manager cannot install a tarball from an `https` URL, so download the file first.', '']
        if args.unity_validation == 'skipped':
            lines += ['## Validation', '',
                      '> The Unity validation in CI was **skipped** for this release because the Unity license secrets are not configured. '
                      'The packages were checked structurally in CI (`Packaging/validate_packages.py`) and were installed and compiled in Unity %s '
                      'on the maintainer machine before release.' % full_unity, '']
        elif args.unity_validation == 'success':
            lines += ['## Validation', '',
                      'Installed with the Unity Package Manager, compiled and checked in Unity %s in CI (core, samples and demo project).' % full_unity, '']
        lines += ['## Checksums (SHA-256)', '', '```']
        lines += ['%s  %s' % (item['sha256'], item['name']) for item in manifest['files']]
        lines += ['```', '']
        lines += ['## Direct links', '']
        for item in manifest['files']:
            lines.append('- %s' % asset_url(repo, args.tag if args.tag.startswith('v') else 'v' + version, item['name']))
        lines.append('')
        with open(args.out, 'w', encoding='utf-8', newline='\n') as handle:
            handle.write('\n'.join(lines))
        print('Wrote %s' % args.out)
        return 0
    except op.PackagingError as error:
        print('ERROR: %s' % error, file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

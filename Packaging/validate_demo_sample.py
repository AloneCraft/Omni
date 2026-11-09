"""Validate an optional Demo Sample against the exact Core; does not establish usage rights."""
import argparse
import json
import os
import tarfile

import omni_pkg as op
import validate_packages as vp


def validate(core_path, sample_path, root, config, version):
    report = vp.Report()
    cfg = config.get('demoSample')
    if not isinstance(cfg, dict):
        report.error('demo-sample: configuration is missing')
        return report
    if not os.path.isfile(core_path) or not os.path.isfile(sample_path):
        report.error('demo-sample: Core or Demo Sample archive is missing')
        return report
    if os.path.getsize(sample_path) > config['limits']['tgzMaxBytes']:
        report.error('demo-sample: archive exceeds the UPM size limit')
    try:
        core = vp.read_tar(core_path, report, 'core')
        files = vp.read_tar(sample_path, report, 'demo-sample')
    except (OSError, tarfile.TarError) as error:
        report.error('demo-sample: archive unreadable: %s' % error)
        return report
    if not all(name.startswith('package/') for name in files):
        report.error('demo-sample: entry outside package/')
    core_guids = vp.check_common_files(core, 'package/', config, report, 'core')
    sample_guids = vp.check_common_files(files, 'package/', config, report, 'demo-sample')
    if set(core_guids) & set(sample_guids):
        report.error('demo-sample: GUID shared with Core')
    for name in files:
        if name.startswith('package/Samples~/') and not name.endswith('.meta') and name + '.meta' not in files:
            report.error('demo-sample: imported asset missing .meta: %s' % name)
    assemblies = vp.asmdef_check(core, 'package/', report, 'core')
    vp.asmdef_check(files, 'package/', report, 'demo-sample', assemblies)
    vp.check_development_menus(files, report, 'demo-sample')
    try:
        package = json.loads(files['package/package.json'][1].decode('utf-8-sig'))
        identity = json.loads(files['package/core-identity.json'][1].decode('utf-8-sig'))
        core_package = json.loads(core['package/package.json'][1].decode('utf-8-sig'))
    except (KeyError, ValueError, UnicodeError) as error:
        report.error('demo-sample: package identity invalid: %s' % error)
        return report
    if not isinstance(package, dict) or not isinstance(core_package, dict):
        report.error('demo-sample: package manifests must be objects')
        return report
    if core_package.get('name') != config['core']['name'] or core_package.get('version') != version:
        report.error('demo-sample: Core package name or version differs')
    minimum = op.minimum_unity_version(config)
    if package.get('name') != cfg['name'] or package.get('version') != version or package.get('license') != cfg['license']:
        report.error('demo-sample: name, version or license differs from configuration')
    if package.get('unity') != minimum[1] or package.get('unityRelease') != minimum[2]:
        report.error('demo-sample: minimum Unity version differs')
    versions = op.manifest_versions(root)
    deps = package.get('dependencies', {})
    if deps.get(config['core']['name']) != version:
        report.error('demo-sample: Core dependency version differs')
    for name in cfg['dependencies']:
        if name not in versions or deps.get(name) != versions[name]:
            report.error('demo-sample: dependency version differs or is unavailable: %s' % name)
    if identity != {'name': config['core']['name'], 'version': version, 'sha256': op.sha256_file(core_path)}:
        report.error('demo-sample: Core identity or SHA-256 differs')
    entries = package.get('samples', [])
    if not isinstance(entries, list) or len(entries) != 1 or not isinstance(entries[0], dict) or entries[0].get('path') != 'Samples~/Demo' or not any(
            name.startswith('package/Samples~/Demo/') and not name.endswith('.meta') for name in files):
        report.error('demo-sample: importable sample path is missing or ambiguous')
    for name, source in {'LICENSE.md': cfg['licenseFile'], **cfg['noticeFiles']}.items():
        try:
            if files['package/' + name][1] != op.read_file(os.path.join(root, source)):
                report.error('demo-sample: license or notice differs from its source: %s' % name)
        except (KeyError, OSError):
            report.error('demo-sample: license or notice missing: %s' % name)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--core', required=True)
    parser.add_argument('--sample', required=True)
    parser.add_argument('--version', required=True)
    args = parser.parse_args()
    root = op.repo_root()
    report = validate(args.core, args.sample, root, op.load_config(root), args.version)
    for error in report.errors:
        print('ERROR: ' + error)
    if report.errors:
        return 1
    print('Static Demo Sample validation passed; runtime and redistribution rights remain unverified.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())

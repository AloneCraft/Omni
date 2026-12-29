import contextlib
import functools
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zipfile
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import omni_pkg as op  # noqa: E402
import validate_packages as vp  # noqa: E402

PROJECT = Path(__file__).resolve().parents[2]
ARCHIVES = {
    'core': 'Omni-{}.tgz',
    'timeline': 'Omni.Timeline-{}.tgz',
    'samples': 'Omni.Samples-{}.tgz',
    'experimental': 'Omni.Experimental-{}.tgz',
    'demo': 'Omni.Demo-{}.zip',
    'demo-unitypackage': 'Omni-Demos-{}.unitypackage',
    'demo-samples': 'Omni.DemoSamples-{}.tgz',
}


@functools.lru_cache(maxsize=1)
def developer_cli():
    developer = PROJECT / 'Developer'
    environment = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT='1')
    subprocess.run(['dotnet', 'build', str(developer / 'Omni.Developer.Cli.csproj'),
                    '--configuration', 'Release', '--nologo'], env=environment, check=True, capture_output=True, text=True)
    return developer / 'bin/Release/net10.0/Omni.Developer.Cli.dll'


def run_developer(repo, *arguments):
    repo._write('Developer/Omni.Developer.Cli.csproj', '')
    environment = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT='1')
    environment.pop('GITHUB_OUTPUT', None)
    return subprocess.run(['dotnet', str(developer_cli()), *arguments], cwd=repo.root, env=environment,
                          capture_output=True, encoding='utf-8')


def build_archive(kind, root, config, version, output, epoch, *, core=None, experimental=None, sha256=None):
    args = [arg for option, value in (
        ('--core-tgz', os.path.abspath(core) if core else None),
        ('--experimental-tgz', os.path.abspath(experimental) if experimental else None),
        ('--core-sha256', sha256),
    ) if value for arg in (option, value)]
    result = subprocess.run([
        'dotnet', str(developer_cli()), 'release', 'build', kind, '--root', os.path.abspath(root),
        '--out', os.path.abspath(output), '--version', version, '--epoch', str(epoch), '--config-stdin', *args,
    ], cwd=PROJECT, input=json.dumps(config), capture_output=True, encoding='utf-8')
    if result.returncode:
        raise op.PackagingError(result.stderr.strip())
    return os.path.join(output, ARCHIVES[kind].format(version))


class VersionTests(unittest.TestCase):
    def test_tag_to_version(self):
        self.assertEqual(op.version_from_tag('v0.1.0'), '0.1.0')
        self.assertEqual(op.version_from_tag('refs/tags/v1.2.3-rc.1'), '1.2.3-rc.1')

    def test_bad_tags_fail(self):
        for tag in ('', None, '0.1.0', 'v1', 'v1.2', 'vx.y.z', 'release-1.0.0'):
            with self.assertRaises(op.PackagingError, msg=str(tag)):
                op.version_from_tag(tag)

    def test_unity_version_is_read_from_the_project(self):
        full, unity, release = op.unity_version()
        self.assertRegex(full, r'^\d+\.\d+\.\d+[a-z]\d+$')
        self.assertEqual(unity, '.'.join(full.split('.')[:2]))


class MinimumUnityTests(unittest.TestCase):
    def test_minimum_is_split_into_unity_and_unity_release(self):
        self.assertEqual(op.minimum_unity_version({'minimumUnity': '6000.6.0f1'}), ('6000.6.0f1', '6000.6', '0f1'))

    def test_missing_or_malformed_minimum_fails(self):
        for config in ({}, {'minimumUnity': ''}, {'minimumUnity': None}, {'minimumUnity': 6000.6},
                       {'minimumUnity': '6000.6'}, {'minimumUnity': '6000.6.0'}, {'minimumUnity': ' 6000.6.0f1'},
                       {'minimumUnity': '6000.6.0f1\n'}):
            with self.assertRaises(op.PackagingError, msg=repr(config)):
                op.minimum_unity_version(config)

    def test_project_minimum_is_not_newer_than_the_development_editor(self):
        minimum = op.minimum_unity_version(op.load_config())[0]
        self.assertLessEqual(op.unity_version_key(minimum), op.unity_version_key(op.unity_version()[0]))

    def test_unity_versions_compare_by_number_and_stage(self):
        key = op.unity_version_key
        self.assertLess(key('6000.6.0f1'), key('6000.6.4f1'))
        self.assertLess(key('6000.6.9f1'), key('6000.6.10f1'))
        self.assertLess(key('6000.6.0b3'), key('6000.6.0f1'))
        self.assertLess(key('6000.6.0f1'), key('6000.6.0p1'))
        with self.assertRaises(op.PackagingError):
            key('6000.6.0x1')


class FakeRepository:
    """最小の開発プロジェクト(Core 1ファイル、Samples 1ファイル)。開発環境の版と最低版を別々に決められる。"""

    def __init__(self, folder, project_unity='6000.6.4f1', minimum_unity='6000.6.0f1'):
        self.root = folder
        self.config = op.load_config()
        self.config['core'].update({'roots': ['Runtime'], 'files': [], 'dependencies': [], 'standIns': {},
                                    'requiredFiles': ['Runtime/A.txt']})
        self.config['samples']['items'] = [{'folder': 'QuickStart', 'source': 'Assets/Samples/QuickStart',
                                            'displayName': 'Quick Start', 'description': 'd'}]
        self.config['experimental'].update({
            'roots': ['Nature'], 'dependencies': [], 'requiredFiles': ['Nature/N.txt'],
            'samples': [{'folder': 'Void', 'displayName': 'Void', 'description': 'd',
                         'sources': [{'source': 'Assets/Omni/Experimental/Demos/V', 'folder': 'V'}]}]})
        self.experimental_tgz = None
        self.config['demo']['excludeFolders'] = []
        self.config['demoSample']['excludeFolders'] = []
        if minimum_unity is None:
            self.config.pop('minimumUnity', None)
        else:
            self.config['minimumUnity'] = minimum_unity
        self._write('Packaging/packages.json', json.dumps(self.config))
        self._write('ProjectSettings/ProjectVersion.txt', 'm_EditorVersion: %s\n' % project_unity)
        self._write('Packages/manifest.json', '{"dependencies": {"com.unity.timeline": "6.6.0"}}')
        self._asset('Assets/Omni/Core/Runtime', None, '1')
        self._asset('Assets/Omni/Core/Runtime/A.txt', 'a', '2')
        self._asset('Assets/Omni/Core/Runtime/Observer', None, '9')
        self._asset('Assets/Omni/Core/Runtime/Observer/Prefabs', None, 'ab')
        self._asset('Assets/Omni/Core/Runtime/Observer/Prefabs/RadialObserverRig.prefab', 'rig', 'b')
        self._asset('Assets/Omni/Core/Runtime/Sequencer', None, '7')
        self._asset('Assets/Omni/Core/Runtime/Sequencer/Omni.Sequencer.Runtime.asmdef',
                    '{"name":"Omni.Sequencer.Runtime"}', '8')
        self._asset('Assets/Samples/QuickStart', None, '3')
        self._asset('Assets/Samples/QuickStart/B.txt', 'b', '4')
        self._asset('Assets/Omni/Experimental/Core/Nature', None, 'd')
        self._asset('Assets/Omni/Experimental/Core/Nature/N.txt', 'n', 'e')
        self._asset('Assets/Omni/Experimental/Core/Nature/N.asmdef', '{"name":"Test.Experimental"}', 'c')
        self._asset('Assets/Omni/Experimental/Demos/V', None, 'f')
        self._asset('Assets/Omni/Experimental/Demos/V/V.txt', 'v', '0')

    def _write(self, relative, text):
        path = os.path.join(self.root, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, 'w', encoding='utf-8', newline='\n') as handle:
            handle.write(text)

    def _asset(self, relative, text, guid_digit):
        if text is None:
            os.makedirs(os.path.join(self.root, relative), exist_ok=True)
        else:
            self._write(relative, text)
        meta = 'fileFormatVersion: 2\nguid: %s\n' % (guid_digit * 32)[:32]
        self._write(relative + '.meta', meta + ('folderAsset: yes\n' if text is None else ''))

    def build(self, out_dir, config=None):
        config = config or self.config
        os.makedirs(out_dir, exist_ok=True)
        with contextlib.redirect_stdout(io.StringIO()):
            core = build_archive('core', self.root, config, '0.1.0', out_dir, 0)
            build_archive('timeline', self.root, config, '0.1.0', out_dir, 0)
            samples = build_archive('samples', self.root, config, '0.1.0', out_dir, 0)
            self.experimental_tgz = build_archive('experimental', self.root, config, '0.1.0', out_dir, 0)
        return core, samples

    def patch_root(self):
        return mock.patch.object(op, 'repo_root', return_value=self.root)


def package_json_of(tgz):
    with tarfile.open(tgz, 'r:gz') as archive:
        return json.loads(archive.extractfile('package/package.json').read().decode('utf-8'))


@contextlib.contextmanager
def quiet():
    with mock.patch.dict(os.environ), contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
        os.environ.pop('GITHUB_OUTPUT', None)
        yield


class MinimumUnityBuildTests(unittest.TestCase):
    def setUp(self):
        self._folder = tempfile.TemporaryDirectory()
        self.folder = self._folder.name
        self.out = os.path.join(self.folder, 'dist')

    def tearDown(self):
        self._folder.cleanup()

    def test_core_archive_declares_cloth_required_by_skinned_presentation(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'))
        repo.config['core']['dependencies'] = op.load_config()['core']['dependencies']
        versions = op.manifest_versions(op.repo_root())
        repo._write('Packages/manifest.json', json.dumps({'dependencies': versions}))
        os.makedirs(self.out)
        with contextlib.redirect_stdout(io.StringIO()):
            archive = build_archive('core', repo.root, repo.config, '0.1.0', self.out, 0)
        self.assertEqual(package_json_of(archive)['dependencies'].get('com.unity.modules.cloth'), '1.0.0')

    def test_packages_keep_the_minimum_when_the_development_editor_is_newer(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), project_unity='6000.6.4f1', minimum_unity='6000.6.0f1')
        for tgz in repo.build(self.out):
            package = package_json_of(tgz)
            self.assertEqual((package['unity'], package['unityRelease']), ('6000.6', '0f1'), tgz)

    def test_build_stops_without_a_minimum(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), minimum_unity=None)
        os.makedirs(self.out)
        for kind in ('core', 'samples', 'experimental'):
            with self.assertRaises(op.PackagingError):
                build_archive(kind, repo.root, repo.config, '0.1.0', self.out, 0)
        self.assertEqual(os.listdir(self.out), [])

    def test_validator_compares_package_json_with_the_minimum(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), project_unity='6000.6.4f1', minimum_unity='6000.6.0f1')
        repo.build(self.out)
        zipfile.ZipFile(os.path.join(self.out, 'Omni.Demo-0.1.0.zip'), 'w').close()
        with repo.patch_root():
            matching = [e for e in vp.validate(self.out, 'v0.1.0').errors if 'minimumUnity' in e]
            # 以前の書き出し(開発環境の版を最低版にした package.json)を、packages.json の値と食い違いとして見つける。
            stale = dict(repo.config, minimumUnity='6000.6.4f1')
            repo.build(self.out, stale)
            mismatched = [e for e in vp.validate(self.out, 'v0.1.0').errors if 'minimumUnity' in e]
        self.assertEqual(matching, [])
        self.assertEqual(sorted(e.split(':')[0] for e in mismatched), ['core', 'experimental', 'samples', 'timeline'])
        self.assertTrue(all('unityRelease' in e and "'4f1'" in e for e in mismatched), mismatched)

    def test_validator_stops_without_a_minimum(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), minimum_unity=None)
        with repo.patch_root(), self.assertRaises(op.PackagingError):
            vp.validate(self.out, 'v0.1.0')

    def test_check_release_requires_a_minimum_not_newer_than_the_development_editor(self):
        cases = (('6000.6.0f1', 0), ('6000.6.4f1', 0), ('6000.6.5f1', 1), (None, 1), ('6000.6', 1))
        for index, (minimum, expected) in enumerate(cases):
            repo = FakeRepository(os.path.join(self.folder, 'repo%d' % index), project_unity='6000.6.4f1',
                                  minimum_unity=minimum)
            result = run_developer(repo, 'release', 'check', '--tag', 'v0.1.0-test')
            self.assertEqual(result.returncode, expected, (minimum, result.stderr))

    def test_release_notes_name_the_minimum_for_install_and_the_development_editor_for_the_demo(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), project_unity='6000.6.4f1', minimum_unity='6000.6.0f1')
        os.makedirs(self.out)
        with open(os.path.join(self.out, 'release-manifest.json'), 'w', encoding='utf-8') as handle:
            json.dump({'files': []}, handle)
        notes_path = os.path.join(self.folder, 'notes.md')
        result = run_developer(repo, 'release', 'notes', '--tag', 'v0.1.0', '--dist', self.out, '--repo', 'o/r', '--out', notes_path)
        self.assertEqual(result.returncode, 0, result.stderr)
        with open(notes_path, encoding='utf-8') as handle:
            notes = handle.read()
        self.assertIn('In Unity 6000.6.0f1 or later', notes)
        self.assertIn('open the folder with Unity 6000.6.4f1', notes)


class InstallableDemoSampleTests(unittest.TestCase):
    def setUp(self):
        self._folder = tempfile.TemporaryDirectory()
        self.addCleanup(self._folder.cleanup)
        self.repo = FakeRepository(os.path.join(self._folder.name, 'repo'))
        self.repo._write('Packages/manifest.json', '{"dependencies":{"com.unity.test-framework":"1.8.0","com.unity.timeline":"6.6.0"}}')
        self.repo._write('Packaging/sample-license.md', 'Non-commercial sample license')
        self.repo._write('Packaging/sample-notice.txt', 'Third-party notices')
        self.repo._asset('Assets/Omni/Demos', None, '5')
        self.repo._asset('Assets/Omni/Demos/Scene.unity',
                         'Assets/Omni/Demos/Scene.unity\nAssets/Omni/Experimental/Core/Nature/N.txt\n', '6')
        self.repo.config['demoSample'] = {
            'name': 'com.alonecraft.omni.demo-samples', 'displayName': 'Omni Demo Samples',
            'description': 'Separate demo sample', 'keywords': ['samples'],
            'sampleName': 'Omni Demo', 'source': 'Assets/Omni/Demos',
            'dependencies': ['com.unity.test-framework'], 'license': 'LicenseRef-Omni-Demo-NonCommercial',
            'licenseFile': 'Packaging/sample-license.md',
            'noticeFiles': {'Third-Party Notices.txt': 'Packaging/sample-notice.txt'},
        }
        self.out = os.path.join(self._folder.name, 'dist')
        os.makedirs(self.out)
        self.core, _ = self.repo.build(os.path.join(self._folder.name, 'accepted-core'))
        self.core_sha = op.sha256_file(self.core)

    def build_sample(self, expected=None):
        return build_archive('demo-samples', self.repo.root, self.repo.config, '0.1.0', self.out, 0,
                             core=self.core, sha256=expected or self.core_sha)

    def test_real_sample_dependencies_reach_package_manifest(self):
        self.repo.config['demoSample']['dependencies'] = op.load_config()['demoSample']['dependencies']
        versions = op.manifest_versions(op.repo_root())
        self.repo._write('Packages/manifest.json', json.dumps({'dependencies': versions}))
        with quiet():
            path = self.build_sample()
        manifest = package_json_of(path)
        self.assertEqual(manifest['dependencies'].get('com.unity.modules.unitywebrequest'), '1.0.0')
        self.assertEqual(manifest['dependencies'].get('com.alonecraft.omni'), '0.1.0')

    def test_sample_validation_checks_exact_core_and_notices(self):
        with quiet():
            path = self.build_sample()
        self.repo._write('Packaging/packages.json', json.dumps(self.repo.config))
        def check(core, exit_code):
            result = run_developer(self.repo, 'release', 'validate-demo-sample', '--core', core,
                                   '--sample', path, '--version', '0.1.0')
            self.assertEqual(result.returncode, exit_code, result.stdout + result.stderr)
            return [line.removeprefix('ERROR: ') for line in result.stdout.splitlines() if line.startswith('ERROR: ')]

        self.assertEqual(check(self.core, 0), [])
        self.repo._write('Assets/Omni/Core/Runtime/A.txt', 'changed core')
        changed_core, _ = self.repo.build(os.path.join(self._folder.name, 'changed-core'))
        self.assertEqual(check(changed_core, 1), ['demo-sample: Core identity or SHA-256 differs'])
        self.repo._write('Packaging/sample-notice.txt', 'changed notice')
        self.assertEqual(check(self.core, 1), ['demo-sample: license or notice differs from its source: Third-Party Notices.txt'])

    def test_separate_package_uses_installed_core_and_preserves_sample_assets(self):
        with quiet():
            path = self.build_sample()
        with tarfile.open(path, 'r:gz') as archive:
            names = set(archive.getnames())
            manifest = json.load(archive.extractfile('package/package.json'))
            self.assertEqual(manifest['dependencies']['com.alonecraft.omni'], '0.1.0')
            self.assertEqual(manifest['dependencies']['com.unity.test-framework'], '1.8.0')
            self.assertEqual(manifest['samples'][0]['path'], 'Samples~/Demo')
            identity = json.load(archive.extractfile('package/core-identity.json'))
            self.assertEqual(identity['sha256'], self.core_sha)
            self.assertEqual(manifest['dependencies']['com.alonecraft.omni.experimental'], '0.1.0')
            self.assertFalse([n for n in names if '/Dependencies/' in n])
            self.assertNotIn('package/Runtime/A.txt', names)
            text = archive.extractfile('package/Samples~/Demo/Demos/Scene.unity').read().decode('utf-8')
            self.assertIn('Assets/Samples/Omni Demo Samples/0.1.0/Omni Demo/Demos/Scene.unity', text)
            self.assertIn('Packages/com.alonecraft.omni.experimental/Nature/N.txt', text)
            self.assertIn(b'Non-commercial', archive.extractfile('package/LICENSE.md').read())

    def test_explicit_development_source_is_not_packaged(self):
        probe = 'Assets/Omni/Demos/PrivateProbe.cs'
        self.repo._asset(probe, '// G:\\private local diagnostic', '9')
        self.repo.config['demoSample']['excludeAssets'] = [probe]
        with quiet():
            path = self.build_sample()
        with tarfile.open(path, 'r:gz') as archive:
            names = set(archive.getnames())
            self.assertNotIn('package/Samples~/Demo/Demos/PrivateProbe.cs', names)
            self.assertNotIn('package/Samples~/Demo/Demos/PrivateProbe.cs.meta', names)
            self.assertIn('package/Samples~/Demo/Demos/Scene.unity', names)

    def test_unknown_or_unsafe_exclusion_refuses_to_create_archive(self):
        for value in ('Assets/Omni/Demos/Missing.cs', 'Assets/Omni/Demos/../Core/A.cs',
                      'Assets/Omni/Demos/Scene.unity'):
            with self.subTest(value=value):
                self.repo.config['demoSample']['excludeAssets'] = [value]
                with self.assertRaises(op.PackagingError):
                    self.build_sample()
                self.assertEqual(os.listdir(self.out), [])

    def test_support_readme_rewrite_preserves_document_and_removes_local_path(self):
        asset = 'Assets/Omni/Demos/README.md'
        self.repo._asset(asset, 'Source: G:\\private\\repo. Experimental API.', 'a')
        self.repo.config['demoSample']['documentRewrites'] = [
            {'asset': asset, 'old': 'G:\\private\\repo', 'new': 'the upstream repository'}]
        with quiet():
            path = self.build_sample()
        with tarfile.open(path, 'r:gz') as archive:
            body = archive.extractfile('package/Samples~/Demo/Demos/README.md').read().decode('utf-8')
            self.assertEqual(body, 'Source: the upstream repository. Experimental API.')

    def test_stale_or_non_readme_rewrite_is_rejected(self):
        asset = 'Assets/Omni/Demos/README.md'
        self.repo._asset(asset, 'Source: local', 'a')
        for item in ({'asset': asset, 'old': 'missing', 'new': 'safe'},
                     {'asset': 'Assets/Omni/Demos/Scene.unity', 'old': 'Assets', 'new': 'other'}):
            with self.subTest(item=item):
                self.repo.config['demoSample']['documentRewrites'] = [item]
                with self.assertRaises(op.PackagingError):
                    self.build_sample()
                self.assertEqual(os.listdir(self.out), [])

    def test_missing_sample_license_refuses_to_create_archive(self):
        self.repo.config['demoSample']['licenseFile'] = 'Packaging/missing.md'
        with self.assertRaises(op.PackagingError):
            self.build_sample()
        self.assertEqual(os.listdir(self.out), [])

    def test_wrong_core_hash_refuses_to_create_archive(self):
        with self.assertRaises(op.PackagingError):
            self.build_sample(expected='0' * 64)
        self.assertEqual(os.listdir(self.out), [])

    def test_different_core_version_refuses_to_create_archive(self):
        with self.assertRaises(op.PackagingError):
            build_archive('demo-samples', self.repo.root, self.repo.config, '0.2.0', self.out, 0,
                          core=self.core, sha256=self.core_sha)
        self.assertEqual(os.listdir(self.out), [])

    def test_invalid_asset_does_not_leave_partial_archive(self):
        self.repo._write('Assets/Omni/Demos/Scene.unity',
                         'version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 3\n')
        with self.assertRaises(op.PackagingError):
            self.build_sample()
        self.assertEqual(os.listdir(self.out), [])

    def test_existing_archive_is_never_overwritten(self):
        path = os.path.join(self.out, 'Omni.DemoSamples-0.1.0.tgz')
        with open(path, 'wb') as handle:
            handle.write(b'previous')
        with self.assertRaises(op.PackagingError):
            self.build_sample()
        with open(path, 'rb') as handle:
            self.assertEqual(handle.read(), b'previous')


class DemoLicenseTests(unittest.TestCase):
    """小さな偽プロジェクトで、NC デモと商用 Core のライセンス境界を検証する。"""

    def setUp(self):
        self._folder = tempfile.TemporaryDirectory()
        self.addCleanup(self._folder.cleanup)
        self.repo = FakeRepository(os.path.join(self._folder.name, 'repo'))
        self.repo.config['demo']['dependencies'] = []
        self.repo._write('Packaging/packages.json', json.dumps(self.repo.config))
        self.out = os.path.join(self._folder.name, 'dist')
        self.original_root = op.repo_root()
        sources = ['LICENSE.md', self.repo.config['demo']['licenseFile']]
        sources += list(self.repo.config['demo']['noticeFiles'].values())
        for relative in sources:
            with open(os.path.join(self.original_root, relative), encoding='utf-8') as handle:
                self.repo._write(relative, handle.read())
        self.repo._asset('Assets/Omni/Core/Runtime/A.asmdef', '{"name":"Test.Core"}', 'a')
        self.repo._asset('Assets/Omni/Demos', None, '5')
        for index in range(3):
            self.repo._asset('Assets/Omni/Demos/Scene%d.unity' % index, '%YAML 1.1\n', str(index + 6))
        template = self.repo.config['demo']['projectTemplate']
        pipeline_guid = '0123456789abcdef0123456789abcdef'
        self.repo._write(f'{template}/ProjectSettings/GraphicsSettings.asset',
                         '  m_CustomRenderPipeline: {fileID: 11400000, guid: %s, type: 2}\n' % pipeline_guid)
        self.repo._write(f'{template}/ProjectSettings/QualitySettings.asset',
                         '  customRenderPipeline: {fileID: 11400000, guid: %s, type: 2}\n' % pipeline_guid)
        self.repo._write(f'{template}/Assets/Settings/DemoURP.asset', '%YAML 1.1\n')
        self.repo._write(f'{template}/Assets/Settings/DemoURP.asset.meta', 'guid: %s\n' % pipeline_guid)
        self.moon_packs = Path(self.repo.root) / 'Assets/StreamingAssets/MoonPacks'
        self.moon_packs.mkdir(parents=True)
        for layer in ('height', 'albedo'):
            for face in range(6):
                header = bytearray(128)
                header[:4] = b'OTPK'
                header[16] = face
                (self.moon_packs / f'moon-{layer}-f{face}.otp').write_bytes(header + b'fixture')

    def build(self):
        core, _ = self.repo.build(self.out)
        with contextlib.redirect_stdout(io.StringIO()):
            build_archive('demo-unitypackage', self.repo.root, self.repo.config, '0.1.0', self.out, 0)
            return build_archive('demo', self.repo.root, self.repo.config, '0.1.0', self.out, 0,
                                 core=core, experimental=self.repo.experimental_tgz)

    def test_large_samples_import_paths_preserve_scene_guid_and_ship_license(self):
        os.makedirs(self.out, exist_ok=True)
        path = build_archive('demo-unitypackage', self.repo.root, self.repo.config, '0.1.0', self.out, 0)
        with tarfile.open(path) as archive:
            scene = '6' * 32
            self.assertEqual(archive.extractfile(scene + '/pathname').read(),
                             b'Assets/Samples/Omni/0.1.0/Demos/Scene0.unity')
            self.assertIn(scene.encode(), archive.extractfile(scene + '/asset.meta').read())
            self.assertIn(b'%YAML', archive.extractfile(scene + '/asset').read())
            names = [archive.extractfile(name).read() for name in archive.getnames() if name.endswith('/pathname')]
            self.assertIn(b'Assets/Samples/Omni/0.1.0/Demos/LICENSE.md', names)

    def test_demo_manifest_declares_module_required_by_solar_content(self):
        self.repo.config['demo']['dependencies'] = op.load_config()['demo']['dependencies']
        versions = op.manifest_versions(op.repo_root())
        self.repo._write('Packages/manifest.json', json.dumps({'dependencies': versions}))
        path = self.build()
        with zipfile.ZipFile(path) as archive:
            manifest = json.loads(archive.read('Omni.Demo-0.1.0/Packages/manifest.json'))
        self.assertEqual(manifest['dependencies'].get('com.unity.modules.unitywebrequest'), '1.0.0')

    def test_demo_validation_rejects_duplicate_assemblies_without_hiding_references(self):
        self.repo._asset('Assets/Omni/Demos/One.asmdef',
                         '{"name":"Demo.Shared","references":["Missing.Assembly"]}', 'b')
        self.repo._asset('Assets/Omni/Demos/Two.asmdef',
                         '{"name":"Demo.Shared","references":[]}', 'c')
        self.build()
        with self.repo.patch_root(), quiet():
            report = vp.validate(self.out, 'v0.1.0')
        self.assertTrue(any('duplicate assembly Demo.Shared' in e for e in report.errors), report.errors)
        self.assertTrue(any('Missing.Assembly' in e for e in report.errors), report.errors)

    def test_failed_demo_build_keeps_existing_archive(self):
        path = self.build()
        with open(path, 'rb') as handle:
            original = handle.read()
        original_outputs = sorted(os.listdir(self.out))
        self.repo._write('Assets/Omni/Demos/Scene0.unity', 'version https://git-lfs.github.com/spec/v1\n')
        with self.assertRaisesRegex(op.PackagingError, 'Git LFS pointer'):
            build_archive('demo', self.repo.root, self.repo.config, '0.1.0', self.out, 0,
                          core=os.path.join(self.out, 'Omni-0.1.0.tgz'), experimental=self.repo.experimental_tgz)
        with open(path, 'rb') as handle:
            self.assertEqual(handle.read(), original)
        self.assertEqual(sorted(os.listdir(self.out)), original_outputs)

    def test_demo_zip_includes_the_moon_packs_and_rejects_a_missing_face(self):
        archive_path = self.build()
        with zipfile.ZipFile(archive_path) as archive:
            for pack in self.moon_packs.glob('*.otp'):
                entry = 'Omni.Demo-0.1.0/Assets/StreamingAssets/MoonPacks/' + pack.name
                self.assertEqual(archive.read(entry), pack.read_bytes())
        missing = self.moon_packs / 'moon-height-f3.otp'
        missing.unlink()
        with self.assertRaisesRegex(op.PackagingError, 'Moon pack is missing: .*moon-height-f3'):
            build_archive('demo', self.repo.root, self.repo.config, '0.1.0', self.out, 0,
                          core=os.path.join(self.out, 'Omni-0.1.0.tgz'), experimental=self.repo.experimental_tgz)

    def test_archive_has_nc_demo_license_and_original_core_license_and_credits(self):
        path = self.build()
        prefix = 'Omni.Demo-0.1.0/'
        with zipfile.ZipFile(path) as archive:
            self.assertIn(b'Non-Commercial', archive.read(prefix + 'LICENSE.md'))
            with open(os.path.join(self.repo.root, 'LICENSE.md'), 'rb') as handle:
                self.assertEqual(archive.read(prefix + 'CORE-LICENSE.md'), handle.read())
            for name in ('LICENSE.md', 'Third-Party Notices.md', 'Third-Party Notices.txt', 'README.md'):
                text = archive.read(prefix + name).decode('utf-8')
                self.assertIn('OMEGA', text, name)
                self.assertIn('https://creativecommons.org/licenses/by-nc/3.0/igo/', text, name)
                self.assertIn('https://www.cosmos.esa.int/web/esdc/terms-and-conditions', text, name)
        for name in ('Omni-0.1.0.tgz', 'Omni.Samples-0.1.0.tgz'):
            self.assertEqual(package_json_of(os.path.join(self.out, name))['license'], self.repo.config['license'])
        with self.repo.patch_root():
            self.assertEqual(vp.validate(self.out, 'v0.1.0').errors, [])

    def test_missing_source_license_or_notice_stops_before_creating_zip(self):
        core, _ = self.repo.build(self.out)
        for relative in [self.repo.config['demo']['licenseFile'], *self.repo.config['demo']['noticeFiles'].values()]:
            source = os.path.join(self.repo.root, relative)
            with open(source, 'rb') as handle:
                data = handle.read()
            os.remove(source)
            try:
                with self.assertRaises(op.PackagingError):
                    build_archive('demo', self.repo.root, self.repo.config, '0.1.0', self.out, 0,
                                  core=core, experimental=self.repo.experimental_tgz)
                self.assertFalse(os.path.exists(os.path.join(self.out, 'Omni.Demo-0.1.0.zip')))
            finally:
                with open(source, 'wb') as handle:
                    handle.write(data)

    def test_core_license_cannot_be_used_as_the_demo_license(self):
        self.repo.config['demo']['licenseFile'] = 'LICENSE.md'
        with self.assertRaises(op.PackagingError):
            self.build()

    def test_missing_nc_declaration_is_rejected(self):
        self.repo.config['demo'].pop('license')
        with self.assertRaises(op.PackagingError):
            self.build()

    def test_validator_rejects_missing_or_stale_legal_documents(self):
        path = self.build()
        prefix = 'Omni.Demo-0.1.0/'
        with zipfile.ZipFile(path) as archive:
            original = {name: archive.read(name) for name in archive.namelist()}
        for name in ('LICENSE.md', 'CORE-LICENSE.md', 'Third-Party Notices.md', 'Third-Party Notices.txt'):
            for replacement in (None, b'stale notice'):
                with self.subTest(name=name, replacement=replacement):
                    buffer = io.BytesIO()
                    with zipfile.ZipFile(buffer, 'w') as archive:
                        for key, data in original.items():
                            if key == prefix + name:
                                if replacement is None:
                                    continue
                                data = replacement
                            archive.writestr(key, data)
                    buffer.seek(0)
                    report = vp.Report()
                    with zipfile.ZipFile(buffer) as archive:
                        vp.validate_demo_licenses(archive, prefix, self.repo.root, self.repo.config, report)
                    self.assertTrue(any(name in error for error in report.errors), report.errors)


class ChangelogTests(unittest.TestCase):
    TEXT = '# Changelog\n\n## [0.2.0]\n\n- b\n\n## [0.1.0]\n\n- a\n- c\n'

    def test_section(self):
        with tempfile.TemporaryDirectory() as folder:
            repo = FakeRepository(folder)
            repo._write('CHANGELOG.md', self.TEXT)
            repo._write('dist/release-manifest.json', json.dumps({'files': [{'name': 'Omni.tgz', 'sha256': 'a' * 64}]}))
            for version, expected in [('0.1.0', '- a\n- c'), ('0.2.0', '- b'), ('0.3.0', 'See the commit history for this release.')]:
                result = run_developer(repo, 'release', 'notes', '--tag', 'v' + version, '--repo', 'o/r')
                self.assertEqual(result.returncode, 0, result.stderr)
                notes = (Path(folder) / 'release-notes.md').read_text(encoding='utf-8')
                self.assertIn('## Changes\n\n' + expected + '\n\n## Packages', notes)
                self.assertIn(f'https://github.com/o/r/releases/download/v{version}/Omni.tgz', notes)


class ValidatorTests(unittest.TestCase):
    CONFIG = op.load_config()

    def test_signed_core_attestation_does_not_require_a_unity_meta(self):
        report = vp.Report()
        files = {
            'package/.attestation.p7m': (3, b'sig'),
            'package/Runtime/.attestation.p7m': (3, b'sig'),
        }
        vp.check_common_files(files, 'package/', self.CONFIG, report, 'core')
        self.assertEqual(report.errors, [
            'core: missing .meta for package/Runtime/.attestation.p7m',
        ])

    def test_duplicate_assembly_names_cannot_hide_missing_references(self):
        report = vp.Report()
        files = {
            'package/one/A.asmdef': (0, b'{"name":"Shared", "references":["Missing.Assembly"]}'),
            'package/two/B.asmdef': (0, b'{"name":"Shared", "references":[]}'),
        }
        vp.asmdef_check(files, 'package/', report, 'demo')
        self.assertTrue(any('duplicate assembly' in e and 'Shared' in e for e in report.errors), report.errors)
        self.assertTrue(any('Missing.Assembly' in e for e in report.errors), report.errors)

    def test_assembly_with_missing_name_is_invalid(self):
        report = vp.Report()
        files = {'package/Bad.asmdef': (0, b'{"references":[]}')}
        vp.asmdef_check(files, 'package/', report, 'demo')
        self.assertTrue(any('assembly name' in e for e in report.errors), report.errors)

    def test_version_mismatch_is_reported(self):
        report = vp.Report()
        data = b'{"name": "com.alonecraft.omni", "version": "0.1.1", "unity": "6000.6", "unityRelease": "0f1"}'
        vp.validate_package_json(data, 'com.alonecraft.omni', '0.1.0', self.CONFIG, report, 'core')
        self.assertTrue(any('version' in e for e in report.errors))

    def test_author_must_be_the_publisher_name(self):
        publisher = self.CONFIG['publisherName']
        for author, accepted in (({'name': publisher}, True), ({'name': 'x'}, False), (publisher, False), (None, False),
                                 ({'name': publisher, 'email': 'x@example.com'}, False)):
            report = vp.Report()
            package = {'name': 'com.alonecraft.omni', 'version': '0.1.0'}
            if author is not None:
                package['author'] = author
            vp.validate_package_json(json.dumps(package).encode('utf-8'), 'com.alonecraft.omni', '0.1.0', self.CONFIG, report, 'core')
            self.assertEqual(accepted, not any('author' in e for e in report.errors), author)

    def test_forbidden_paths_lfs_pointers_and_missing_meta(self):
        report = vp.Report()
        pointer = b'version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 3\n'
        files = {
            'package/Library/x.dll': (1, b'x'),
            'package/Runtime/a.png': (len(pointer), pointer),
            'package/Runtime/a.png.meta': (40, b'fileFormatVersion: 2\nguid: ' + b'a' * 32 + b'\n'),
            'package/Runtime/b.cs': (3, b'int'),
        }
        vp.check_common_files(files, 'package/', self.CONFIG, report, 'core')
        text = '\n'.join(report.errors)
        self.assertIn('forbidden path', text)
        self.assertIn('LFS pointer', text)
        self.assertIn('missing .meta for package/Runtime/b.cs', text)

    def test_duplicate_guids_are_reported(self):
        report = vp.Report()
        meta = b'fileFormatVersion: 2\nguid: ' + b'b' * 32 + b'\n'
        files = {'package/a.meta': (1, meta), 'package/b.meta': (1, meta)}
        vp.check_common_files(files, 'package/', self.CONFIG, report, 'core', check_meta=False)
        self.assertTrue(any('duplicate guid' in e for e in report.errors))

    def test_nested_tilde_folders_do_not_require_meta_but_normal_assets_do(self):
        report = vp.Report()
        files = {
            'package/Editor/Manager/Grass/Data~/source-profiles.json': (2, b'{}'),
            'package/Editor/Manager/Grass/Data~/nested/asset.json': (2, b'{}'),
            'package/Samples~/Example/scene.unity': (1, b'x'),
            'package/Editor/Data~backup/asset.json': (2, b'{}'),
            'package/Runtime/asset~': (1, b'x'),
        }
        vp.check_common_files(files, 'package/', self.CONFIG, report, 'core')
        missing = [error for error in report.errors if 'missing .meta' in error]
        self.assertEqual(set(missing), {
            'core: missing .meta for package/Editor/Data~backup/asset.json',
            'core: missing .meta for package/Runtime/asset~',
        })

    def test_personal_names_are_reported(self):
        report = vp.Report()
        files = {'package/Runtime/a.cs': (9, b'// D:/Unity/x'), 'package/Runtime/a.cs.meta': (40, b'guid: ' + b'c' * 32 + b'\n')}
        vp.check_common_files(files, 'package/', self.CONFIG, report, 'core')
        self.assertTrue(any('personal name or user folder' in e for e in report.errors))

    def test_unknown_asmdef_reference_is_reported(self):
        report = vp.Report()
        files = {'package/A.asmdef': (1, b'{"name": "A", "references": ["Missing.Assembly", "Unity.Mathematics"]}')}
        vp.asmdef_check(files, 'package/', report, 'core')
        self.assertTrue(any('Missing.Assembly' in e for e in report.errors))
        self.assertFalse(any('Unity.Mathematics' in e for e in report.errors))


class DevelopmentMenuGateTests(unittest.TestCase):
    """開発メニュー(Window/Omni Development/)は OMNI_DEVELOPMENT の中だけで登録する(利用者のメニューへ出さない)。"""

    MENU = '[MenuItem("Window/Omni Development/Verification/Build X")]'

    def found(self, source):
        return op.ungated_development_menus(source)

    def test_ungated_menu_is_reported_with_its_line(self):
        self.assertEqual(self.found('class A {\n    ' + self.MENU + '\n    static void B() {}\n}\n'),
                         [(2, 'Window/Omni Development/Verification/Build X')])

    def test_menu_inside_the_symbol_is_accepted(self):
        for condition in ('OMNI_DEVELOPMENT', 'OMNI_DEVELOPMENT && UNITY_EDITOR'):
            self.assertEqual(self.found('#if %s\n%s\n#endif\n' % (condition, self.MENU)), [], condition)

    def test_nested_conditions_keep_the_outer_gate(self):
        source = '#if OMNI_DEVELOPMENT\n#if UNITY_EDITOR\nint a;\n#endif\n%s\n#endif\n%s\n' % (self.MENU, self.MENU)
        self.assertEqual([line for line, _ in self.found(source)], [7])

    def test_other_branches_are_not_gated(self):
        self.assertEqual(len(self.found('#if OMNI_DEVELOPMENT\n#else\n%s\n#endif\n' % self.MENU)), 1)
        self.assertEqual(len(self.found('#if OMNI_DEVELOPMENT\n#elif FOO\n%s\n#endif\n' % self.MENU)), 1)
        self.assertEqual(len(self.found('#if !OMNI_DEVELOPMENT\n%s\n#endif\n' % self.MENU)), 1)
        self.assertEqual(len(self.found('#if FOO\n%s\n#endif\n' % self.MENU)), 1)
        self.assertEqual(self.found('#if !OMNI_DEVELOPMENT\n#else\n%s\n#endif\n' % self.MENU), [])

    def test_const_path_is_resolved(self):
        source = 'const string P = "Window/Omni Development/X/Y";\n%s\n[MenuItem(P, true)]\n'
        self.assertEqual([line for line, _ in self.found(source % '[MenuItem(P)]')], [2, 3])
        gated = 'const string P = "Window/Omni Development/X/Y";\n#if OMNI_DEVELOPMENT\n[MenuItem(P)]\n[MenuItem(P, true)]\n#endif\n'
        self.assertEqual(self.found(gated), [])

    def test_unknown_path_is_reported_but_user_menus_are_not(self):
        self.assertEqual(len(self.found('[MenuItem(Paths.Menu)]\n')), 1)
        self.assertEqual(self.found('[MenuItem("GameObject/Omni/Radial Observer Camera", false, 100)]\n'), [])
        self.assertEqual(self.found('const string P = "GameObject/Omni/X";\n[MenuItem(P)]\n'), [])

    def test_comments_are_ignored(self):
        self.assertEqual(self.found('    // ' + self.MENU + '\n    /// <c>' + self.MENU + '</c>\n'), [])

    def test_conditions_with_or_are_not_a_gate(self):
        # `||` を含む条件は、OMNI_DEVELOPMENT が無くても真になり得るので、囲みとみなさない（配布の検査を通さない側へ倒す）。
        for condition in ('OMNI_DEVELOPMENT || DEBUG', 'OMNI_DEVELOPMENT && UNITY_EDITOR || DEBUG'):
            self.assertEqual(len(self.found('#if %s\n%s\n#endif\n' % (condition, self.MENU))), 1, condition)

    def test_attribute_forms_are_found(self):
        # 属性のリストの中や、Attribute つきの名前でも見逃さない。
        for attribute in ('[Foo, MenuItem("Window/Omni Development/X")]',
                          '[MenuItemAttribute("Window/Omni Development/X")]',
                          '[UnityEditor.MenuItem("Window/Omni Development/X")]'):
            self.assertEqual(len(self.found(attribute + '\nstatic void A() {}\n')), 1, attribute)

    def test_validator_reports_an_ungated_menu_in_a_package(self):
        report = vp.Report()
        files = {'package/Editor/A.cs': (1, ('class A {\n' + self.MENU + '\n}\n').encode('utf-8')),
                 'package/Editor/B.cs': (1, ('#if OMNI_DEVELOPMENT\n' + self.MENU + '\n#endif\n').encode('utf-8'))}
        vp.check_development_menus(files, report, 'core')
        self.assertEqual(len(report.errors), 1)
        self.assertIn('package/Editor/A.cs:2', report.errors[0])

    def test_distributed_sources_register_development_menus_only_under_the_symbol(self):
        config = op.load_config()
        source_root = os.path.join(op.repo_root(), config['core']['sourceRoot'])
        folders = [os.path.join(source_root, *root.split('/')) for root in config['core']['roots']]
        folders.append(os.path.join(op.repo_root(), *config['demo']['source'].split('/')))
        found = []
        for folder in folders:
            for current, _, names in os.walk(folder):
                for name in names:
                    if not name.endswith('.cs'):
                        continue
                    path = os.path.join(current, name)
                    with open(path, encoding='utf-8-sig') as handle:
                        found += ['%s:%d %s' % (os.path.relpath(path, op.repo_root()), line, menu)
                                  for line, menu in op.ungated_development_menus(handle.read())]
        self.assertEqual(found, [])


class ArchiveTests(unittest.TestCase):
    def test_tgz_is_reproducible(self):
        with tempfile.TemporaryDirectory() as folder:
            repo = FakeRepository(os.path.join(folder, 'repo'))
            repo._asset('Assets/Omni/Core/Runtime/A.txt', 'hello', 'a')
            paths = [build_archive('core', repo.root, repo.config, '0.1.0', os.path.join(folder, name), 0)
                     for name in ('first', 'second')]
            self.assertEqual(op.sha256_file(paths[0]), op.sha256_file(paths[1]))

    def test_lfs_pointer_detection(self):
        self.assertTrue(op.is_lfs_pointer(b'version https://git-lfs.github.com/spec/v1\noid sha256:1\nsize 1\n'))
        self.assertFalse(op.is_lfs_pointer(b'plain'))

    def test_rewrite_paths(self):
        with tempfile.TemporaryDirectory() as folder:
            repo = FakeRepository(os.path.join(folder, 'repo'))
            repo._asset('Assets/Omni/Core/Runtime/A.txt',
                        'Assets/Omni/Demos/A.shader and Assets/Omni/Core/Runtime/B.hlsl', 'a')
            archive = build_archive('core', repo.root, repo.config, '0.1.0', os.path.join(folder, 'out'), 0)
            with tarfile.open(archive) as package:
                self.assertEqual(package.extractfile('package/Runtime/A.txt').read(),
                                 b'Assets/Samples/Omni/0.1.0/Demos/A.shader and Packages/com.alonecraft.omni/Runtime/B.hlsl')


if __name__ == '__main__':
    unittest.main()

import contextlib
import io
import json
import os
import sys
import tarfile
import tempfile
import unittest
import zipfile
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import omni_pkg as op  # noqa: E402
import build_packages  # noqa: E402
import check_release  # noqa: E402
import release_notes  # noqa: E402
import validate_packages as vp  # noqa: E402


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
        if minimum_unity is None:
            self.config.pop('minimumUnity', None)
        else:
            self.config['minimumUnity'] = minimum_unity
        self._write('Packaging/packages.json', json.dumps(self.config))
        self._write('ProjectSettings/ProjectVersion.txt', 'm_EditorVersion: %s\n' % project_unity)
        self._write('Packages/manifest.json', '{"dependencies": {}}')
        self._asset('Assets/Omni/Core/Runtime', None, '1')
        self._asset('Assets/Omni/Core/Runtime/A.txt', 'a', '2')
        self._asset('Assets/Samples/QuickStart', None, '3')
        self._asset('Assets/Samples/QuickStart/B.txt', 'b', '4')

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
        self._write(relative + '.meta', 'fileFormatVersion: 2\nguid: %s\n' % (guid_digit * 32))

    def build(self, out_dir, config=None):
        config = config or self.config
        os.makedirs(out_dir, exist_ok=True)
        with contextlib.redirect_stdout(io.StringIO()):
            core = build_packages.build_core(self.root, config, '0.1.0', out_dir, 0)
            samples = build_packages.build_samples(self.root, config, '0.1.0', out_dir, 0)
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

    def test_packages_keep_the_minimum_when_the_development_editor_is_newer(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), project_unity='6000.6.4f1', minimum_unity='6000.6.0f1')
        for tgz in repo.build(self.out):
            package = package_json_of(tgz)
            self.assertEqual((package['unity'], package['unityRelease']), ('6000.6', '0f1'), tgz)

    def test_build_stops_without_a_minimum(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), minimum_unity=None)
        os.makedirs(self.out)
        for build in (build_packages.build_core, build_packages.build_samples):
            with self.assertRaises(op.PackagingError):
                build(repo.root, repo.config, '0.1.0', self.out, 0)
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
        self.assertEqual(sorted(e.split(':')[0] for e in mismatched), ['core', 'samples'])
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
            with repo.patch_root(), quiet():
                code = check_release.main(['--tag', 'v0.1.0-test'])
            self.assertEqual(code, expected, minimum)

    def test_release_notes_name_the_minimum_for_install_and_the_development_editor_for_the_demo(self):
        repo = FakeRepository(os.path.join(self.folder, 'repo'), project_unity='6000.6.4f1', minimum_unity='6000.6.0f1')
        os.makedirs(self.out)
        with open(os.path.join(self.out, 'release-manifest.json'), 'w', encoding='utf-8') as handle:
            json.dump({'files': []}, handle)
        notes_path = os.path.join(self.folder, 'notes.md')
        with repo.patch_root(), quiet():
            code = release_notes.main(['--tag', 'v0.1.0', '--dist', self.out, '--repo', 'o/r', '--out', notes_path])
        self.assertEqual(code, 0)
        with open(notes_path, encoding='utf-8') as handle:
            notes = handle.read()
        self.assertIn('In Unity 6000.6.0f1 or later', notes)
        self.assertIn('open the folder with Unity 6000.6.4f1', notes)


class ChangelogTests(unittest.TestCase):
    TEXT = '# Changelog\n\n## [0.2.0]\n\n- b\n\n## [0.1.0]\n\n- a\n- c\n'

    def test_section(self):
        self.assertEqual(check_release.changelog_section(self.TEXT, '0.1.0'), '- a\n- c')
        self.assertEqual(check_release.changelog_section(self.TEXT, '0.2.0'), '- b')
        self.assertIsNone(check_release.changelog_section(self.TEXT, '0.3.0'))

    def test_url_is_built_from_repo_tag_and_name(self):
        self.assertEqual(release_notes.asset_url('o/r', 'v0.1.0', 'Omni-0.1.0.tgz'),
                         'https://github.com/o/r/releases/download/v0.1.0/Omni-0.1.0.tgz')


class ValidatorTests(unittest.TestCase):
    CONFIG = op.load_config()

    def test_version_mismatch_is_reported(self):
        report = vp.Report()
        data = b'{"name": "com.omni.rendering", "version": "0.1.1", "unity": "6000.6", "unityRelease": "0f1"}'
        vp.validate_package_json(data, 'com.omni.rendering', '0.1.0', self.CONFIG, report, 'core')
        self.assertTrue(any('version' in e for e in report.errors))

    def test_author_is_rejected(self):
        report = vp.Report()
        data = b'{"name": "com.omni.rendering", "version": "0.1.0", "author": {"name": "x"}}'
        vp.validate_package_json(data, 'com.omni.rendering', '0.1.0', self.CONFIG, report, 'core')
        self.assertTrue(any('author' in e for e in report.errors))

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
            paths = []
            for name in ('a.tgz', 'b.tgz'):
                path = os.path.join(folder, name)
                writer = op.TarGzWriter(path, 0)
                writer.add_bytes('package/x.txt', b'hello')
                writer.close()
                paths.append(path)
            self.assertEqual(op.sha256_file(paths[0]), op.sha256_file(paths[1]))

    def test_lfs_pointer_detection(self):
        self.assertTrue(op.is_lfs_pointer(b'version https://git-lfs.github.com/spec/v1\noid sha256:1\nsize 1\n'))
        self.assertFalse(op.is_lfs_pointer(b'plain'))

    def test_rewrite_paths(self):
        text = 'Assets/Omni/Demos/A.shader and Assets/Omni/Core/Runtime/B.hlsl'
        self.assertEqual(op.rewrite_paths(text, 'Assets/Samples/Omni/1.0.0/Demos', 'com.omni.rendering'),
                         'Assets/Samples/Omni/1.0.0/Demos/A.shader and Packages/com.omni.rendering/Runtime/B.hlsl')


if __name__ == '__main__':
    unittest.main()

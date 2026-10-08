import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import omni_pkg as op  # noqa: E402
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
        text = 'Assets/Omni/Demo/A.shader and Assets/Omni/Runtime/B.hlsl'
        self.assertEqual(op.rewrite_paths(text, 'Assets/Samples/Omni/1.0.0/Demos', 'com.omni.rendering'),
                         'Assets/Samples/Omni/1.0.0/Demos/A.shader and Packages/com.omni.rendering/Runtime/B.hlsl')


if __name__ == '__main__':
    unittest.main()

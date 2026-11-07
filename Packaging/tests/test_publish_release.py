"""Checks for the local release of the accepted Core (no network, no Unity, no harness)."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), '..'))
import publish_accepted_release as publish  # noqa: E402


def git(repo, *args):
    return subprocess.check_output(['git', '-C', str(repo), *args], encoding='utf-8').strip()


class SourceCheckTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.repo = Path(self.folder.name)
        git(self.repo, 'init', '-q')
        git(self.repo, 'config', 'user.email', 'test@example.invalid')
        git(self.repo, 'config', 'user.name', 'test')
        (self.repo / 'Assets/Omni/Core').mkdir(parents=True)
        (self.repo / 'Packaging').mkdir()
        self.write('Assets/Omni/Core/a.cs', 'core')
        self.write('Packaging/packages.json', '{}')
        self.write('README.md', 'docs')
        self.accepted = self.commit('accepted')

    def tearDown(self):
        self.folder.cleanup()

    def write(self, name, text):
        (self.repo / name).write_text(text, encoding='utf-8')

    def commit(self, message):
        git(self.repo, 'add', '-A')
        git(self.repo, 'commit', '-q', '-m', message)
        return git(self.repo, 'rev-parse', 'HEAD')

    def test_tag_may_add_other_changes_after_the_receipted_commit(self):
        self.write('README.md', 'release notes')
        tagged = self.commit('docs')
        git(self.repo, 'tag', 'v0.1.0')
        self.assertEqual(publish.check_sources('v0.1.0', {'commit': self.accepted}, repo=self.repo), tagged)

    def test_tag_with_changed_core_sources_is_refused(self):
        for name in ('Assets/Omni/Core/a.cs', 'Packaging/packages.json'):
            with self.subTest(name=name):
                self.write(name, 'changed ' + name)
                self.commit('change ' + name)
                git(self.repo, 'tag', '-f', 'v0.1.0')
                with self.assertRaises(publish.ReleaseError):
                    publish.check_sources('v0.1.0', {'commit': self.accepted}, repo=self.repo)

    def test_version_comes_from_the_tag(self):
        self.assertEqual(publish.version_of('v0.1.0'), '0.1.0')
        with self.assertRaises(publish.ReleaseError):
            publish.version_of('0.1.0')


if __name__ == '__main__':
    unittest.main()

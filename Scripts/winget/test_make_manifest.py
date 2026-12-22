import hashlib
import pathlib
import re
import tempfile
import unittest

from make_manifest import IDENTIFIER, SHORT_DESCRIPTION, manifests


class Manifests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.setup = pathlib.Path(self.dir.name) / "Regard-Setup.exe"
        self.setup.write_bytes(b"installer bytes")
        self.files = manifests("1.2.3", self.setup, "2026-12-21")

    def tearDown(self):
        self.dir.cleanup()

    def test_three_files_with_the_package_identifier(self):
        self.assertEqual(IDENTIFIER, "HugSystems.Regard")
        self.assertEqual(
            sorted(self.files),
            ["HugSystems.Regard.installer.yaml", "HugSystems.Regard.locale.en-US.yaml", "HugSystems.Regard.yaml"],
        )
        for text in self.files.values():
            self.assertIn("PackageIdentifier: HugSystems.Regard\n", text)
            self.assertIn("PackageVersion: 1.2.3\n", text)

    def test_installer_points_to_the_setup_of_the_release_and_carries_its_hash(self):
        text = self.files["HugSystems.Regard.installer.yaml"]
        self.assertIn("InstallerUrl: https://github.com/hugsystems/regard/releases/download/v1.2.3/Regard-Setup.exe", text)
        self.assertIn("InstallerSha256: " + hashlib.sha256(b"installer bytes").hexdigest().upper(), text)
        self.assertIn("Scope: user", text)
        self.assertIn("Silent: --silent", text)

    def test_locale_names_publisher_licence_and_the_readme_tagline(self):
        text = self.files["HugSystems.Regard.locale.en-US.yaml"]
        self.assertIn("Publisher: Hug Systems", text)
        self.assertIn("License: MIT", text)
        self.assertIn("ShortDescription: " + SHORT_DESCRIPTION, text)
        readme = (pathlib.Path(__file__).resolve().parents[2] / "README.md").read_text(encoding="utf-8")
        self.assertIsNotNone(re.search(re.escape(SHORT_DESCRIPTION), readme), "the tagline must match the README")


if __name__ == "__main__":
    unittest.main()

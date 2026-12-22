"""Check the icon selected for the download and the release checklist."""

import filecmp
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CONFIG = tomllib.loads(
    (ROOT / "Tests/Release/release.toml").read_text(encoding="utf-8")
)
ICON = "About/ModIcon.png"


class ReleaseImages(unittest.TestCase):
    def test_shipped_icon_matches_the_selected_artwork(self):
        mod = CONFIG["mod"]
        original = "Assets/Icons/ModIcon.png"
        self.assertIn(ICON, mod["files"])
        self.assertEqual(mod["copies"].get(ICON), original)
        shipped = ROOT / mod["folder"] / ICON
        self.assertTrue(
            filecmp.cmp(shipped, ROOT / original, shallow=False),
            f"{shipped} differs from {original}",
        )

    def test_review_both_images_before_publishing(self):
        checks = CONFIG["release"]["manual_checks"]
        for image in (ICON, "About/Preview.png"):
            with self.subTest(image=image):
                self.assertTrue(any(image in item for item in checks), image)

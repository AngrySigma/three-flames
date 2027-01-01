"""Exercise the desktop staging boundary without importing or exporting Godot."""

import json
from pathlib import Path
import runpy
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


class CampaignStagingTests(unittest.TestCase):
    def test_build_from_staged_sources(self):
        package = runpy.run_path(str(Path(__file__).with_name("package-desktop.py")))
        copy = shutil.copyfile

        def copy_without_game_assets(source, target):
            if not source.is_relative_to(package["ROOT"] / "src"):
                copy(source, target)

        with tempfile.TemporaryDirectory() as directory:
            stage = Path(directory)
            with patch.object(shutil, "copyfile", copy_without_game_assets):
                package["stage_sources"](stage)

            content = stage / "content"
            books = [content / (name + ".json") for name in (
                "dialogue/personas", "dungeons/beneath-sterzing", "dungeons/keep-them-at-table",
                "dungeons/reifenstein", "dungeons/wiesen", "equipment/vogelfrei",
                "region/basin-road-encounters",
            )]
            for book in books:
                self.assertFalse(book.exists(), f"Staging copied a generated file: {book}")
            subprocess.run([sys.executable, stage / "tools/content.py", "build"], cwd=stage, check=True)
            for book in books:
                self.assertTrue(json.loads(book.read_text(encoding="utf-8")), book)


if __name__ == "__main__":
    unittest.main()

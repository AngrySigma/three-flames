"""Round-trip a change in a real extracted writer copy, away from the checkout."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from zipfile import ZipFile

if __package__:
    from . import portable
else:
    import portable


class PortableEditorTests(unittest.TestCase):
    def test_isolated_copy(self):
        with tempfile.TemporaryDirectory(prefix="Writer & editor ") as temp:
            folder = Path(temp)
            dest = folder / "writer copy.zip"
            build = [sys.executable, "-B", str(Path(portable.__file__)), str(dest)]
            subprocess.run(build, cwd=folder, check=True, capture_output=True)
            original = dest.read_bytes()
            # Repackaging must not overwrite an existing file.
            self.assertEqual(subprocess.run(build, cwd=folder, capture_output=True).returncode, 1)
            self.assertEqual(dest.read_bytes(), original)

            source = portable.store.snapshot(portable.editor.CONTENT)
            expected = {"README.md", "Start Editor.sh", "Start Editor.cmd", *portable.RUNTIME}
            expected.update(path.relative_to(portable.ROOT).as_posix()
                            for path in portable.editor.public_files().values())
            expected.update("content/" + row["path"] for row in source["files"])
            with ZipFile(dest) as archive:
                self.assertCountEqual(archive.namelist(), ["Three-Flames-Editor/" + p for p in expected])
                archive.extractall(folder)
            root = folder / "Three-Flames-Editor"
            self.assertEqual((root / "content/CampaignContent.props").read_bytes(),
                             (portable.editor.CONTENT / "CampaignContent.props").read_bytes())

            def run(*args, status=0):
                result = subprocess.run([sys.executable, "-E", "-S", "-B", "tools/editor/editor.py", *args],
                                        cwd=root, capture_output=True)
                self.assertEqual(result.returncode, status, result.stderr)

            run("static", "preview")
            catalog = json.loads((root / "preview/catalog.json").read_bytes())
            self.assertEqual(catalog, source)  # Includes every original byte hash and no token.
            self.assertTrue((root / "preview/app.js").is_file())
            self.assertTrue((root / "preview/assets/keeper.png").is_file())

            row = next(item for item in catalog["files"] if item["path"] == "balance/economy.json")
            record = root / "content" / row["path"]
            before = record.read_bytes()
            row["value"]["starting_sechser"] += 1
            patch = {"version": 1, "changes": [row]}
            (root / "edit.json").write_text(json.dumps(patch), encoding="utf-8")
            run("check", "edit.json")
            self.assertEqual(record.read_bytes(), before)
            run("apply", "edit.json")
            self.assertEqual(json.loads(record.read_bytes()), row["value"])
            run("apply", "edit.json", status=1)
            self.assertEqual((portable.editor.CONTENT / row["path"]).read_bytes(), before)


if __name__ == "__main__":
    unittest.main()

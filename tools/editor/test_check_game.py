"""Optional SDK integration tests. Both builds run in disposable directories."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import check_game
else:
    import check_game


class GameCheckTests(unittest.TestCase):
    def test_only_project_sources_and_candidate_data_are_staged(self):
        with tempfile.TemporaryDirectory() as tmp:
            src, stage = Path(tmp).resolve() / "source", Path(tmp) / "stage"
            files = ["global.json", "content/CampaignContent.props", "tools/content.py"]
            for name in check_game.PROJECTS:
                files.extend([f"src/{name}/{name}.csproj", f"src/{name}/nested/code.cs"])
            for path in files + ["src/Tavern.Cli/obj/generated.cs", "src/Tavern.Core/bin/stale.cs",
                                 "src/Tavern.Game/main.cs", "content/unused.json", "tools/unrelated.py"]:
                target = src / path
                target.parent.mkdir(parents=True, exist_ok=True)
                target.touch()
            candidate = {"files": [{"path": "nested/source.json", "value": {"name": "É"}}]}
            with patch.object(check_game, "ROOT", src):
                check_game._stage(stage, candidate)
            self.assertEqual({p.relative_to(stage).as_posix() for p in stage.rglob("*") if p.is_file()},
                             set(files + ["content/nested/source.json"]))
            self.assertEqual(json.loads((stage / "content/nested/source.json").read_bytes()), {"name": "É"})

    def test_invalid_patch_never_starts_the_sdk(self):
        with patch.object(check_game, "_stage") as stage:
            with self.assertRaises(ValueError):
                check_game.check_game({"version": 1, "changes": [
                    {"path": "../tools/content.py", "base": None, "value": {}}]})
            stage.assert_not_called()

    @unittest.skipUnless(shutil.which("dotnet"), "requires the checkout's .NET SDK")
    def test_real_game_loads_the_edit_and_rejects_an_unknown_room(self):
        def change(path):
            data = (check_game.ROOT / "content" / path).read_bytes()
            return {"path": path, "base": hashlib.sha256(data).hexdigest(), "value": json.loads(data)}

        purse = change("balance/economy.json")
        purse["value"]["starting_sechser"] += 1
        petition = change("world/rathaus-petitions.json")
        next(p for p in petition["value"] if p["site"] == "dungeon")["location"] = "missing-test-room"
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "proposed edit.json"
            for row, code, message in [
                (purse, 0, f"Starting purse: {purse['value']['starting_sechser']} Sechser."),
                (petition, 1, "unknown room missing-test-room"),
            ]:
                with self.subTest(path=row["path"]):
                    path.write_text(json.dumps({"version": 1, "changes": [row]}), encoding="utf-8")
                    result = subprocess.run([sys.executable, "-B", check_game.__file__, path],
                                            cwd=tmp, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
                    self.assertEqual(result.returncode, code, result.stdout)
                    self.assertIn(message, result.stdout)
                    self.assertEqual(change(row["path"])["base"], row["base"])
                    self.assertEqual(list(Path(tmp).iterdir()), [path])


if __name__ == "__main__":
    unittest.main()

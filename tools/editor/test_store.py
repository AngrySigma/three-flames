"""Use small standalone packs. No writes to the game's source tree."""
import hashlib
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import store
else:
    import store


FIRST = "dialogue/personas/scenes/0010-hat.json"
SECOND = "dialogue/personas/scenes/0020-green-cap.json"
TABLE = "balance/economy.json"


def scene(key):
    return {"id": key, "status": "unfinished", "type": "minor", "trigger": "any",
            "lines": [{"speaker": "keeper", "text": "Yours?"},
                      {"speaker": "fighter", "text": "No."}]}


class StoreTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        (self.root / FIRST).parent.mkdir(parents=True)
        (self.root / TABLE).parent.mkdir()
        (self.root / FIRST).write_text(json.dumps(scene("hat")), encoding="utf-8")
        (self.root / store.PERSONAS).write_bytes(b'{"version":2,"dialogues":{"$list":"scenes/*.json"}}')
        (self.root / TABLE).write_bytes(b'[{"id":"coins", "cost":3}]\r\n')
        self.generated = self.root / "dialogue/personas.json"
        self.generated.write_bytes(b"old derived file")
        self.before = store.snapshot(self.root)
        self.items = {r["path"]: r for r in self.before["files"]}
        self.edit = dict(self.items[TABLE], value=[{"id": "coins", "cost": 4}])
        self.new = {"path": SECOND, "base": None, "value": scene("green-cap")}

    def apply(self, *changes, write=True):
        return store.apply(self.root, {"version": 1, "changes": list(changes)}, write=write)

    def test_exact_source_snapshot_and_dry_run(self):
        self.assertEqual(self.before["version"], 1)
        self.assertEqual(list(self.items), sorted([FIRST, TABLE, store.PERSONAS]))
        for path, row in self.items.items():
            self.assertEqual(row["base"], hashlib.sha256((self.root / path).read_bytes()).hexdigest())
        candidate = self.apply(self.edit, self.new, write=False)
        self.assertEqual(store.snapshot(self.root), self.before)
        self.assertFalse((self.root / SECOND).exists())
        unchanged = (self.root / FIRST).stat().st_mtime_ns
        fresh = self.apply(self.items[FIRST], self.edit, self.new)
        self.assertEqual(fresh, candidate)
        self.assertEqual(fresh, store.snapshot(self.root))
        self.assertEqual(json.loads((self.root / SECOND).read_bytes()), scene("green-cap"))
        self.assertEqual((self.root / FIRST).stat().st_mtime_ns, unchanged)
        self.assertEqual(self.generated.read_bytes(), b"old derived file")
        with self.assertRaisesRegex(ValueError, "stale"):
            self.apply(self.new)

    def test_invalid_or_stale_patch(self):
        for bad in [None, {"changes": []}, {"version": True, "changes": []},
                    {"version": 1, "changes": {}}, {"version": 1, "changes": [], "extra": 0}]:
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                store.apply(self.root, bad, write=True)
        for bad in [None, {}, dict(self.edit, extra=0), dict(self.edit, path=[]),
                    dict(self.edit, base=None), dict(self.edit, base="0"*64),
                    dict(self.edit, value={}), dict(self.edit, value=[{"id": "cash"}]),
                    dict(self.edit, value=[{"id": "coins", "cost": False}]),
                    dict(self.edit, value=[{"id": "coins"}, {"id": "coins"}]),
                    dict(self.items[FIRST], value=scene("renamed"))]:
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                self.apply(self.new, bad)
        with self.assertRaisesRegex(ValueError, "duplicate"):
            self.apply(self.edit, self.edit)
        self.assertEqual(store.snapshot(self.root), self.before)

    def test_existing_scene_can_grow_branches_and_reorder_lines(self):
        edited = scene("hat")
        edited["lines"].reverse()
        edited["choices"] = [{"text": question, "lines": [{"speaker": "fighter", "text": "No."}]}
                             for question in ("His?", "Hers?")]
        self.apply(dict(self.items[FIRST], value=edited))
        self.assertEqual(json.loads((self.root / FIRST).read_bytes()), edited)

    def test_only_new_numbered_matching_scene_paths(self):
        for path in ["../other.json", "/file.json", "balance/new.json", "dialogue/personas.json",
                     "dialogue/personas/scenes/010-wrong.json", SECOND.replace("green", "red"),
                     "./" + SECOND, SECOND.replace("/", "\\"), SECOND.replace("0020", ".."),
                     SECOND.replace("0020", "99999")]:
            with self.subTest(path=path), self.assertRaises(ValueError):
                self.apply(dict(self.new, path=path))
        with self.assertRaises(ValueError):
            self.apply(dict(self.new, base="0"*64))
        self.assertEqual(store.snapshot(self.root), self.before)

    def test_complete_staged_validation_is_required_before_any_write(self):
        for bad, reason in [
                (dict(self.new, value=dict(scene("green-cap"), lines=[])), "lines"),
                (dict(self.new, path=SECOND.replace("green-cap", "hat"), value=scene("hat")), "duplicate"),
                (dict(self.items[store.PERSONAS], value={"version": 2, "dialogues": {"$list": "bad/*.json"}}),
                 "matching JSON")]:
            with self.subTest(reason=reason), self.assertRaisesRegex(ValueError, reason):
                self.apply(self.edit, bad)
            self.assertEqual(store.snapshot(self.root), self.before)

    def test_strict_json(self):
        for value in [float("inf"), float("nan"), "\ud800", {2: "two"}, (1,)]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                self.apply(dict(self.new, value=dict(scene("green-cap"), extra=value)))
        for raw in [b'{"a":1,"a":2}', b'{"a":1e9999}', b'[NaN]', b'["\\ud800"]', b'"plain"', b'\xff']:
            (self.root / TABLE).write_bytes(raw)
            with self.subTest(raw=raw), self.assertRaisesRegex(ValueError, TABLE):
                store.snapshot(self.root)

    def test_link_cannot_be_a_source_or_a_new_scene(self):
        link = self.root / SECOND
        try:
            link.symlink_to(self.root / FIRST)
        except OSError as exc:
            self.skipTest(str(exc))
        with self.assertRaisesRegex(ValueError, "symlink"):
            store.snapshot(self.root)
        with self.assertRaisesRegex(ValueError, "symlink"):
            self.apply(self.new)
        self.assertTrue(link.is_symlink())

    def test_recheck_after_validation_prevents_lost_update(self):
        original = (self.root / TABLE).read_bytes()
        with patch.object(store, "_validate", side_effect=lambda *_: (self.root / TABLE).write_bytes(original + b" ")):
            with self.assertRaisesRegex(ValueError, "changed"):
                self.apply(self.edit)
        self.assertEqual((self.root / TABLE).read_bytes(), original + b" ")

    def test_interrupted_batch_restores_original_bytes_and_removes_new_file(self):
        replace = os.replace

        def fail_final(source, target):
            if target == self.root / FIRST:
                raise OSError("test interruption")
            return replace(source, target)

        with patch.object(os, "replace", side_effect=fail_final):
            with self.assertRaisesRegex(ValueError, "test interruption"):
                self.apply(self.edit, self.new, dict(self.items[FIRST], value=dict(scene("hat"), status="approved")))
        self.assertEqual(store.snapshot(self.root), self.before)
        self.assertFalse((self.root / SECOND).exists())


if __name__ == "__main__":
    unittest.main()

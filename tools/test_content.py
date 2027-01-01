"""Isolated checks for content.py. Run with python3 -B tools/test_content.py."""
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import content
else:
    import content


class PackTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / "content"
        self.book = self.root / "dialogue/personas"
        self.book.mkdir(parents=True)
        self.index = self.book / "pack.json"
        self.output = self.book.with_suffix(".json")

    def put(self, name, value):
        path = self.book / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(value), encoding="utf-8")
        return path

    def command(self, *args, success=True):
        out, err = StringIO(), StringIO()
        with redirect_stdout(out), redirect_stderr(err):
            code = content.main([*args, "--root", str(self.root)])
        self.assertEqual(code, 0 if success else 1, err.getvalue())
        return out.getvalue() if success else err.getvalue()

    def test_campaign_manifest_guards_direct_tables_and_missing_indexes(self):
        (self.root / "CampaignContent.props").write_text(
            '<Project><CampaignFile Generated="true" '
            'Include="$(MSBuildThisFileDirectory)dialogue/personas.json"/></Project>')
        self.put("pack.json", {"version": 1})
        self.command("build")
        table = self.put("../settings.json", {"keep": True})
        extra = self.put("../settings/pack.json", {"keep": False})
        self.assertIn("unregistered output", self.command("build", success=False))
        self.assertEqual(json.loads(table.read_text()), {"keep": True})
        extra.unlink()
        self.index.unlink()
        self.assertIn("missing campaign source", self.command("check", success=False))

    def test_nested_relative_references_order_unicode_and_shared_children(self):
        self.put("pack.json", {"version": 1, "dialogues": {"$list": "scenes/*/pack.json"}})
        for label in ["020-second", "010-first"]:
            self.put(f"scenes/{label}/pack.json", {
                "id": label, "lines": {"$concat": "lines/*.json"}, "last": {"$include": "last.json"}})
            self.put(f"scenes/{label}/lines/020.json", [{"$include": "tail/quote.json"}])
            self.put(f"scenes/{label}/lines/010.json", ["A", "B"])
            self.put(f"scenes/{label}/lines/tail/quote.json", "Grüß Gott!")
            self.put(f"scenes/{label}/last.json", {"$include": "lines/tail/quote.json"})
        expected = {"version": 1, "dialogues": [
            {"id": key, "lines": ["A", "B", "Grüß Gott!"], "last": "Grüß Gott!"}
            for key in ["010-first", "020-second"]]}
        self.assertEqual(content.assemble(self.index), expected)
        self.command("build")
        self.assertEqual(self.output.read_bytes(), (json.dumps(expected, ensure_ascii=False, indent=2) + "\n").encode())
        self.assertFalse((self.book / "scenes/010-first.json").exists())

    def test_check_does_not_consume_or_write_outputs_and_build_tracks_edits(self):
        self.put("pack.json", {"$list": "scenes/*.json"})
        scene = self.put("scenes/010-first.json", {"id": "first"})
        self.command("check")
        self.assertFalse(self.output.exists())
        self.output.write_bytes(b"stale")
        self.command("check")
        self.assertEqual(self.output.read_bytes(), b"stale")
        self.command("build")
        os.utime(self.output, (1000000000, 1000000000))
        before = self.output.stat().st_mtime_ns
        self.command("build")
        self.assertEqual(self.output.stat().st_mtime_ns, before)
        self.put("scenes/010-first.json", {"id": "new"})
        self.command("build")
        self.assertEqual(json.loads(self.output.read_bytes()), [{"id": "new"}])
        self.assertEqual(self.command("list", "FIRST").strip(), str(scene))
        with redirect_stdout(StringIO()) as matches:
            self.assertEqual(content.main(["list", "--root", str(self.root), "first"]), 0)
        self.assertEqual(matches.getvalue().strip(), str(scene))
        self.assertNotIn(str(self.output), self.command("list"))

    def test_find_matches_source_and_plain_files_but_never_generated_copies(self):
        self.put("pack.json", {"$list": "scenes/*.json"})
        scene = self.put("scenes/010.json", {"id": "one"})
        scene.write_text('{\n"text":"Who’s there?"\n}', encoding="utf-8")
        direct = self.root / "fees.json"
        direct.write_text('{"label":"who\'s there?"}', encoding="utf-8")
        self.command("build")
        hits = self.command("find", "WHO'S THERE").splitlines()
        self.assertEqual(len(hits), 2)
        self.assertTrue(hits[0].startswith(f"{scene}:2:"))
        self.assertTrue(hits[1].startswith(f"{direct}:1:"))

    def test_broken_direct_table_blocks_assembly(self):
        self.put("pack.json", {"version": 1})
        (self.root / "fees.json").write_text('{"fee":1,"fee":2}', encoding="utf-8")
        for verb in ["build", "check"]:
            self.assertIn("fees.json", self.command(verb, success=False))
            self.assertFalse(self.output.exists())

    def test_later_invalid_pack_prevents_earlier_writes(self):
        self.put("pack.json", {"version": 1})
        self.output.write_bytes(b"old")
        bad = self.root / "second/pack.json"
        bad.parent.mkdir()
        bad.write_bytes(b'{"items":1,"items":2}')
        self.assertIn(str(bad), self.command("build", success=False))
        self.assertEqual(self.output.read_bytes(), b"old")
        self.assertFalse(bad.parent.with_suffix(".json").exists())

    def test_failed_replace_retains_existing_output_and_removes_temp_file(self):
        self.put("pack.json", {})
        self.output.write_bytes(b"old")
        before = set(self.output.parent.iterdir())
        with patch.object(content.os, "replace", side_effect=OSError("cannot publish")):
            self.assertIn("cannot publish", self.command("build", success=False))
        self.assertEqual(set(self.output.parent.iterdir()), before)
        self.assertEqual(self.output.read_bytes(), b"old")

    def test_malformed_fragment_names_its_source(self):
        self.put("pack.json", {"$include": "bad.json"})
        for payload in [b"{", b'{"a":{"x":1,"x":2}}', b'"\xff"', b'NaN', b'Infinity',
                        b'-Infinity', b'1e9999', b'"\\ud800"']:
            with self.subTest(payload=payload):
                (self.book / "bad.json").write_bytes(payload)
                with self.assertRaisesRegex(ValueError, "bad.json"):
                    content.assemble(self.index)

    def test_unknown_mixed_and_missing_directives(self):
        for value in [{"$lisst": "x.json"}, {"$include": "pack.json", "extra": 1},
                      {"$list": []}, {"$include": "missing.json"}, {"$concat": "none/*.json"},
                      {"$list": "scenes/*.json"}, {"$include": "readme.md"}]:
            with self.subTest(value=value):
                self.put("pack.json", value)
                with self.assertRaisesRegex(ValueError, "pack.json"):
                    content.assemble(self.index)

    def test_unused_files_and_incorrect_group_shape(self):
        self.put("pack.json", {})
        self.put("drafts/empty.json", {})
        with self.assertRaisesRegex(ValueError, "orphan.*empty.json"):
            content.assemble(self.index)
        self.put("pack.json", {"$concat": "drafts/*.json"})
        with self.assertRaisesRegex(ValueError, "empty.json.*requires an array"):
            content.assemble(self.index)

    def test_direct_and_indirect_cycles(self):
        self.put("pack.json", {"$include": "pack.json"})
        with self.assertRaisesRegex(ValueError, "cycle.*pack.json"):
            content.assemble(self.index)
        self.put("pack.json", {"$list": "parts/*.json"})
        self.put("parts/a.json", {"$include": "b.json"})
        self.put("parts/b.json", {"$include": "a.json"})
        with self.assertRaisesRegex(ValueError, "cycle.*a.json.*b.json.*a.json"):
            content.assemble(self.index)

    def test_scoped_ids_across_fragments_and_effect_references(self):
        self.put("pack.json", {"items": {"$concat": "groups/*.json"}})
        self.put("groups/a.json", [{"id": "a"}])
        self.put("groups/b.json", [{"id": "a"}])
        with self.assertRaisesRegex(ValueError, "b.json.*duplicate id.*a.json"):
            content.assemble(self.index)
        self.put("groups/b.json", [{"id": "b", "options": [{"id": "a"}],
                                     "effects": [{"id": "same"}, {"id": "same"}]}])
        self.command("check")
        self.put("groups/b.json", [{"id": "b", "options": [{"id": "x"}, {"id": "x"}]}])
        with self.assertRaisesRegex(ValueError, "duplicate id.*options"):
            content.assemble(self.index)

    def test_paths_must_stay_inside_the_containing_directory(self):
        for path in ["../other.json", "dir/../other.json", "/tmp/file.json", "C:/file.json",
                     "C:file.json", r"..\x.json", "//server/file.json", "sub//file.json",
                     "sub/.. /x.json", "sub/file:part.json", "bad\0.json", "bad**name.json"]:
            with self.subTest(path=path):
                self.put("pack.json", {"$list": path})
                with self.assertRaisesRegex(ValueError, "unsafe"):
                    content.assemble(self.index)

    def link(self, path, target):
        try:
            path.symlink_to(target, target_is_directory=target.is_dir())
        except (NotImplementedError, OSError) as exc:
            self.skipTest(f"cannot create symlinks: {exc}")

    def test_symlink_input_file_or_directory(self):
        self.put("pack.json", {"$list": "scenes/*.json"})
        outside = self.root / "shared"
        outside.mkdir()
        (outside / "a.json").write_bytes(b"1")
        scenes = self.book / "scenes"
        self.link(scenes, outside)
        with self.assertRaisesRegex(ValueError, "symlink"):
            content.assemble(self.index)
        scenes.unlink()
        scenes.mkdir()
        self.link(scenes / "a.json", outside / "a.json")
        with self.assertRaisesRegex(ValueError, "symlink"):
            content.assemble(self.index)

    def test_symlink_output(self):
        self.put("pack.json", {"version": 2})
        other = self.root / "unchanged"
        other.write_bytes(b"1")
        self.link(self.output, other)
        self.assertIn("symlink", self.command("build", success=False))
        self.assertEqual(other.read_bytes(), b"1")


if __name__ == "__main__":
    unittest.main()

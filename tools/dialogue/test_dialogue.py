import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import dialogue as tool


class ExchangeTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.book = Path(directory.name) / "game.json"
        self.other = self.book.with_name("copy.json")
        self.template = tool.read(Path(__file__).with_name("template.json"))[0]
        self.book.write_text(tool.encode([self.template]), encoding="utf-8")

    def run_tool(self, *args):
        messages = io.StringIO()
        with contextlib.redirect_stdout(messages), contextlib.redirect_stderr(messages):
            tool.main(["--book", str(self.book), *map(str, args)])
        return messages.getvalue()

    def send(self, *scenes):
        self.other.write_text(json.dumps({"version": 2, "dialogues": scenes}), encoding="utf-8")

    def test_round_trip(self):
        self.book.write_text(tool.encode(tool.read(tool.BOOK)), encoding="utf-8")
        self.run_tool("export", self.other)
        self.assertEqual(tool.read(self.other), tool.read(self.book))
        before = self.book.read_bytes()
        self.run_tool("import", self.other)
        self.assertEqual(self.book.read_bytes(), before)
        with self.assertRaises(FileExistsError):
            self.run_tool("export", self.other)

    def test_filter_and_transcript(self):
        self.book.write_text(tool.encode(tool.read(tool.BOOK)), encoding="utf-8")
        self.run_tool("export", self.other, "--speaker", "cleric", "--type", "plot")
        rows = tool.read(self.other)
        self.assertEqual(set(tool.TRIGGERS["plot"]), {s["trigger"] for s in rows})
        self.assertTrue(all(tool.speakers(s) == {"keeper", "cleric"} for s in rows))
        md = self.book.with_suffix(".md")
        self.run_tool("export", md, "--markdown", "--speaker", "cleric", "--type", "plot")
        self.assertIn("**Mogens**", md.read_text(encoding="utf-8"))

    def test_merge_and_preview(self):
        new = dict(self.template, id="a-new-scene")
        self.send(new)
        before = self.book.read_bytes()
        self.run_tool("import", self.other, "--dry-run")
        self.assertEqual(before, self.book.read_bytes())
        self.run_tool("import", self.other)
        self.assertEqual(tool.read(self.book), [self.template, new])
        edit = dict(self.template, lines=list(reversed(self.template["lines"])))
        self.send(edit)
        with self.assertRaises(ValueError):
            self.run_tool("import", self.other)
        self.run_tool("import", self.other, "--replace")
        self.assertEqual(tool.read(self.book), [edit, new])

    def test_review_is_explicit(self):
        reviewed = dict(self.template, status="approved")
        self.send(reviewed)
        with self.assertRaises(ValueError):
            self.run_tool("import", self.other, "--replace")
        self.assertEqual(tool.read(self.book), [self.template])
        self.run_tool("import", self.other, "--replace", "--reviewed")
        self.assertEqual(tool.read(self.book), [reviewed])
        self.send(dict(reviewed, lines=list(reversed(reviewed["lines"]))))
        with self.assertRaises(ValueError):
            self.run_tool("import", self.other, "--replace")

    def test_alternate_story_warning(self):
        self.send(*(dict(self.template, type="plot", trigger="level-1", id=k) for k in ("one", "two")))
        self.assertIn("Play uses one", self.run_tool("import", self.other, "--dry-run"))

    def test_reject_entire_bad_batch(self):
        before = self.book.read_bytes()
        new = dict(self.template, id="valid")
        for change in ({"id": "valid"}, {"id": "not a slug"}, {"lines": []}, {"extra": True},
                       {"type": "pair", "trigger": "rivalry"}, {"type": "plot", "trigger": "level-6"},
                       {"type": "situational", "trigger": "morning"}, {"status": "final"},
                       {"lines": [{"speaker": "stranger", "text": "?"}, *new["lines"]]},
                       {"lines": [{"speaker": "keeper", "text": " "}, *new["lines"]]}):
            with self.subTest(change=change):
                self.send(new, self.template | change)
                with self.assertRaises(ValueError):
                    self.run_tool("import", self.other, "--replace")
                self.assertEqual(before, self.book.read_bytes())
        for bad in ('{"version":1,"version":1,"dialogues":[]}', '{"version":true}', '{'):
            self.other.write_text(bad, encoding="utf-8")
            with self.assertRaises(ValueError):
                self.run_tool("import", self.other)
            self.assertEqual(before, self.book.read_bytes())

    def test_legacy_and_v2_narration(self):
        old = {k: v for k, v in self.template.items() if k != "choices"}
        old["lines"] = [line for line in old["lines"] if line["speaker"] != "narrator"]
        self.assertEqual(tool.validate({"version": 1, "dialogues": [old]}), [old])
        with self.assertRaises(ValueError):
            tool.validate({"version": 1, "dialogues": [self.template]})
        old["lines"].append(dict(speaker="narrator", text="…"))
        with self.assertRaises(ValueError):
            tool.validate({"version": 1, "dialogues": [old]})
        self.assertEqual(tool.validate({"version": 2, "dialogues": [old]}), [old])
        md = tool.transcript([self.template])
        for option in self.template["choices"]:
            self.assertIn(f"**Elsbeth** — {option['text']}", md)
            for line in option["lines"]:
                if line["speaker"] == "narrator":
                    self.assertIn(f"*{line['text']}*", md)

    def test_invalid_choices_leave_book_untouched(self):
        first, second = self.template["choices"]
        before = self.book.read_bytes()
        for choices in (None, [], [first], [first, first], [first, dict(first, text=first["text"]+" ")],
                        [first, dict(second, lines=[])], [first, dict(second, text=" ")],
                        [first, dict(second, lines=[dict(speaker="cleric", text="Wrong speaker")])],
                        [first, dict(second, choices=[first, second])]):
            with self.subTest(choices=choices):
                self.send(dict(self.template, choices=choices))
                with self.assertRaises(ValueError):
                    self.run_tool("import", self.other, "--replace")
                self.assertEqual(before, self.book.read_bytes())
        pair = next(s for s in tool.read(tool.BOOK) if s["type"] == "pair")
        with self.assertRaises(ValueError):
            tool.encode([dict(pair, choices=[first, second])])

    def test_pair_collision_across_files(self):
        pair = next(s for s in tool.read(tool.BOOK) if s["type"] == "pair")
        self.send(pair)
        self.run_tool("import", self.other)
        self.send(dict(pair, id="reversed", lines=list(reversed(pair["lines"]))))
        with self.assertRaisesRegex(ValueError, "repeats a pair"):
            self.run_tool("import", self.other)


class PackTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.pack = self.root / "personas/pack.json"
        self.generated = self.root / "personas.json"
        self.scenes = self.pack.parent / "scenes"
        self.scenes.mkdir(parents=True)
        self.pack.write_bytes(tool.BOOK.read_bytes())
        self.incoming = self.root / "incoming.json"
        self.first = tool.read(Path(__file__).with_name("template.json"))[0]
        self.second = dict(self.first, id="a-second")
        self.paths = [self.scenes / "0010-juliana-one-dance.json", self.scenes / "0040-a-second.json"]
        for file, scene in zip(self.paths, (self.first, self.second)):
            file.write_text(json.dumps(scene))
        self.override = patch.object(tool, "BOOK", self.pack)
        self.override.start()
        self.addCleanup(self.override.stop)

    def cli(self, *args):
        messages = io.StringIO()
        with contextlib.redirect_stdout(messages):
            tool.main(list(map(str, args)))
        return messages.getvalue()

    def snapshot(self):
        return {p: p.read_bytes() for p in self.pack.parent.rglob("*") if p.is_file()}

    def test_no_build_required_and_no_op_roundtrip(self):
        before = self.snapshot()
        self.assertIn("2 exchanges", self.cli("check"))
        self.cli("export", self.incoming)
        self.assertEqual(tool.read(self.incoming), [self.first, self.second])
        self.assertIn("0 new, 0 edited", self.cli("import", self.incoming))
        self.assertEqual(self.snapshot(), before)
        self.assertFalse(self.generated.exists())

    def test_edit_and_append_in_input_order(self):
        self.generated.write_text("stale output")
        old = self.snapshot()
        edit = dict(self.first, lines=self.first["lines"] + [dict(speaker="narrator", text="Encore!")])
        new = [dict(self.first, id=slug) for slug in ("z-last", "a-first")]
        self.incoming.write_text(tool.encode([new[0], edit, new[1]]), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "exists"):
            self.cli("import", self.incoming)
        self.assertIn("2 new, 1 edited", self.cli("import", self.incoming, "--replace", "--dry-run"))
        self.assertEqual(self.snapshot(), old)
        self.cli("import", self.incoming, "--replace")
        self.assertEqual(tool.read(self.pack), [edit, self.second, *new])
        self.assertEqual(self.snapshot()[self.paths[1]], old[self.paths[1]])
        self.assertEqual(self.pack.read_bytes(), old[self.pack])
        self.assertEqual(self.generated.read_text(), "stale output")
        self.assertEqual(set(self.snapshot()) - set(old),
                         {self.scenes / "0050-z-last.json", self.scenes / "0060-a-first.json"})
        self.cli("export", self.root / "copy.json", "--id", edit["id"])
        self.assertEqual(tool.read(self.root / "copy.json"), [edit])

    def test_import_single_scene_and_review(self):
        review = dict(self.second, status="approved")
        self.incoming.write_text(json.dumps(review))
        self.assertIn("1 exchange,", self.cli("check", self.incoming))
        with self.assertRaisesRegex(ValueError, "owner review"):
            self.cli("import", self.incoming, "--replace")
        self.cli("import", self.incoming, "--replace", "--reviewed")
        self.assertEqual(tool.read(self.paths[1]), [review])

    def test_reject_writing_generated_book(self):
        with self.assertRaisesRegex(ValueError, "generated"):
            self.cli("export", self.generated)
        self.generated.write_text(tool.encode([self.first]), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "generated"):
            self.cli("--book", self.generated, "import", self.paths[1])
        self.assertEqual(tool.read(self.generated), [self.first])

    def test_no_export_into_active_scene_folder(self):
        before = self.snapshot()
        with self.assertRaisesRegex(ValueError, "outside"):
            self.cli("export", self.scenes / "incoming.json")
        self.assertEqual(self.snapshot(), before)

    def test_standalone_book_can_be_named_pack(self):
        book = self.root / "pack.json"
        book.write_text(tool.encode([self.first]), encoding="utf-8")
        self.cli("--book", book, "export", self.incoming)
        self.assertEqual(tool.read(self.incoming), [self.first])

    def test_explicit_split_copy_and_legacy_input(self):
        legacy = {key: value for key, value in self.first.items() if key != "choices"}
        legacy["id"] = "old-import"
        self.incoming.write_text(json.dumps({"version": 1, "dialogues": [legacy]}))
        with patch.object(tool, "BOOK", self.root / "missing/pack.json"):
            self.cli("--book", self.pack, "import", self.incoming)
            self.assertEqual(tool.read(self.pack), [self.first, self.second, legacy])

    def test_bad_pack_never_falls_back_to_output(self):
        self.generated.write_text(tool.encode([self.first]), encoding="utf-8")
        for invalid in [json.dumps(self.first), '{"id":"bad","id":"worse"}',
                        json.dumps(dict(self.second, lines=[])), json.dumps(dict(self.second, id="renamed"))]:
            with self.subTest(invalid=invalid):
                self.paths[1].write_text(invalid)
                before = self.snapshot()
                with self.assertRaises(ValueError):
                    self.cli("import", self.paths[0])
                self.assertEqual(self.snapshot(), before)

    def test_invalid_batch_cannot_overwrite_existing_scene(self):
        self.incoming.write_text(json.dumps({"version": 2, "dialogues": [
            dict(self.second, lines=self.first["lines"][::-1]), dict(self.first, id="bad", choices=[])]}))
        before = self.snapshot()
        with self.assertRaises(ValueError):
            self.cli("import", self.incoming, "--replace")
        self.assertEqual(self.snapshot(), before)

    def test_failed_install_restores_original_files(self):
        self.incoming.write_text(tool.encode([dict(self.first, lines=self.first["lines"][::-1]),
                                               dict(self.first, id="new"), dict(self.first, id="last")]),
                                 encoding="utf-8")
        before = self.snapshot()
        replace = tool.os.replace

        def fail_last(src, dst):
            if dst.name == "0060-last.json":
                raise OSError("test error")
            replace(src, dst)

        with patch.object(tool.os, "replace", fail_last), self.assertRaisesRegex(OSError, "test error"):
            self.cli("import", self.incoming, "--replace")
        self.assertEqual(self.snapshot(), before)


if __name__ == "__main__":
    unittest.main()

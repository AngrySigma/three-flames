import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest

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
        self.book.write_bytes(tool.BOOK.read_bytes())
        self.run_tool("export", self.other)
        self.assertEqual(tool.read(self.other), tool.read(self.book))
        before = self.book.read_bytes()
        self.run_tool("import", self.other)
        self.assertEqual(self.book.read_bytes(), before)
        with self.assertRaises(FileExistsError):
            self.run_tool("export", self.other)

    def test_filter_and_transcript(self):
        self.book.write_bytes(tool.BOOK.read_bytes())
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


if __name__ == "__main__":
    unittest.main()

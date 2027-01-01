#!/usr/bin/env python3
"""Check, export or merge The Three Flames persona exchanges. Python 3.10+."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import sys
import tempfile

TOOLS = Path(__file__).resolve().parents[1]
BOOK = TOOLS.parent / "content/dialogue/personas/pack.json"
SCENES = "scenes/*.json"
NAMES = {"keeper": "Elsbeth", "fighter": "Katryne", "scholar": "Lorenzo",
         "specialist": "Juliana", "cleric": "Mogens"}
TRIGGERS = {"minor": ("any",), "situational": ("morning", "afternoon", "evening", "night"),
            "plot": tuple(f"level-{n}" for n in range(1, 6)), "pair": ("friendship", "rivalry")}
STATUSES = ("unfinished", "approved")


def unique_keys(items):
    result = {}
    for key, value in items:
        if key in result:
            raise ValueError(f"duplicate JSON key {key!r}")
        result[key] = value
    return result


def fields(obj, keys, where):
    if not isinstance(obj, dict) or set(obj) != set(keys.split()):
        raise ValueError(f"{where} requires exactly these fields: {keys}")


def speakers(scene):
    return frozenset(line["speaker"] for line in scene["lines"] if line["speaker"] != "narrator")


def check_text(text, where):
    if not isinstance(text, str) or not text.strip():
        raise ValueError(f"{where} needs text")
    text.encode("utf-8")


def check_lines(lines, allowed, where):
    if not isinstance(lines, list) or not lines:
        raise ValueError(f"{where} needs a nonempty array of lines")
    for j, line in enumerate(lines, 1):
        label = f"{where} line {j}"
        fields(line, "speaker text", label)
        if not isinstance(line["speaker"], str) or line["speaker"] not in allowed:
            raise ValueError(f"{label} has an unexpected speaker")
        check_text(line["text"], label)


def check_choices(scene, cast):
    key, choices = scene["id"], scene["choices"]
    if scene["type"] == "pair" or not isinstance(choices, list) or len(choices) < 2:
        raise ValueError(f"{key} needs at least two keeper replies and cannot be a pair")
    seen = set()
    for i, choice in enumerate(choices, 1):
        label = f"{key} reply {i}"
        fields(choice, "text lines", label)
        check_text(choice["text"], label)
        text = choice["text"].strip()
        if text in seen:
            raise ValueError(f"{label} repeats a reply")
        seen.add(text)
        check_lines(choice["lines"], cast | {"narrator"}, label)


def validate(book):
    fields(book, "version dialogues", "file")
    if type(book["version"]) is not int or book["version"] not in (1, 2):
        raise ValueError("version must be the integer 1 or 2")
    if not isinstance(book["dialogues"], list) or not book["dialogues"]:
        raise ValueError("dialogues must be a nonempty array")
    ids, pairs = set(), set()
    for i, scene in enumerate(book["dialogues"], 1):
        keys = "id status type trigger lines"
        if book["version"] == 2 and isinstance(scene, dict) and "choices" in scene:
            keys += " choices"
        fields(scene, keys, f"dialogue {i}")
        key, kind = scene["id"], scene["type"]
        if not isinstance(key, str) or not re.fullmatch(r"[a-z0-9]+(-[a-z0-9]+)*", key):
            raise ValueError(f"dialogue {i} needs a lowercase slug as id")
        if key in ids:
            raise ValueError(f"duplicate dialogue id {key}")
        ids.add(key)
        if scene["status"] not in STATUSES:
            raise ValueError(f"{key} needs status unfinished or approved")
        if not isinstance(kind, str) or kind not in TRIGGERS or scene["trigger"] not in TRIGGERS[kind]:
            raise ValueError(f"{key} has an unknown type or incompatible trigger")
        allowed = set(NAMES) | ({"narrator"} if book["version"] == 2 else set())
        check_lines(scene["lines"], allowed, key)
        cast = speakers(scene)
        if len(cast) != 2 or ("keeper" in cast) != (kind != "pair"):
            raise ValueError(f"{key} needs two adventurers for pair or keeper and one adventurer otherwise")
        if "choices" in scene:
            check_choices(scene, cast)
        if kind == "pair":
            if cast in pairs:
                raise ValueError(f"{key} repeats a pair already in this file")
            pairs.add(cast)
    return book["dialogues"]


def load_book(path, *, allow_scene=False):
    """Return scenes and, for a split book, their ordered source paths."""
    try:
        doc = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_keys)
        if allow_scene and isinstance(doc, dict) and "id" in doc:
            doc = {"version": 2, "dialogues": [doc]}
        if path == BOOK or (path.name == "pack.json" and isinstance(doc, dict)
                            and isinstance(doc.get("dialogues"), dict)):
            if doc != {"version": 2, "dialogues": {"$list": SCENES}}:
                raise ValueError(f"expected a version 2 $list of {SCENES}")
            # Only the pack needs the shared assembler. Standalone writing kits
            # can still check, merge and export ordinary JSON with --book.
            sys.path.insert(0, str(TOOLS))
            try:
                from content import assemble
            except ImportError as error:
                raise ValueError("Editing a split book requires tools/content.py") from error
            finally:
                sys.path.pop(0)
            rows = validate(assemble(path))
            files = sorted(path.parent.glob(SCENES))
            for file, scene in zip(files, rows, strict=True):
                number, _, slug = file.stem.partition("-")
                if not re.fullmatch(r"[0-9]{4}", number) or slug != scene["id"]:
                    raise ValueError(f"{file.name} must be named NNNN-{scene['id']}.json")
            return rows, files
        return validate(doc), None
    except ValueError as error:
        raise ValueError(f"{path}: {error}") from error


def read(path):
    return load_book(path, allow_scene=True)[0]


def encode(scenes):
    doc = {"version": 2, "dialogues": scenes}
    validate(doc)
    return json.dumps(doc, ensure_ascii=False, indent=2) + "\n"


def merge(current, incoming, replace=False, reviewed=False):
    by_id = {scene["id"]: scene for scene in current}
    added = changed = 0
    for scene in incoming:
        key = scene["id"]
        old = by_id.get(key)
        if old == scene:
            continue
        if old is not None:
            if not replace:
                raise ValueError(f"{key} exists. Use --replace to edit existing dialogue.")
            if (speakers(old) != speakers(scene) or old["type"] != scene["type"]
                    or old["trigger"] != scene["trigger"]):
                raise ValueError(f"{key} changed speakers, type or trigger. Use a new id for a new scene.")
        if scene["status"] == "approved" and not reviewed:
            raise ValueError(f"{key} needs owner review. Set status to unfinished or confirm with --reviewed.")
        by_id[key] = scene
        if old is None:
            added += 1
        else:
            changed += 1
    result = list(by_id.values())
    validate({"version": 2, "dialogues": result})
    return result, added, changed


def check_destination(path):
    target = path.resolve()
    if target == BOOK.parent.with_suffix(".json").resolve() or (
            target.suffix == ".json" and (target.with_suffix("") / "pack.json").is_file()):
        raise ValueError(f"{path} is generated by the build. Omit --book to edit the source scenes.")


def changes(path, files, current, merged):
    if files is None:
        return {path: encode(merged)} if merged != current else {}

    # merge() preserves positions and appends new IDs in input order.
    result = {}
    number = int(files[-1].name[:4])
    for index, scene in enumerate(merged):
        if index < len(files):
            if current[index] == scene:
                continue
            target = files[index]
        else:
            number += 10
            if number > 9999:
                raise ValueError("No four-digit scene numbers left. Renumber scenes before importing.")
            target = files[-1].parent / f"{number:04d}-{scene['id']}.json"
            if target.exists() or target.is_symlink():
                raise ValueError(f"{target} already exists")
        result[target] = json.dumps(scene, ensure_ascii=False, indent=2) + "\n"
    return result


def write_batch(updates):
    """Stage in the same directory and undo completed replacements on failure."""
    if not updates:
        return
    with tempfile.TemporaryDirectory(dir=next(iter(updates)).parent) as folder:
        staged = []
        for i, (path, data) in enumerate(updates.items()):
            temp = Path(folder) / f"{i}.new"
            temp.write_text(data, encoding="utf-8", newline="\n")
            backup = None
            if path.exists():
                backup = Path(folder) / f"{i}.old"
                shutil.copy2(path, backup)
                temp.chmod(path.stat().st_mode & 0o777)
            staged.append((path, temp, backup))
        written = []
        try:
            for path, temp, backup in staged:
                os.replace(temp, path)
                written.append((path, backup))
        except OSError:
            for path, backup in reversed(written):
                if backup is None:
                    path.unlink()
                else:
                    os.replace(backup, path)
            raise


def warn_alternatives(rows):
    first = {}
    for scene in rows:
        if scene["type"] == "plot":
            slot = speakers(scene), scene["trigger"]
            active = first.setdefault(slot, scene["id"])
            if active != scene["id"]:
                print(f"Warning: {scene['id']} is an alternate draft. Play uses {active} for this level.",
                      file=sys.stderr)


def line_count(scenes):
    return sum(len(s["lines"]) + sum(1 + len(c["lines"]) for c in s.get("choices", []))
               for s in scenes)


def formatted(line):
    if line["speaker"] == "narrator":
        return f"*{line['text']}*"
    return f"**{NAMES[line['speaker']]}** — {line['text']}"


def transcript(scenes):
    rows = ["# The Three Flames · Persona conversations", ""]
    for scene in scenes:
        rows.extend([f"## {scene['id']}", "",
                     f"{scene['status']} · {scene['type']} · {scene['trigger']}", ""])
        for line in scene["lines"]:
            rows.extend([formatted(line), ""])
        for i, choice in enumerate(scene.get("choices", []), 1):
            rows.extend([f"### Reply {i}", "", f"**Elsbeth** — {choice['text']}", ""])
            for line in choice["lines"]:
                rows.extend([formatted(line), ""])
    return "\n".join(rows)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--book", type=Path, default=BOOK, help="use a standalone book or another persona pack.json")
    actions = parser.add_subparsers(dest="action", required=True)
    check = actions.add_parser("check", help="validate the source pack, a book or one scene")
    check.add_argument("file", nargs="?", type=Path)
    export = actions.add_parser("export", help="write a new JSON file, optionally filtered")
    export.add_argument("file", type=Path)
    export.add_argument("--speaker", choices=NAMES)
    export.add_argument("--type", choices=TRIGGERS)
    export.add_argument("--status", choices=STATUSES)
    export.add_argument("--id")
    export.add_argument("--markdown", action="store_true", help="readable review copy, not for import")
    load = actions.add_parser("import", help="merge by id without deleting other exchanges")
    load.add_argument("file", type=Path)
    load.add_argument("--replace", action="store_true", help="allow edits to existing ids")
    load.add_argument("--reviewed", action="store_true", help="allow explicit approved statuses after owner review")
    load.add_argument("--dry-run", action="store_true", help="validate the merge without writing")
    args = parser.parse_args(argv)
    if args.action == "check":
        rows = read(args.file or args.book)
        warn_alternatives(rows)
        noun = "exchange" if len(rows) == 1 else "exchanges"
        print(f"Valid: {len(rows)} {noun}, {line_count(rows)} lines including all branches")
        return
    check_destination(args.file if args.action == "export" else args.book)
    rows, files = load_book(args.book)
    if args.action == "export":
        target = args.file.resolve()
        if target.is_relative_to(BOOK.parent.resolve()) or (files and target.is_relative_to(args.book.parent.resolve())):
            raise ValueError(f"Export outside the source pack to avoid adding {args.file.name} to the game.")
        selected = [s for s in rows if (not args.speaker or args.speaker in speakers(s))
                    and all(getattr(args, key) in (None, s[key]) for key in ("type", "status", "id"))]
        if not selected:
            raise ValueError("no matching exchanges")
        data = transcript(selected) if args.markdown else encode(selected)
        with args.file.open("x", encoding="utf-8") as out:
            out.write(data)
        print(f"Exported {len(selected)} exchanges to {args.file}")
    else:
        merged, added, changed = merge(rows, read(args.file), args.replace, args.reviewed)
        warn_alternatives(merged)
        updates = changes(args.book, files, rows, merged)
        for path in updates:
            print(f"{'Would write' if args.dry_run else 'Writing'} {path}")
        if not args.dry_run:
            write_batch(updates)
        print(f"{'Preview' if args.dry_run else 'Import'}: {added} new, {changed} edited, {len(merged)} total")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RecursionError) as error:
        sys.exit(f"Dialogue error: {error}")

#!/usr/bin/env python3
"""Assemble editable JSON packs into the campaign's existing resource paths."""
import argparse
import json
import math
import os
from pathlib import Path, PureWindowsPath
import stat
import sys
import tempfile
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[1] / "content"
DIRECTIVES = {"$include", "$list", "$concat"}


def _unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON key {key!r}")
        result[key] = value
    return result


def _finite(text):
    number = float(text)
    if not math.isfinite(number):
        raise ValueError(f"invalid JSON number {text}")
    return number


def _regular(path):
    """Reject links, Windows junctions and special files before reading."""
    info = path.lstat()
    if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise ValueError(f"{path}: symlinks and junctions are not allowed")
    if not (stat.S_ISDIR(info.st_mode) or stat.S_ISREG(info.st_mode)):
        raise ValueError(f"{path}: expected a regular file or directory")
    return stat.S_ISDIR(info.st_mode)


def _files(root):
    _regular(root)

    def walk(directory):
        for path in directory.iterdir():
            if _regular(path):
                yield from walk(path)
            elif path.suffix.lower() == ".json":
                yield path

    yield from walk(root)


def _matches(source, op, pattern, files):
    # Forward slashes only. Reject drive names and alternate streams on every OS.
    if (not isinstance(pattern, str) or not pattern.endswith(".json")
            or any(c in pattern for c in ("\\", ":", "\0"))
            or any(not part or part.endswith((".", " ")) or PureWindowsPath(part).is_reserved()
                   or ("**" in part and part != "**")
                   for part in pattern.split("/"))):
        raise ValueError(f"{source}: unsafe {op} path {pattern!r}")
    if op == "$include":
        path = source.parent / pattern
        if path not in files:
            raise ValueError(f"{source}: missing include {pattern!r}")
        return [path]
    matches = sorted(source.parent.glob(pattern), key=lambda p: p.as_posix())
    if not matches or any(path not in files for path in matches):
        raise ValueError(f"{source}: {op} needs matching JSON files for {pattern!r}")
    return matches


def _check_ids(value, sources, field=""):
    if isinstance(value, dict):
        for key, child in value.items():
            _check_ids(child, sources, key)
    elif isinstance(value, list):
        seen = {}
        for i, row in enumerate(value):
            # Effect IDs name targets. Several effects may address the same object.
            if field != "effects" and isinstance(row, dict) and "id" in row:
                source = sources[id(row)]
                key = row["id"]
                if not isinstance(key, str) or not key.strip():
                    raise ValueError(f"{source}: invalid id in {field}[{i}]")
                if key in seen:
                    raise ValueError(f"{source}: duplicate id {key!r} in {field}[{i}], first in {seen[key]}")
                seen[key] = source
            _check_ids(row, sources)


def _read_json(path):
    try:
        text = path.read_text(encoding="utf-8-sig")
        raw = json.loads(text, object_pairs_hook=_unique, parse_float=_finite, parse_constant=_finite)
        if "\\u" in text:
            # The decoder accepts unpaired surrogate escapes that cannot be emitted as UTF-8.
            json.dumps(raw, ensure_ascii=False).encode("utf-8")
        return raw
    except (ValueError, RecursionError) as exc:
        raise ValueError(f"{path}: {exc}") from exc


def assemble(index: Path):
    """Expand one pack in memory. Paths are relative to the file declaring them."""
    index = Path(index)
    files = set()
    cache = {}
    active = []
    sources = {}

    def read(path):
        if path in active:
            raise ValueError("include cycle: " + " -> ".join(map(str, [*active, path])))
        if path not in cache:
            active.append(path)
            cache[path] = expand(_read_json(path), path)
            active.pop()
        return cache[path]

    def expand(node, source):
        if isinstance(node, list):
            return [expand(item, source) for item in node]
        if not isinstance(node, dict):
            return node
        if not any(key.startswith("$") for key in node):
            result = {key: expand(value, source) for key, value in node.items()}
            if "id" in result:
                sources[id(result)] = source
            return result
        if len(node) != 1 or next(iter(node)) not in DIRECTIVES:
            raise ValueError(f"{source}: unknown or mixed directive {list(node)}")
        op, pattern = next(iter(node.items()))
        paths = _matches(source, op, pattern, files)
        if op == "$include":
            return read(paths[0])
        if op == "$list":
            return [read(path) for path in paths]
        result = []
        for path in paths:
            group = read(path)
            if not isinstance(group, list):
                raise ValueError(f"{path}: $concat in {source} requires an array")
            result.extend(group)
        return result

    try:
        files.update(_files(index.parent))
        if index not in files:
            raise ValueError(f"{index}: missing pack index")
        result = read(index)
        unused = files.difference(cache)
        if unused:
            raise ValueError(f"{index}: orphan JSON file {min(unused)}")
        _check_ids(result, sources)
        return result
    except (OSError, RecursionError) as exc:
        raise ValueError(f"{index}: {exc}") from exc


def _write(path, data):
    if path.exists() and path.read_bytes() == data:
        return False
    temp = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    try:
        with temp:
            temp.write(data)
        os.replace(temp.name, path)
    finally:
        Path(temp.name).unlink(missing_ok=True)
    return True


def _search_text(text):
    return text.casefold().replace("’", "'").replace("“", '"').replace("”", '"')


def _check_targets(root, outputs):
    """Only build registered campaign books. Never overwrite a standalone table."""
    root = root.resolve()
    folder = ROOT if root.is_relative_to(ROOT) else root
    manifest = folder / "CampaignContent.props"
    if not manifest.is_file():
        return  # Standalone pack, outside a game checkout.
    try:
        project = ET.parse(manifest)
    except ET.ParseError as exc:
        raise ValueError(f"{manifest}: {exc}") from exc
    targets = {folder / item.removeprefix("$(MSBuildThisFileDirectory)")
               for entry in project.findall(".//CampaignFile[@Generated='true']")
               for item in entry.attrib["Include"].split(";")}
    for path in outputs:
        if path.resolve() not in targets:
            raise ValueError(f"{outputs[path]}: unregistered output {path}, see {manifest}")
    for path in sorted(targets):
        if path.is_relative_to(root) and not path.with_suffix("").joinpath("pack.json").is_file():
            raise ValueError(f"{path.with_suffix('') / 'pack.json'}: missing campaign source")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["check", "build", "list", "find"])
    parser.add_argument("substring", nargs="?", help="source path for list or words to find in the game")
    parser.add_argument("--root", type=Path, default=ROOT, help="content directory")
    args = parser.parse_intermixed_args(argv)
    if args.substring and args.command not in ("list", "find"):
        parser.error("only list and find take a substring")
    if args.command == "find" and not (args.substring or "").strip():
        parser.error("find needs a word, ID or line of text")
    try:
        files = set(_files(args.root))
        # Inside a pack, even another pack.json is a source fragment, never a build target.
        indexes = sorted(p for p in files if p.name == "pack.json" and
                         not any(parent / "pack.json" in files for parent in p.parent.parents))
        outputs = {index.parent.parent / (index.parent.name + ".json"): index for index in indexes}
        for output, index in outputs.items():
            if index.parent == args.root:
                raise ValueError(f"{index}: pack must be in its own directory below the content root")
            if output.is_dir():
                raise ValueError(f"{output}: expected an output file")
        sources = files.difference(outputs)
        if args.command in ("find", "list"):
            query = _search_text(args.substring or "")
            for path in sorted(sources):
                if args.command == "find":
                    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
                        if query in _search_text(line):
                            print(f"{path}:{number}: {line.strip()}")
                elif query in _search_text(path.relative_to(args.root).as_posix()):
                    print(path)
            return 0
        _check_targets(args.root, outputs)
        if not indexes:
            raise ValueError(f"{args.root}: no pack.json files found")
        # Direct resources (classes, town settings, etc.) bypass pack assembly.
        roots = {index.parent for index in indexes}
        for path in sorted(sources):
            if roots.isdisjoint(path.parents):
                _read_json(path)
        # Do not publish even the first output until every input has passed.
        pending = {}
        for output, index in outputs.items():
            book = assemble(index)
            text = json.dumps(book, ensure_ascii=False, indent=2, allow_nan=False)
            pending[output] = (text + "\n").encode("utf-8")
        changed = 0
        if args.command == "build":
            for output, data in pending.items():
                changed += _write(output, data)
        print(f"Checked {len(indexes)} packs, updated {changed} files.")
        return 0
    except (ValueError, OSError) as exc:
        print(f"content: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())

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


def _files(root):
    _regular(root)
    for path in sorted(root.iterdir()):
        if path.is_dir() and not path.is_symlink():
            yield from _files(path)
        else:
            _regular(path)
            if path.suffix.lower() == ".json":
                yield path


def _matches(source, op, pattern, files):
    # Forward slashes only. Reject drive names and alternate streams on every OS.
    if (not isinstance(pattern, str) or not pattern.endswith(".json")
            or any(c in pattern for c in ("\\", ":", "\0"))
            or any(not part or part.endswith((".", " ")) or PureWindowsPath(part).is_reserved()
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


def _check_ids(value, source, field=""):
    if isinstance(value, dict):
        for key, child in value.items():
            _check_ids(child, source, key)
    elif isinstance(value, list):
        seen = set()
        for i, row in enumerate(value):
            # Effect IDs name targets. Several effects may address the same object.
            if field != "effects" and isinstance(row, dict) and "id" in row:
                key = row["id"]
                if not isinstance(key, str) or not key.strip():
                    raise ValueError(f"{source}: invalid id in {field}[{i}]")
                if key in seen:
                    raise ValueError(f"{source}: duplicate id {key!r} in {field}[{i}]")
                seen.add(key)
            _check_ids(row, source)


def assemble(index: Path):
    """Expand one pack in memory. Paths are relative to the file declaring them."""
    index = Path(index)
    files = set()
    cache = {}
    active = []

    def read(path):
        if path in active:
            raise ValueError("include cycle: " + " -> ".join(map(str, [*active, path])))
        if path not in cache:
            active.append(path)
            try:
                raw = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=_unique,
                                 parse_float=_finite, parse_constant=_finite)
            except ValueError as exc:
                raise ValueError(f"{path}: {exc}") from exc
            cache[path] = expand(raw, path)
            active.pop()
        return cache[path]

    def expand(node, source):
        if isinstance(node, list):
            return [expand(item, source) for item in node]
        if not isinstance(node, dict):
            return node
        if not any(key.startswith("$") for key in node):
            return {key: expand(value, source) for key, value in node.items()}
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
        _check_ids(result, index)
        return result
    except (OSError, RecursionError) as exc:
        raise ValueError(f"{index}: {exc}") from exc


def _write(path, data):
    if path.exists() and path.read_bytes() == data:
        return False
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as temp:
        try:
            temp.write(data)
            temp.close()
            os.replace(temp.name, path)
        finally:
            Path(temp.name).unlink(missing_ok=True)
    return True


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["check", "build", "list"])
    parser.add_argument("substring", nargs="?", help="filter source paths for list")
    parser.add_argument("--root", type=Path, default=ROOT, help="content directory")
    args = parser.parse_args(argv)
    if args.substring and args.command != "list":
        parser.error("only list takes a substring")
    try:
        files = set(_files(args.root))
        indexes = sorted(p for p in files if p.name == "pack.json")
        outputs = {index.parent.parent / (index.parent.name + ".json"): index for index in indexes}
        for output, index in outputs.items():
            if index.parent == args.root or any(p / "pack.json" in files for p in index.parent.parents):
                raise ValueError(f"{index}: pack must be in its own directory below the content root")
            if output.is_dir():
                raise ValueError(f"{output}: expected an output file")
        if args.command == "list":
            for path in sorted(files.difference(outputs)):
                if (args.substring or "").casefold() in path.relative_to(args.root).as_posix().casefold():
                    print(path)
            return 0
        if not indexes:
            raise ValueError(f"{args.root}: no pack.json files found")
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

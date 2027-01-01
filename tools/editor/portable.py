#!/usr/bin/env python3
"""Package a standalone, editable copy of The Three Flames content."""
import argparse
import hashlib
from pathlib import Path, PureWindowsPath
import sys
import zipfile

if __package__:
    from . import assets, editor, store
else:
    import assets
    import editor
    import store


ROOT = Path(__file__).resolve().parents[2]
FOLDER = "Three-Flames-Editor"
RUNTIME = (
    "tools/editor/assets.py", "tools/editor/editor.py", "tools/editor/store.py",
    "tools/content.py", "tools/dialogue/dialogue.py", "content/CampaignContent.props",
)
WINDOWS = r"""@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
where py >nul 2>nul
if errorlevel 1 (
    python -B tools\editor\editor.py
) else (
    py -3 -B tools\editor\editor.py
)
if errorlevel 1 pause
popd
"""
LINUX = """#!/bin/sh
set -e
CDPATH='' cd -- "$(dirname -- "$0")"
exec python3 -B tools/editor/editor.py
"""


def sources():
    """Keep resource paths intact. Never sweep a whole checkout or a generated book."""
    files = {ROOT / name for name in RUNTIME}
    files.update(editor.public_files().values())
    files.update(assets.files().values())
    guide = ROOT / "tools/editor/README.md"
    files.add(guide)
    records = {editor.CONTENT / row["path"]: row["base"]
               for row in store.snapshot(editor.CONTENT)["files"]}
    files.update(records)
    for path in sorted(files):
        name = path.relative_to(ROOT).as_posix()
        if path.resolve() != path or not path.is_file():
            raise ValueError(f"Expected a regular file: {name}")
        data = path.read_bytes()
        if path in records and hashlib.sha256(data).hexdigest() != records[path]:
            raise ValueError(f"Source changed while packaging: {name}")
        yield "README.md" if path == guide else name, data


def package(dest):
    if dest.suffix.lower() != ".zip":
        raise ValueError("Choose a new .zip file")
    entries = [
        ("Start Editor.cmd", WINDOWS.replace("\n", "\r\n").encode()),
        ("Start Editor.sh", LINUX.encode()),
        *sources(),
    ]
    seen = set()
    for name, _ in entries:
        if (name.casefold() in seen or "\\" in name or ":" in name or ".." in Path(name).parts
                or any(part.endswith((" ", ".")) or PureWindowsPath(part).is_reserved()
                       for part in Path(name).parts)):
            raise ValueError(f"Unsafe or duplicate ZIP path: {name}")
        seen.add(name.casefold())
    with zipfile.ZipFile(dest, "x") as archive:
        for name, data in entries:
            entry = zipfile.ZipInfo(f"{FOLDER}/{name}")
            entry.create_system = 3
            entry.external_attr = (0o100755 if name.endswith(".sh") else 0o100644) << 16
            archive.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dest", type=Path, help="new ZIP file")
    args = parser.parse_args()
    try:
        package(args.dest)
    except (OSError, ValueError) as exc:
        print(f"portable: {exc}", file=sys.stderr)
        return 1
    print(f"Created {args.dest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

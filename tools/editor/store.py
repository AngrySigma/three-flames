"""Source snapshots and validated, all-or-rollback edits for the content editor."""
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import threading

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
try:
    import content
    from dialogue import dialogue
finally:
    sys.path.pop(0)

PERSONAS = "dialogue/personas/pack.json"
SCENE = re.compile(r"dialogue/personas/scenes/[0-9]{4}-([a-z0-9]+(?:-[a-z0-9]+)*)\.json")
_lock = threading.Lock()


def _sources(root):
    # Share the assembler's symlink checks, book exclusions and registered targets.
    paths = set(content._files(root))
    outputs = {p.parent.parent / (p.parent.name + ".json"): p for p in paths if p.name == "pack.json"
               and not any(parent / "pack.json" in paths for parent in p.parent.parents)}
    content._check_targets(root, outputs)
    return {p.relative_to(root).as_posix(): p.read_bytes() for p in paths.difference(outputs)}


def _value(path, data):
    try:
        value = json.loads(data.decode("utf-8-sig"), object_pairs_hook=content._unique,
                           parse_constant=content._finite, parse_float=content._finite)
        if not isinstance(value, (dict, list)):
            raise ValueError("expected an object or array")
        if b"\\u" in data:
            json.dumps(value, ensure_ascii=False).encode("utf-8")
        return value
    except (ValueError, RecursionError) as exc:
        raise ValueError(f"{path}: {exc}") from exc


def _snapshot(sources):
    return {"version": 1, "files": [
        {"path": path, "base": hashlib.sha256(data).hexdigest(), "value": _value(path, data)}
        for path, data in sorted(sources.items())]}


def snapshot(root: Path):
    """Return all authored JSON, hashing the exact bytes used for each value."""
    with _lock:
        try:
            return _snapshot(_sources(root))
        except (OSError, RecursionError) as exc:
            raise ValueError(str(exc)) from exc


def _preserve(old, new, where):
    if type(old) is not type(new):
        raise ValueError(f"{where}: keep the original value type")
    if isinstance(old, dict):
        if "id" in old and new.get("id") != old["id"]:
            raise ValueError(f"{where}: keep the existing id {old['id']!r}")
        for key in old.keys() & new.keys():
            # Effect IDs refer to targets and may legitimately repeat.
            if key != "effects":
                _preserve(old[key], new[key], f"{where}.{key}")
    elif isinstance(old, list):
        # Record arrays may be reordered. Dialogue lines and replies have no IDs.
        def records(rows):
            indexed = {}
            for row in rows:
                if isinstance(row, dict) and "id" in row:
                    key = row["id"]
                    if not isinstance(key, str) or not key or key in indexed:
                        raise ValueError(f"{where}: invalid or duplicate id {key!r}")
                    indexed[key] = row
            return indexed

        before, after = records(old), records(new)
        if before.keys() != after.keys():
            raise ValueError(f"{where}: keep existing record IDs")
        for key in before:
            _preserve(before[key], after[key], f"{where}[{key}]")
        if not before:
            for i, (a, b) in enumerate(zip(old, new)):
                _preserve(a, b, f"{where}[{i}]")


def _changes(sources, patch):
    if (not isinstance(patch, dict) or set(patch) != {"version", "changes"}
            or type(patch["version"]) is not int or patch["version"] != 1
            or not isinstance(patch["changes"], list)):
        raise ValueError("Expected a version 1 patch with a changes array")
    updates = {}
    seen = set()
    for row in patch["changes"]:
        if not isinstance(row, dict) or set(row) != {"path", "base", "value"}:
            raise ValueError("Each change needs exactly path, base and value")
        path, base, value = row["path"], row["base"], row["value"]
        if not isinstance(path, str) or path in seen:
            raise ValueError(f"Invalid or duplicate change path {path!r}")
        seen.add(path)
        try:
            data = (json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode()
        except (TypeError, ValueError, RecursionError) as exc:
            raise ValueError(f"{path}: invalid JSON value: {exc}") from exc
        if _value(path, data) != value:
            raise ValueError(f"{path}: expected a JSON value with string keys")
        if path in sources:
            raw = sources[path]
            if base != hashlib.sha256(raw).hexdigest():
                raise ValueError(f"{path}: stale base hash, reload before editing")
            old = _value(path, raw)
            _preserve(old, value, path)
            if old == value:
                continue  # Keep original whitespace, key order and line endings.
        else:
            match = SCENE.fullmatch(path)
            if (not match or base is not None or PERSONAS not in sources
                    or not isinstance(value, dict) or value.get("id") != match[1]):
                raise ValueError(f"{path}: unknown source or invalid new dialogue scene")
        updates[path] = data
    return updates


def _validate(root, sources):
    with tempfile.TemporaryDirectory() as folder:
        stage = Path(folder)
        for name, raw in sources.items():
            path = stage / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(raw)
        manifest = root / "CampaignContent.props"
        if manifest.is_file():
            (stage / manifest.name).write_bytes(manifest.read_bytes())
        result = subprocess.run([sys.executable, "-B", str(TOOLS / "content.py"), "check",
                                 "--root", str(stage)], capture_output=True, text=True)
        if result.returncode:
            raise ValueError(result.stderr.strip().replace(str(stage), "content"))
        if PERSONAS in sources:
            try:
                dialogue.load_book(stage / PERSONAS)
            except ValueError as exc:
                raise ValueError(str(exc).replace(str(stage), "content")) from exc


def apply(root: Path, patch, *, write=False):
    """Validate a complete candidate before making any change to live files."""
    if type(write) is not bool:
        raise ValueError("write must be a boolean")
    with _lock:
        try:
            sources = _sources(root)
            changes = _changes(sources, patch)
            candidate = {**sources, **changes}
            result = _snapshot(candidate)
            _validate(root, candidate)
            if write and changes:
                if _sources(root) != sources:
                    raise ValueError("Source files changed during validation, reload before editing")
                # The dialogue importer stages replacements and restores backups on error.
                dialogue.write_batch({root / name: raw.decode() for name, raw in changes.items()})
            return result
        except (OSError, RecursionError) as exc:
            raise ValueError(str(exc)) from exc

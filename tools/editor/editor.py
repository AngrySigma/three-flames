#!/usr/bin/env python3
"""Run the local content editor, export a static copy, or validate and apply patches."""

import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import secrets
import shutil
import sys
from urllib.parse import quote

if __package__:
    from . import assets, store
else:
    import assets
    import store


WEB = Path(__file__).resolve().parent / "web"
CONTENT = WEB.parents[2] / "content"
MAX_PATCH = 8 * 1024 * 1024
TYPES = {
    ".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8",
    ".js": "text/javascript; charset=utf-8", ".woff2": "font/woff2",
    ".ttf": "font/ttf", ".txt": "text/plain; charset=utf-8",
    ".png": "image/png", ".jpg": "image/jpeg", ".webp": "image/webp", ".svg": "image/svg+xml",
}


def encode(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode()


def read_patch(stream, length=None):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError(f"Duplicate key {key!r}")
            result[key] = value
        return result

    data = stream.read(MAX_PATCH + 1 if length is None else length)
    if len(data) > MAX_PATCH:
        raise ValueError("Patch exceeds 8 MiB")
    if length is not None and len(data) != length:
        raise ValueError("Incomplete patch")
    try:
        patch = json.loads(data.decode("utf-8"), object_pairs_hook=unique)
        encode(patch)  # Reject non-finite numbers and unpaired Unicode surrogates.
    except RecursionError as exc:
        raise ValueError("Patch nested too deeply") from exc
    return patch


def public_files():
    """Use the same explicit file map for local requests and static output."""
    files = {}
    for path in WEB.rglob("*"):
        name = path.relative_to(WEB)
        if any(part.startswith(".") for part in name.parts):
            continue
        if path.suffix in TYPES and path.is_file() and path.resolve() == path:
            files[name.as_posix()] = path
    if "index.html" not in files:
        raise ValueError("Missing web/index.html")
    for name, source in assets.files().items():
        if (not name or "\\" in name or ":" in name or Path(name).as_posix() != name
                or Path(name).is_absolute() or ".." in Path(name).parts
                or Path(name).suffix not in TYPES or not source.is_file()):
            raise ValueError(f"Invalid asset {name!r}")
        files["assets/" + name] = source
    return files


def export(dest):
    files = public_files()
    catalog = encode(store.snapshot(CONTENT))
    dest.mkdir(parents=True, exist_ok=True)
    if dest.is_symlink() or any(dest.iterdir()):
        raise ValueError(f"Use a new or empty output directory: {dest}")
    for name, source in files.items():
        target = dest / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
    (dest / "catalog.json").write_bytes(catalog)


class Handler(BaseHTTPRequestHandler):
    timeout = 15

    def send(self, code, body, mime="application/json; charset=utf-8"):
        self.send_response(code)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Cross-Origin-Resource-Policy", "same-origin")
        self.send_header("Content-Security-Policy",
                         "frame-ancestors 'none'; base-uri 'none'; script-src 'self'; connect-src 'self'")
        self.end_headers()
        self.wfile.write(body)

    def error(self, code, message):
        self.send(code, encode({"error": str(message)}))

    def local(self):
        if self.headers.get_all("Host") != [self.server.host]:
            self.error(403, "Invalid Host")
            return False
        if self.command == "POST" or "Origin" in self.headers:
            if self.headers.get_all("Origin") != [self.server.origin]:
                self.error(403, "Invalid Origin")
                return False
        return True

    def catalog(self, patch=None):
        try:
            if self.command == "POST":
                snapshot = store.apply(CONTENT, patch, write=True)
            else:
                snapshot = store.snapshot(CONTENT)
            body = encode(dict(snapshot, token=self.server.token))
        except (ValueError, OSError) as exc:
            return self.error(400, exc)
        self.send(200, body)

    def do_GET(self):
        if not self.local():
            return
        path = self.path.partition("?")[0]
        if path == "/catalog.json":
            return self.catalog()
        source = self.server.files.get("/index.html" if path == "/" else path)
        if not source or not source.is_file():
            return self.error(404, "Unknown file")
        self.send(200, source.read_bytes(), TYPES[source.suffix])

    def do_POST(self):
        if not self.local():
            return
        if self.path != "/apply":
            return self.error(404, "Unknown endpoint")
        if self.headers.get_all("X-Editor-Token") != [self.server.token]:
            return self.error(403, "Invalid editor token. Reload the page.")
        if (len(self.headers.get_all("Content-Type", [])) != 1
                or self.headers.get_content_type() != "application/json"):
            return self.error(415, "Expected application/json")
        lengths = self.headers.get_all("Content-Length", [])
        if ("Transfer-Encoding" in self.headers or len(lengths) != 1
                or not lengths[0].isascii() or not lengths[0].isdigit()):
            return self.error(400, "Expected a single Content-Length")
        if len(lengths[0]) > 8 or int(lengths[0]) > MAX_PATCH:
            return self.error(413, "Patch exceeds 8 MiB")
        try:
            patch = read_patch(self.rfile, int(lengths[0]))
        except (ValueError, OSError) as exc:
            return self.error(400, exc)
        self.catalog(patch)


class EditorServer(ThreadingHTTPServer):
    daemon_threads = False  # Finish pending edits on shutdown.

    def __init__(self, port):
        self.files = {"/" + quote(name): source for name, source in public_files().items()}
        self.token = secrets.token_urlsafe(32)
        super().__init__(("127.0.0.1", port), Handler)
        self.host = "127.0.0.1" + (f":{self.server_port}" if self.server_port != 80 else "")
        self.origin = "http://" + self.host


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command")
    serve = commands.add_parser("serve", help="run on 127.0.0.1 (default)")
    serve.add_argument("--port", type=int, default=8876)
    commands.add_parser("static", help="export into a new or empty directory").add_argument("dest", type=Path)
    for name, help_text in (("check", "validate without writing"), ("apply", "validate and write")):
        commands.add_parser(name, help=help_text).add_argument("patch", type=Path)

    args = parser.parse_args(argv)
    try:
        if args.command == "static":
            export(args.dest)
            print(f"Exported editor to {args.dest}")
        elif args.command in ("check", "apply"):
            with args.patch.open("rb") as stream:
                patch = read_patch(stream)
            write = args.command == "apply"
            store.apply(CONTENT, patch, write=write)
            print("Patch applied." if write else "Patch valid. No files written.")
        else:
            with EditorServer(getattr(args, "port", 8876)) as server:
                print(f"Open {server.origin}/ (Ctrl+C to stop)", flush=True)
                server.serve_forever()
    except KeyboardInterrupt:
        return 130
    except (ValueError, OSError, OverflowError) as exc:
        print(f"editor: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

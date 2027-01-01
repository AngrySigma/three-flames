"""Exercise the CLI and real loopback requests without writing campaign files."""

from contextlib import redirect_stderr, redirect_stdout
from http.client import HTTPConnection
from io import StringIO
import json
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch

if __package__:
    from . import editor
else:
    import editor


class EditorTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        web = self.root / "web"
        web.mkdir()
        (web / "index.html").write_bytes(b"home")
        (web / "app.js").write_bytes(b"module")
        (web / ".hidden.js").touch()
        (web / "private.py").touch()
        self.asset = self.root / "source.png"
        self.asset.write_bytes(b"portrait")
        self.mock(editor, "WEB", web)
        self.mock(editor.assets, "files", return_value={"keeper.png": self.asset})
        content = self.root / "content"
        self.mock(editor, "CONTENT", content)
        self.record = content / "pack" / "beds.json"
        self.record.parent.mkdir(parents=True)
        self.record.with_name("pack.json").write_bytes(b'{"$include":"beds.json"}')
        self.record.write_bytes(b'{"beds":4}')
        self.mock(editor.Handler, "log_message")

    def mock(self, *args, **kwargs):
        change = patch.object(*args, **kwargs)
        self.addCleanup(change.stop)
        return change.start()

    def edit(self, catalog):
        row = next(item for item in catalog["files"] if item["path"] == "pack/beds.json")
        return editor.encode({"version": 1, "changes": [row | {"value": {"beds": 5}}]})

    def start(self):
        self.server = editor.EditorServer(0)
        self.addCleanup(self.server.server_close)
        worker = threading.Thread(target=self.server.serve_forever, args=(0.01,))
        worker.start()
        self.addCleanup(worker.join)
        self.addCleanup(self.server.shutdown)
        self.assertEqual(self.server.server_address[0], "127.0.0.1")
        self.catalog = json.loads(self.request("GET", "/catalog.json", 200))
        self.headers = {"Origin": self.server.origin, "Content-Type": "application/json; charset=utf-8",
                        "X-Editor-Token": self.catalog["token"]}

    def request(self, method, path, status, body=None, headers=None):
        client = HTTPConnection(*self.server.server_address, timeout=3)
        try:
            client.request(method, path, body=body, headers=headers or {})
            response = client.getresponse()
            data = response.read()
            self.assertEqual(response.status, status, data[:150])
            if status >= 400:
                self.assertTrue(json.loads(data)["error"])
            return data
        finally:
            client.close()

    def test_static_exports_only_public_files_without_token(self):
        dest = self.root / "export"
        with redirect_stdout(StringIO()):
            self.assertEqual(editor.main(["static", str(dest)]), 0)
        self.assertEqual({p.relative_to(dest).as_posix() for p in dest.rglob("*") if p.is_file()},
                         {"index.html", "app.js", "assets/keeper.png", "catalog.json"})
        self.assertEqual(json.loads((dest / "catalog.json").read_bytes()), editor.store.snapshot(editor.CONTENT))
        self.assertEqual((dest / "assets/keeper.png").read_bytes(), b"portrait")
        with self.assertRaises(ValueError):
            editor.export(dest)
        editor.assets.files.return_value = {"../leak.png": self.asset}
        with self.assertRaises(ValueError):
            editor.export(self.root / "unsafe")

    def test_cli_write_only_on_apply(self):
        source = self.root / "edits.json"
        source.write_bytes(self.edit(editor.store.snapshot(editor.CONTENT)))
        with redirect_stdout(StringIO()), redirect_stderr(StringIO()):
            self.assertEqual(editor.main(["check", str(source)]), 0)
            self.assertEqual(self.record.read_bytes(), b'{"beds":4}')
            self.assertEqual(editor.main(["apply", str(source)]), 0)
            self.assertEqual(json.loads(self.record.read_bytes()), {"beds": 5})
            source.write_bytes(b'{"changes":[], "changes":[]}')
            self.assertEqual(editor.main(["apply", str(source)]), 1)

    def test_local_files_and_fresh_snapshot(self):
        self.start()
        self.assertEqual(self.request("GET", "/", 200), b"home")
        self.assertEqual(self.request("GET", "/app.js?v=1", 200), b"module")
        self.assertEqual(self.request("GET", "/assets/keeper.png", 200), b"portrait")
        for path in ("/../source.png", "/assets/%2e%2e/source.png", "/.hidden.js", "/private.py"):
            self.request("GET", path, 404)
        body = self.edit(self.catalog)
        result = json.loads(self.request("POST", "/apply", 200, body, self.headers))
        self.assertEqual(json.loads(self.record.read_bytes()), {"beds": 5})
        self.assertEqual(result, editor.store.snapshot(editor.CONTENT) | {"token": self.catalog["token"]})
        self.request("POST", "/apply", 400, body, self.headers)

    def test_host_origin_token_and_body_checks_precede_writes(self):
        self.start()
        apply = self.mock(editor.store, "apply")
        for key in ("Host", "Origin"):
            self.request("GET", "/catalog.json", 403, headers={key: "localhost"})
        for key in ("Origin", "X-Editor-Token"):
            missing = self.headers.copy()
            del missing[key]
            self.request("POST", "/apply", 403, b"{}", missing)
        for key in ("Host", "Origin", "X-Editor-Token"):
            self.request("POST", "/apply", 403, b"{}", self.headers | {key: "wrong"})
        self.request("POST", "/other", 404, b"{}", self.headers)
        for key, value, status in (("Content-Type", "text/plain", 415), ("Content-Length", "-1", 400),
                                   ("Transfer-Encoding", "chunked", 400),
                                   ("Content-Length", str(editor.MAX_PATCH + 1), 413)):
            self.request("POST", "/apply", status, b"{}", self.headers | {key: value})
        for body in (b'{', b'{"a":1,"a":2}', b'NaN', b'1e500', b'"\xff"', br'"\ud800"'):
            self.request("POST", "/apply", 400, body, self.headers)
        apply.assert_not_called()


if __name__ == "__main__":
    unittest.main()

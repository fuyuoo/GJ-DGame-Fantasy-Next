"""补丁只读 HTTP（Tools/BuildTools/Patch/patch-http.py）的缓存头：成功的版本文件长缓存，入口回源，错误响应不缓存。"""

from functools import partial
import http.client
import importlib.util
from http.server import ThreadingHTTPServer
from pathlib import Path
import tempfile
import threading
import unittest

from workflow_testing import REPO


def load_patch_http():
    path = REPO / "Tools/BuildTools/Patch/patch-http.py"
    spec = importlib.util.spec_from_file_location("workflow_test_patch_http", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class PatchHttpCacheTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        root = Path(self.tmp.name)
        (root / "qa/releases/r1").mkdir(parents=True)
        (root / "qa/releases/r1/package.bytes").write_bytes(b"patch")
        (root / "qa/entry.json").write_text("{}", encoding="utf-8")
        module = load_patch_http()

        class QuietHandler(module.PatchHandler):
            def log_message(self, *args):
                pass

        handler = partial(QuietHandler, directory=str(root))
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(5)
        self.tmp.cleanup()

    def get(self, path):
        connection = http.client.HTTPConnection("127.0.0.1", self.server.server_address[1], timeout=5)
        try:
            connection.request("GET", path)
            response = connection.getresponse()
            response.read()
            return response.status, response.getheader("Cache-Control")
        finally:
            connection.close()

    def test_release_file_is_cached_long(self):
        self.assertEqual(self.get("/qa/releases/r1/package.bytes"),
                         (200, "public, max-age=31536000, immutable"))

    def test_entry_is_revalidated(self):
        self.assertEqual(self.get("/qa/entry.json"), (200, "no-cache"))

    def test_missing_release_file_is_not_cached(self):
        self.assertEqual(self.get("/qa/releases/r1/missing.bytes"), (404, "no-store"))

    def test_missing_entry_and_hidden_files_are_not_cached(self):
        self.assertEqual(self.get("/other/entry.json"), (404, "no-store"))
        self.assertEqual(self.get("/qa/releases/r1/.hidden"), (404, "no-store"))
        self.assertEqual(self.get("/qa/releases/"), (404, "no-store"))


if __name__ == "__main__":
    unittest.main()

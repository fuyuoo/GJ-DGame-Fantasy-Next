#!/usr/bin/env python3
"""DGame 补丁只读 HTTP（Publish-AndroidPatch.ps1 -Action Serve 安装）。

只答 GET/HEAD，不列目录，不给隐藏文件和发布目录标记。入口 entry.json 每次回源（no-cache），
releases/ 下的版本文件不可变、长缓存；错误响应 no-store。完整性由签名清单保证，传输不加密。
"""
import argparse
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import unquote, urlsplit

MARKER = "dgame-patch-store.marker"


class PatchHandler(SimpleHTTPRequestHandler):
    def translate_path(self, path):
        parts = [part for part in unquote(urlsplit(path).path).split("/") if part]
        if any(part.startswith(".") or part == MARKER for part in parts):
            return "/nonexistent-dgame-patch"
        return super().translate_path(path)

    def list_directory(self, path):
        self.send_error(404)
        return None

    def send_response(self, code, message=None):
        self._status = code
        super().send_response(code, message)

    def end_headers(self):
        # 错误响应（如上传完成前访问的缺件 URL 回 404）一律不缓存，以免中间代理把缺件记一年。
        path = urlsplit(self.path).path
        if getattr(self, "_status", 200) >= 400:
            self.send_header("Cache-Control", "no-store")
        elif path.endswith("/entry.json"):
            self.send_header("Cache-Control", "no-cache")
        elif "/releases/" in path:
            self.send_header("Cache-Control", "public, max-age=31536000, immutable")
        super().end_headers()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True)
    parser.add_argument("--port", type=int, required=True)
    parser.add_argument("--bind", default="0.0.0.0")
    args = parser.parse_args()
    handler = lambda *a, **k: PatchHandler(*a, directory=args.root, **k)
    ThreadingHTTPServer((args.bind, args.port), handler).serve_forever()


if __name__ == "__main__":
    main()

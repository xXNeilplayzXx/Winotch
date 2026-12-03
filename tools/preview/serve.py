#!/usr/bin/env python3
"""Static server for the Winotch Classic preview, with a tiny PNG sink.

Run from anywhere:

    python3 tools/preview/serve.py

Then open http://127.0.0.1:8766/classic.html?scene=expanded

The page saves a scene by POSTing canvas.toDataURL('image/png') to
/save?name=<scene>; the decoded file lands in tools/preview/renders/<scene>.png.
"""

import base64
import http.server
import os
import socketserver

ROOT = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(ROOT, "renders")
PORT = int(os.environ.get("PREVIEW_PORT", "8766"))
os.makedirs(OUT, exist_ok=True)


class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=ROOT, **kwargs)

    def do_POST(self):
        if not self.path.startswith("/save"):
            self.send_error(404)
            return
        length = int(self.headers.get("Content-Length", 0))
        payload = self.rfile.read(length).decode("ascii")
        name = self.path.split("name=", 1)[-1] if "name=" in self.path else "scene"
        name = "".join(c for c in name if c.isalnum() or c in "-_") or "scene"
        _, blob = payload.split(",", 1)
        path = os.path.join(OUT, name + ".png")
        with open(path, "wb") as fh:
            fh.write(base64.b64decode(blob))
        self.send_response(200)
        self.send_header("Content-Type", "text/plain")
        self.end_headers()
        self.wfile.write(b"ok")

    def log_message(self, *args):
        pass


socketserver.TCPServer.allow_reuse_address = True
with socketserver.TCPServer(("127.0.0.1", PORT), Handler) as server:
    print(f"Winotch Classic preview on http://127.0.0.1:{PORT}/classic.html")
    server.serve_forever()

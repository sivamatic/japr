import io
import json
import sys
import threading
import unittest
import wave
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from dictation_client import Engine, wav_bytes  # noqa: E402


class Capture(BaseHTTPRequestHandler):
    seen: list = []

    def do_POST(self):
        body = self.rfile.read(int(self.headers["Content-Length"]))
        Capture.seen.append((self.path, self.headers.get("Authorization"), self.headers["Content-Type"], body))
        out = json.dumps({"text": "Hello.", "action": None}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

    def log_message(self, *a):
        pass


class ClientTest(unittest.TestCase):
    def test_wav_is_16k_mono(self):
        with wave.open(io.BytesIO(wav_bytes(b"\x00\x00" * 1600))) as w:
            self.assertEqual((w.getframerate(), w.getnchannels(), w.getsampwidth(), w.getnframes()), (16000, 1, 2, 1600))

    def test_dictate_posts_multipart_with_context_and_token(self):
        srv = HTTPServer(("127.0.0.1", 0), Capture)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        try:
            eng = Engine(f"http://127.0.0.1:{srv.server_port}/", "tok")
            self.assertEqual(eng.dictate(wav_bytes(b"\x01\x00" * 10), {"app": "OUTLOOK.EXE"})["text"], "Hello.")
            path, auth, ctype, body = Capture.seen[-1]
            self.assertEqual((path, auth), ("/v1/dictate", "Bearer tok"))
            self.assertTrue(ctype.startswith("multipart/form-data; boundary="))
            self.assertIn(b'name="context"\r\n\r\n{"app": "OUTLOOK.EXE"}', body)
            self.assertIn(b'filename="audio.wav"', body)
            self.assertIn(b"RIFF", body)
        finally:
            srv.shutdown()
            srv.server_close()


if __name__ == "__main__":
    unittest.main()

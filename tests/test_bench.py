"""Tests for tools/dictation_bench.py against a local mock OpenAI-compatible server."""
import json
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "tools"))
import dictation_bench as bench  # noqa: E402

CLEAN = {
    "um so I think we should uh ship the build on monday no wait tuesday": "I think we should ship the build on Tuesday.",
}


class MockHandler(BaseHTTPRequestHandler):
    seen = {}

    def log_message(self, *args):
        pass

    def _reply(self, payload):
        body = json.dumps(payload).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        raw = self.rfile.read(int(self.headers["Content-Length"]))
        MockHandler.seen[self.path] = {"headers": dict(self.headers), "body": raw}
        if self.path == "/v1/audio/transcriptions":
            ok = b'name="file"; filename="clip.wav"' in raw and b"RIFFDATA" in raw and b"parakeet" in raw
            self._reply({"text": "  um hello world  " if ok else "BAD MULTIPART"})
        elif self.path == "/v1/chat/completions":
            req = json.loads(raw)
            user = req["messages"][1]["content"]
            self._reply({"choices": [{"message": {"content": "<think>hmm</think>" + CLEAN.get(user, user)}}]})
        else:
            self.send_error(404)


class BenchTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = HTTPServer(("127.0.0.1", 0), MockHandler)
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()
        cls.url = f"http://127.0.0.1:{cls.server.server_address[1]}/v1"
        cls.tmp = tempfile.TemporaryDirectory()
        cls.wav = Path(cls.tmp.name) / "clip.wav"
        cls.wav.write_bytes(b"RIFFDATA")

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.tmp.cleanup()

    def test_transcribe_sends_valid_multipart_and_auth(self):
        text, secs = bench.transcribe(self.url, self.wav, "parakeet-tdt-0.6b-v3", api_key="k1")
        self.assertEqual(text, "um hello world")
        self.assertGreaterEqual(secs, 0)
        self.assertEqual(MockHandler.seen["/v1/audio/transcriptions"]["headers"]["Authorization"], "Bearer k1")

    def test_cleanup_strips_think_block(self):
        out, _ = bench.cleanup(self.url, "m", "sys", "um so I think we should uh ship the build on monday no wait tuesday")
        self.assertEqual(out, "I think we should ship the build on Tuesday.")

    def test_dictionary_terms_appended_and_comments_ignored(self):
        d = Path(self.tmp.name) / "dict.txt"
        d.write_text("# comment\nGB10\n\nSiva\n", encoding="utf-8")
        prompt = bench.build_system_prompt(bench.DEFAULT_PROMPT, d)
        self.assertTrue(prompt.endswith("Spell these terms exactly as written: GB10, Siva."))

    def test_check_case_word_boundaries_and_regex(self):
        case = {"must_contain": ["Tuesday"], "must_not_contain": ["um"], "must_match": [r"\.$"]}
        self.assertEqual(bench.check_case(case, "Bring an umbrella on Tuesday."), [])
        self.assertEqual(len(bench.check_case(case, "um Monday")), 3)

    def test_cleanup_command_exit_code_reflects_eval(self):
        cases = Path(self.tmp.name) / "cases.jsonl"
        good = {"id": "ok", "input": next(iter(CLEAN)), "must_contain": ["Tuesday"], "must_not_contain": ["um"]}
        bad = {"id": "bad", "input": "um raw", "must_not_contain": ["um"]}
        cases.write_text(json.dumps(good) + "\n", encoding="utf-8")
        self.assertEqual(bench.main(["--llm-url", self.url, "cleanup", "--cases", str(cases)]), 0)
        cases.write_text(json.dumps(good) + "\n" + json.dumps(bad) + "\n", encoding="utf-8")
        self.assertEqual(bench.main(["--llm-url", self.url, "cleanup", "--cases", str(cases)]), 1)

    def test_e2e_and_unreachable_server(self):
        self.assertEqual(bench.main(["--stt-url", self.url, "--llm-url", self.url, "e2e", str(self.wav)]), 0)
        self.assertEqual(bench.main(["--stt-url", "http://127.0.0.1:9/v1", "stt", str(self.wav)]), 2)

    def test_shipped_eval_cases_are_valid(self):
        cases = bench.load_cases(bench.DEFAULT_CASES)
        self.assertGreaterEqual(len(cases), 10)
        for c in cases:
            self.assertTrue({"id", "input"} <= c.keys())
            for pattern in c.get("must_match", []):
                __import__("re").compile(pattern)


if __name__ == "__main__":
    unittest.main()

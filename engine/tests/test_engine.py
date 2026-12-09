import json
import sys
import tempfile
import unittest
from pathlib import Path

import httpx
from fastapi.testclient import TestClient

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from dictation_engine.app import create_app  # noqa: E402
from dictation_engine.config import Settings  # noqa: E402
from dictation_engine.context import categorize  # noqa: E402
from dictation_engine.pipeline import expand_snippets, learn_terms, restore_snippets, split_enter  # noqa: E402
from dictation_engine.store import Store  # noqa: E402
from dictation_engine.upstream import Upstream  # noqa: E402
from dictation_engine.users import Users, audio_seconds, invite  # noqa: E402


class FakeServers:
    """Stands in for the Parakeet and llama.cpp servers."""

    def __init__(self):
        self.transcript = "um so the meeting is at three no wait four"
        self.reply = "<think>x</think>The meeting is at four."
        self.chats = []
        self.fail_stt = False

    def handler(self, request: httpx.Request) -> httpx.Response:
        if request.url.path.endswith("/audio/transcriptions"):
            if self.fail_stt:
                return httpx.Response(500, json={"error": "boom"})
            return httpx.Response(200, json={"text": self.transcript})
        if request.url.path.endswith("/chat/completions"):
            self.chats.append(json.loads(request.content))
            return httpx.Response(200, json={"choices": [{"message": {"content": self.reply}}]})
        return httpx.Response(404)


class EngineTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.fake = FakeServers()
        self.settings = Settings(data_dir=Path(self.tmp.name), token="secret",
                                 stt_url="http://stt/v1", llm_url="http://llm/v1")
        self.store = Store(":memory:")
        up = Upstream(self.settings, transport=httpx.MockTransport(self.fake.handler))
        self.users = Users(Path(self.tmp.name) / "users.json")
        self.client = TestClient(create_app(self.settings, self.store, up, self.users))
        self.h = {"Authorization": "Bearer secret"}

    def tearDown(self):
        self.client.app.state.close_user_stores()
        self.client.close()
        self.users.close()
        self.tmp.cleanup()

    def dictate(self, context=None):
        return self.client.post("/v1/dictate", headers=self.h, files={"file": ("a.wav", b"RIFF0000", "audio/wav")},
                                data={"context": json.dumps(context or {})})

    def wav(self, seconds: float) -> bytes:
        import io
        import wave
        buf = io.BytesIO()
        with wave.open(buf, "wb") as w:
            w.setnchannels(1)
            w.setsampwidth(2)
            w.setframerate(16000)
            w.writeframes(b"\0\0" * int(16000 * seconds))
        return buf.getvalue()

    def test_shared_user_has_private_data(self):
        token = self.users.add("priya", daily_minutes=5)
        uh = {"Authorization": f"Bearer {token}"}
        self.client.post("/v1/dictionary", headers=uh, json={"term": "Kubernetes"})
        self.assertIn("Kubernetes", [d["term"] for d in self.client.get("/v1/dictionary", headers=uh).json()])
        self.assertNotIn("Kubernetes", [d["term"] for d in self.client.get("/v1/dictionary", headers=self.h).json()])
        self.assertEqual(self.client.get("/v1/me", headers=uh).json()["name"], "priya")
        self.assertNotIn(token, (Path(self.tmp.name) / "users.json").read_text())

    def test_shared_user_daily_limit(self):
        token = self.users.add("sam", daily_minutes=0.5)  # 30 seconds a day
        uh = {"Authorization": f"Bearer {token}"}
        post = lambda s: self.client.post("/v1/dictate", headers=uh,  # noqa: E731
                                          files={"file": ("a.wav", self.wav(s), "audio/wav")})
        self.assertEqual(post(20).status_code, 200)
        r = post(20)
        self.assertEqual(r.status_code, 429)
        self.assertIn("daily limit", r.json()["detail"])
        self.assertAlmostEqual(self.client.get("/v1/me", headers=uh).json()["used_minutes_today"], 0.33, places=2)
        # Owner has no limit.
        self.assertEqual(self.client.post("/v1/dictate", headers=self.h,
                                          files={"file": ("a.wav", self.wav(40), "audio/wav")}).status_code, 200)

    def test_disabled_or_removed_user_is_rejected(self):
        token = self.users.add("ex")
        uh = {"Authorization": f"Bearer {token}"}
        self.users.update("ex", enabled=False)
        self.assertEqual(self.client.get("/v1/styles", headers=uh).status_code, 401)
        self.users.update("ex", enabled=True)
        self.assertEqual(self.client.get("/v1/styles", headers=uh).status_code, 200)
        self.users.remove("ex")
        self.assertEqual(self.client.get("/v1/styles", headers=uh).status_code, 401)

    def test_audio_seconds_and_invite(self):
        self.assertAlmostEqual(audio_seconds(self.wav(3)), 3.0, places=2)
        self.assertEqual(audio_seconds(b"x" * 6000), 1.0)
        self.assertEqual(invite("https://d.example.com/", "sd_x"), "https://d.example.com#token=sd_x")
        with self.assertRaises(ValueError):
            self.users.add("Bad Name")

    def test_auth_required(self):
        self.assertEqual(self.client.get("/v1/styles").status_code, 401)
        self.assertEqual(self.client.get("/v1/styles", headers={"Authorization": "Bearer nope"}).status_code, 401)
        self.assertEqual(self.client.get("/health").status_code, 200)

    def test_dictate_uses_style_dictionary_and_field_context(self):
        self.store.add_term("Kubernetes")
        r = self.dictate({"app": "OUTLOOK.EXE", "field_text": "Hi Priya,"})
        self.assertEqual(r.status_code, 200, r.text)
        body = r.json()
        self.assertEqual(body["text"], "The meeting is at four.")
        self.assertEqual((body["category"], body["style"]), ("email", "formal"))
        system = self.fake.chats[0]["messages"][0]["content"]
        self.assertIn("Style: formal", system)
        self.assertIn("Kubernetes", system)
        self.assertIn("Hi Priya,", system)
        self.assertEqual(self.fake.chats[0]["messages"][1]["content"], self.fake.transcript)
        self.assertEqual(self.store.history()[0]["clean"], "The meeting is at four.")

    def test_short_utterance_skips_llm(self):
        self.fake.transcript = "sounds good"
        body = self.dictate({"app": "com.whatsapp"}).json()
        self.assertEqual(self.fake.chats, [])
        self.assertEqual((body["text"], body["style"], body["used_llm"]), ("sounds good", "very_casual", False))

    def test_press_enter_action(self):
        self.fake.transcript = "ship it, press enter."
        body = self.dictate({"app": "slack"}).json()
        self.assertEqual((body["text"], body["action"]), ("Ship it.", "enter"))

    def test_snippet_only_and_inside_sentence(self):
        self.client.post("/v1/snippets", headers=self.h, json={"cue": "My Calendly", "text": "https://cal.com/siva"})
        self.fake.transcript = "my calendly"
        self.assertEqual(self.dictate().json()["text"], "https://cal.com/siva")

        self.fake.transcript = "book a slot here my calendly thanks a lot"
        self.fake.reply = "Book a slot here: \u27e6S1\u27e7. Thanks a lot!"
        body = self.dictate().json()
        self.assertEqual(body["text"], "Book a slot here: https://cal.com/siva. Thanks a lot!")
        self.assertNotIn("cal.com", self.fake.chats[-1]["messages"][1]["content"])

    def test_dropped_placeholder_is_appended(self):
        text, bodies = expand_snippets("send my address please", {"my address": "1 Main St"})
        self.assertEqual(text, "send \u27e6S1\u27e7 please")
        self.assertEqual(restore_snippets("Send it, please.", bodies), "Send it, please. 1 Main St")

    def test_openwhispr_shape_repairs_placeholder_and_refuses_commands(self):
        self.settings.llm_prompt_shape = "openwhispr"
        self.store.add_term("Kubernetes")
        self.client.post("/v1/snippets", headers=self.h, json={"cue": "my calendly", "text": "https://cal.com/siva"})
        self.fake.transcript = "book a slot here my calendly thanks a lot"
        self.fake.reply = "Book a slot here: S1. Thanks a lot!"
        body = self.dictate({"app": "OUTLOOK.EXE", "field_text": "Hi Priya,"}).json()
        self.assertEqual(body["text"], "Book a slot here: https://cal.com/siva. Thanks a lot!")
        system, user = (m["content"] for m in self.fake.chats[-1]["messages"])
        self.assertTrue(system.startswith("Clean up this dictated transcript."))
        self.assertIn("Kubernetes", system)
        self.assertIn("The text is an email.", system)
        self.assertNotIn("Hi Priya,", system)
        self.assertEqual(user, "<transcript>\nbook a slot here \u27e6S1\u27e7 thanks a lot\n</transcript>")
        r = self.client.post("/v1/command/text", headers=self.h, json={"instruction": "make this formal"})
        self.assertEqual(r.status_code, 400)

    def test_think_fields_sent_then_dropped_if_rejected(self):
        self.dictate()
        self.assertEqual(self.fake.chats[0]["reasoning_effort"], "none")
        handler = self.fake.handler

        def strict(request):
            if request.url.path.endswith("/chat/completions") and b"reasoning_effort" in request.content:
                return httpx.Response(400, json={"error": "Unrecognized request argument: reasoning_effort"})
            return handler(request)

        self.fake.handler = strict
        up = Upstream(self.settings, transport=httpx.MockTransport(lambda r: self.fake.handler(r)))
        with TestClient(create_app(self.settings, self.store, up, self.users)) as c:
            r = c.post("/v1/dictate", headers=self.h, files={"file": ("a.wav", b"RIFF0000", "audio/wav")})
            self.assertEqual(r.json()["text"], "The meeting is at four.")
            self.assertNotIn("reasoning_effort", self.fake.chats[-1])
            c.app.state.close_user_stores()

    def test_openai_compatible_route(self):
        r = self.client.post("/v1/audio/transcriptions", headers=self.h,
                             files={"file": ("a.wav", b"RIFF", "audio/wav")}, data={"model": "whisper-1"})
        self.assertEqual(r.json(), {"text": "The meeting is at four."})
        r = self.client.post("/v1/audio/transcriptions", headers=self.h,
                             files={"file": ("a.wav", b"RIFF", "audio/wav")}, data={"response_format": "text"})
        self.assertEqual(r.text, "The meeting is at four.")

    def test_command_mode_with_selection(self):
        self.fake.reply = "Thanks for the update."
        r = self.client.post("/v1/command/text", headers=self.h, json={
            "instruction": "make this more formal", "context": {"selected_text": "thx 4 the update", "app": "teams"}})
        body = r.json()
        self.assertTrue(body["replace_selection"])
        self.assertEqual(body["text"], "Thanks for the update.")
        user = self.fake.chats[0]["messages"][1]["content"]
        self.assertIn("make this more formal", user)
        self.assertIn("thx 4 the update", user)

    def test_styles_validate(self):
        self.assertEqual(self.client.put("/v1/styles", headers=self.h,
                                         json={"category": "email", "style": "casual"}).json()["email"], "casual")
        self.assertEqual(self.client.put("/v1/styles", headers=self.h,
                                         json={"category": "email", "style": "pirate"}).status_code, 400)

    def test_learn_from_correction(self):
        r = self.client.post("/v1/learn", headers=self.h, json={
            "original": "ping sha on the cooper netties issue", "corrected": "ping Shah on the Kubernetes issue"})
        self.assertEqual(r.json()["learned"], ["Shah", "Kubernetes"])
        self.assertIn("Kubernetes", self.store.terms())

    def test_history_search_stats_and_clear(self):
        self.dictate({"app": "code.exe"})
        self.assertEqual(len(self.client.get("/v1/history?q=four", headers=self.h).json()), 1)
        self.assertEqual(self.client.get("/v1/stats", headers=self.h).json()["dictations"], 1)
        self.assertEqual(self.client.delete("/v1/history", headers=self.h).json()["deleted"], 1)

    def test_upstream_failure_is_502_and_bad_context_400(self):
        self.fake.fail_stt = True
        self.assertEqual(self.dictate().status_code, 502)
        r = self.client.post("/v1/dictate", headers=self.h, files={"file": ("a.wav", b"x", "audio/wav")},
                             data={"context": "{not json"})
        self.assertEqual(r.status_code, 400)


class PureLogicTest(unittest.TestCase):
    def test_categorize(self):
        cases = [
            (("OUTLOOK.EXE",), "email"), (("com.google.android.gm",), "email"),
            (("ms-teams.exe",), "work_messaging"), (("WhatsApp",), "personal_messaging"),
            (("Code.exe",), "code"), (("WINWORD.EXE",), "document"),
            (("chrome.exe", "", "https://mail.google.com/mail/u/0"), "email"),
            (("msedge.exe", "Inbox - Gmail - Edge"), "email"),
            (("chrome.exe", "", "https://github.com/x/y/pull/1"), "code"),
            (("notepad.exe",), "other"),
        ]
        for args, want in cases:
            self.assertEqual(categorize(*args), want, args)

    def test_split_enter(self):
        self.assertEqual(split_enter("looks good press enter"), ("looks good", True))
        phrase = "Press enter to continue the install"
        self.assertEqual(split_enter(phrase), (phrase, False))

    def test_openwhispr_detected_by_current_and_old_model_names(self):
        for model, want in [("OpenWhispr/openwhispr-text-edit-2b-GGUF:Q4_K_M", True),
                            ("hf.co/OpenWhispr/openwhispr-cleanup-4b-GGUF:Q4_K_M", True), ("cleanup", False)]:
            self.assertEqual(Settings(llm_model=model).openwhispr, want, model)

    def test_learn_terms_ignores_plain_words(self):
        self.assertEqual(learn_terms("the cat sat", "the dog sat"), [])
        self.assertEqual(learn_terms("call jay", "call JJ about gpt4o"), ["JJ", "gpt4o"])


if __name__ == "__main__":
    unittest.main()

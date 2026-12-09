import io
import sys
import unittest
import wave
from pathlib import Path

import numpy as np
from fastapi.testclient import TestClient

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from japr_stt import create_app, decode_wav  # noqa: E402


def wav(samples: np.ndarray, rate: int = 16000, channels: int = 1) -> bytes:
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(channels)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes((samples * 32767).astype("<i2").tobytes())
    return buf.getvalue()


class FakeRecognizer:
    def __init__(self):
        self.calls = []

    def transcribe(self, samples, rate):
        self.calls.append((samples.size, rate))
        return "hello world"


class SttTest(unittest.TestCase):
    def setUp(self):
        self.rec = FakeRecognizer()
        self.client = TestClient(create_app(self.rec))

    def test_stereo_44k_wav_is_mixed_to_mono_at_its_own_rate(self):
        stereo = np.zeros(44100 * 2, dtype=np.float32)
        stereo[0::2] = 0.5
        samples, rate = decode_wav(wav(stereo, 44100, 2))
        self.assertEqual((samples.size, rate), (44100, 44100))
        self.assertAlmostEqual(float(samples[0]), 0.25, places=3)

    def test_openai_route_formats(self):
        audio = wav(np.zeros(16000, dtype=np.float32))
        r = self.client.post("/v1/audio/transcriptions", files={"file": ("a.wav", audio, "audio/wav")},
                             data={"model": "whisper-1"})
        self.assertEqual(r.json(), {"text": "hello world"})
        self.assertEqual(self.rec.calls[0], (16000, 16000))
        r = self.client.post("/v1/audio/transcriptions", files={"file": ("a.wav", audio, "audio/wav")},
                             data={"response_format": "text"})
        self.assertEqual(r.text, "hello world")
        r = self.client.post("/v1/audio/transcriptions", files={"file": ("a.wav", audio, "audio/wav")},
                             data={"response_format": "verbose_json"})
        self.assertEqual(r.json()["duration"], 1.0)

    def test_undecodable_audio_is_415(self):
        r = self.client.post("/v1/audio/transcriptions", files={"file": ("a.webm", b"not audio", "audio/webm")})
        self.assertEqual(r.status_code, 415)
        self.assertEqual(self.rec.calls, [])


if __name__ == "__main__":
    unittest.main()

"""Parakeet TDT 0.6B v3 (int8, sherpa-onnx) behind an OpenAI-compatible /v1/audio/transcriptions.

CPU only, so the same image runs on x86-64 and ARM64 servers. Same model files and hashes as the
Windows app's built-in Parakeet (apps/windows/src/Japr.Core/LocalParakeet.cs).

    python japr_stt.py download        # fetch and hash-check the model into $STT_MODEL_DIR
    python japr_stt.py serve           # listen on $STT_HOST:$STT_PORT (default 0.0.0.0:8000)
"""

from __future__ import annotations

import hashlib
import io
import os
import subprocess
import sys
import threading
import urllib.request
import wave
from pathlib import Path

import numpy as np
from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import PlainTextResponse

REPO = ("https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/"
        "ed5d745623472f97cfc2e6c2916ee248798fc5a8/")
FILES = {
    "encoder.int8.onnx": (652_282_294, "1afbe69c1ffdabee94755f42e4daf1d93549131a3da11356bda84fcef0f2c479"),
    "decoder.int8.onnx": (11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
    "joiner.int8.onnx": (6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
    "tokens.txt": (93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
}
MODEL_DIR = Path(os.environ.get("STT_MODEL_DIR", "/models/parakeet-tdt-0.6b-v3-int8"))
MODEL_NAME = "parakeet-tdt-0.6b-v3"
MAX_UPLOAD = int(os.environ.get("STT_MAX_UPLOAD_MB", "100")) * 1024 * 1024
SAMPLE_RATE = 16000


def download(model_dir: Path = MODEL_DIR) -> None:
    model_dir.mkdir(parents=True, exist_ok=True)
    for name, (size, sha) in FILES.items():
        path = model_dir / name
        if path.exists() and path.stat().st_size == size:
            continue
        print(f"downloading {name} ({size / 1e6:.0f} MB)", flush=True)
        h, tmp = hashlib.sha256(), path.with_suffix(path.suffix + ".part")
        req = urllib.request.Request(REPO + name, headers={"User-Agent": "japr-stt"})
        with urllib.request.urlopen(req, timeout=60) as r, open(tmp, "wb") as f:
            while chunk := r.read(1 << 20):
                h.update(chunk)
                f.write(chunk)
        if tmp.stat().st_size != size or h.hexdigest() != sha:
            tmp.unlink()
            raise SystemExit(f"{name}: size or SHA-256 mismatch")
        tmp.replace(path)


def decode_wav(data: bytes) -> tuple[np.ndarray, int] | None:
    """16-bit PCM WAV (any rate, any channels) to mono float32. None if it is not such a WAV."""
    try:
        with wave.open(io.BytesIO(data)) as w:
            if w.getsampwidth() != 2:
                return None
            pcm = np.frombuffer(w.readframes(w.getnframes()), dtype="<i2").astype(np.float32) / 32768.0
            if w.getnchannels() > 1:
                pcm = pcm.reshape(-1, w.getnchannels()).mean(axis=1)
            return pcm, w.getframerate()
    except (wave.Error, EOFError):
        return None


def decode_any(data: bytes) -> tuple[np.ndarray, int]:
    """WAV directly; anything else (webm, ogg, mp3, m4a...) through the bundled ffmpeg."""
    got = decode_wav(data)
    if got is not None:
        return got
    import imageio_ffmpeg

    p = subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(), "-v", "error", "-i", "pipe:0", "-ac", "1",
                        "-ar", str(SAMPLE_RATE), "-f", "s16le", "pipe:1"],
                       input=data, capture_output=True, timeout=120, check=False)
    if p.returncode != 0 or not p.stdout:
        raise ValueError("could not decode audio: " + p.stderr.decode(errors="replace")[-200:])
    return np.frombuffer(p.stdout, dtype="<i2").astype(np.float32) / 32768.0, SAMPLE_RATE


class Recognizer:
    def __init__(self, model_dir: Path = MODEL_DIR):
        import sherpa_onnx

        threads = int(os.environ.get("STT_THREADS", "0")) or max(1, min(8, (os.cpu_count() or 2) // 2))
        self._r = sherpa_onnx.OfflineRecognizer.from_transducer(
            encoder=str(model_dir / "encoder.int8.onnx"), decoder=str(model_dir / "decoder.int8.onnx"),
            joiner=str(model_dir / "joiner.int8.onnx"), tokens=str(model_dir / "tokens.txt"),
            num_threads=threads, sample_rate=SAMPLE_RATE, feature_dim=128,
            decoding_method="greedy_search", model_type="nemo_transducer")
        self._lock = threading.Lock()

    def transcribe(self, samples: np.ndarray, rate: int) -> str:
        if samples.size == 0:
            return ""
        with self._lock:
            s = self._r.create_stream()
            s.accept_waveform(rate, samples)
            self._r.decode_stream(s)
            return s.result.text.strip()


def create_app(recognizer=None):
    app = FastAPI(title="Japr speech-to-text")
    state = {"r": recognizer}

    def rec():
        if state["r"] is None:
            state["r"] = Recognizer()
        return state["r"]

    @app.get("/health")
    def health():
        return {"ok": True, "model": MODEL_NAME}

    @app.get("/v1/models")
    def models():
        return {"object": "list", "data": [{"id": MODEL_NAME, "object": "model", "owned_by": "nvidia"}]}

    @app.post("/v1/audio/transcriptions")
    async def transcriptions(file: UploadFile = File(...), model: str = Form(MODEL_NAME),
                             response_format: str = Form("json"), language: str | None = Form(None)):
        data = await file.read(MAX_UPLOAD + 1)
        if len(data) > MAX_UPLOAD:
            raise HTTPException(413, "audio too large")
        try:
            samples, rate = await run_in_threadpool(decode_any, data)
        except ValueError as e:
            raise HTTPException(415, str(e)) from e
        text = await run_in_threadpool(rec().transcribe, samples, rate)
        if response_format == "text":
            return PlainTextResponse(text)
        if response_format == "verbose_json":
            return {"text": text, "duration": round(samples.size / rate, 3), "language": language or ""}
        return {"text": text}

    return app


def main(argv: list[str]) -> int:
    cmd = argv[1] if len(argv) > 1 else "serve"
    if cmd == "download":
        download()
        return 0
    if cmd == "serve":
        import uvicorn

        download()
        app = create_app(Recognizer())
        uvicorn.run(app, host=os.environ.get("STT_HOST", "0.0.0.0"), port=int(os.environ.get("STT_PORT", "8000")))
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))

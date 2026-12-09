"""Clients for the OpenAI-compatible speech-to-text and LLM servers on the Spark."""
from __future__ import annotations

import re
import time

import httpx

from .config import Settings

_THINK = re.compile(r"<think>.*?</think>", re.S)


class UpstreamError(RuntimeError):
    pass


class Upstream:
    def __init__(self, settings: Settings, transport: httpx.AsyncBaseTransport | None = None):
        self.s = settings
        self._http = httpx.AsyncClient(timeout=settings.timeout, transport=transport)
        # Small local models (Qwen3.5-based OpenWhispr, qwen3) think by default, which costs seconds per dictation.
        # Some hosted APIs reject these fields; then they are dropped for good.
        self._no_think_fields = True

    @staticmethod
    def _headers(key: str | None) -> dict:
        return {"Authorization": f"Bearer {key}"} if key else {}

    async def transcribe(self, audio: bytes, filename: str = "audio.wav",
                         language: str | None = None) -> tuple[str, float]:
        data = {"model": self.s.stt_model, "response_format": "json"}
        if language:
            data["language"] = language
        t0 = time.perf_counter()
        try:
            r = await self._http.post(self.s.stt_url.rstrip("/") + "/audio/transcriptions",
                                      data=data, files={"file": (filename, audio, "audio/wav")},
                                      headers=self._headers(self.s.stt_key))
            r.raise_for_status()
        except httpx.HTTPError as e:
            raise UpstreamError(f"speech-to-text failed: {e}") from e
        return str(r.json().get("text", "")).strip(), (time.perf_counter() - t0) * 1000

    async def chat(self, messages: list[dict], max_tokens: int = 1024) -> tuple[str, float]:
        t0 = time.perf_counter()
        for attempt in range(2):
            body = {"model": self.s.llm_model, "temperature": 0, "max_tokens": max_tokens, "messages": messages}
            if self._no_think_fields:
                body["reasoning_effort"] = "none"
                body["chat_template_kwargs"] = {"enable_thinking": False}
            try:
                r = await self._http.post(self.s.llm_url.rstrip("/") + "/chat/completions", json=body,
                                          headers=self._headers(self.s.llm_key))
                if (r.status_code == 400 and attempt == 0 and self._no_think_fields
                        and re.search(r"reasoning|chat_template", r.text, re.I)):
                    self._no_think_fields = False
                    continue
                r.raise_for_status()
                content = r.json()["choices"][0]["message"].get("content") or ""
            except (httpx.HTTPError, KeyError, IndexError, ValueError) as e:
                raise UpstreamError(f"clean-up model failed: {e}") from e
            return _THINK.sub("", content).strip(), (time.perf_counter() - t0) * 1000
        raise UpstreamError("clean-up model failed")

    async def aclose(self):
        await self._http.aclose()

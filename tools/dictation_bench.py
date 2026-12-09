#!/usr/bin/env python3
"""Latency and quality checks for the Japr stack.

Standard library only, so it runs on the laptop or on the Spark without installs.

  stt      time the speech-to-text server on one or more WAV files
  cleanup  run the clean-up eval cases against an LLM server and time each call
  e2e      WAV -> speech-to-text -> clean-up, timing each stage

Exit code is 1 if any clean-up eval case fails, so it can gate a model or prompt change.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import statistics
import sys
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_PROMPT = ROOT / "prompts" / "cleanup-system-prompt.txt"
DEFAULT_DICT = ROOT / "prompts" / "dictionary.txt"
DEFAULT_CASES = ROOT / "tools" / "eval_cases.jsonl"
THINK_RE = re.compile(r"<think>.*?</think>", re.S)


def _post(url: str, body: bytes, headers: dict, timeout: float) -> tuple[dict, float]:
    req = urllib.request.Request(url, data=body, headers=headers, method="POST")
    t0 = time.perf_counter()
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read()
    except urllib.error.HTTPError as e:
        detail = e.read().decode("utf-8", "replace")[:300]
        raise RuntimeError(f"{url} -> HTTP {e.code}: {detail}") from e
    return json.loads(raw), time.perf_counter() - t0


def _auth(headers: dict, api_key: str | None) -> dict:
    if api_key:
        headers["Authorization"] = f"Bearer {api_key}"
    return headers


def transcribe(base_url: str, wav_path: str | Path, model: str, api_key: str | None = None,
               timeout: float = 120) -> tuple[str, float]:
    """POST a WAV to an OpenAI-compatible /audio/transcriptions endpoint."""
    wav_path = Path(wav_path)
    boundary = uuid.uuid4().hex
    parts = []
    for name, value in (("model", model), ("response_format", "json")):
        parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'.encode())
    parts.append(
        f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{wav_path.name}"\r\n'
        f"Content-Type: audio/wav\r\n\r\n".encode() + wav_path.read_bytes() + b"\r\n"
    )
    parts.append(f"--{boundary}--\r\n".encode())
    headers = _auth({"Content-Type": f"multipart/form-data; boundary={boundary}"}, api_key)
    data, secs = _post(base_url.rstrip("/") + "/audio/transcriptions", b"".join(parts), headers, timeout)
    return str(data.get("text", "")).strip(), secs


def build_system_prompt(prompt_path: str | Path = DEFAULT_PROMPT, dict_path: str | Path | None = DEFAULT_DICT) -> str:
    prompt = Path(prompt_path).read_text(encoding="utf-8").strip()
    if dict_path and Path(dict_path).exists():
        terms = [t.strip() for t in Path(dict_path).read_text(encoding="utf-8").splitlines()
                 if t.strip() and not t.lstrip().startswith("#")]
        if terms:
            prompt += "\n\nSpell these terms exactly as written: " + ", ".join(terms) + "."
    return prompt


def cleanup(base_url: str, model: str, system_prompt: str, text: str, api_key: str | None = None,
            timeout: float = 120, max_tokens: int = 512) -> tuple[str, float]:
    """Send a transcript to an OpenAI-compatible /chat/completions endpoint."""
    body = {
        "model": model,
        "temperature": 0,
        "max_tokens": max_tokens,
        "messages": [{"role": "system", "content": system_prompt}, {"role": "user", "content": text}],
    }
    headers = _auth({"Content-Type": "application/json"}, api_key)
    data, secs = _post(base_url.rstrip("/") + "/chat/completions", json.dumps(body).encode(), headers, timeout)
    out = data["choices"][0]["message"].get("content") or ""
    return THINK_RE.sub("", out).strip(), secs


def check_case(case: dict, output: str) -> list[str]:
    """Return the list of failed expectations for one eval case (empty list = pass)."""
    failures = []
    for s in case.get("must_contain", []):
        if s not in output:
            failures.append(f"missing {s!r}")
    for s in case.get("must_not_contain", []):
        if re.search(r"(?<!\w)" + re.escape(s) + r"(?!\w)", output, re.I):
            failures.append(f"should not contain {s!r}")
    for pattern in case.get("must_match", []):
        if not re.search(pattern, output):
            failures.append(f"does not match /{pattern}/")
    return failures


def load_cases(path: str | Path) -> list[dict]:
    lines = Path(path).read_text(encoding="utf-8").splitlines()
    return [json.loads(line) for line in lines if line.strip()]


def summarise(label: str, secs: list[float]) -> str:
    if not secs:
        return f"{label}: no samples"
    ordered = sorted(secs)
    p95 = ordered[min(len(ordered) - 1, round(0.95 * (len(ordered) - 1)))]
    return f"{label}: n={len(secs)} p50={statistics.median(secs):.3f}s p95={p95:.3f}s max={ordered[-1]:.3f}s"


def cmd_stt(args) -> int:
    times = []
    for wav in args.wav:
        for _ in range(args.runs):
            text, secs = transcribe(args.stt_url, wav, args.stt_model, args.stt_key)
            times.append(secs)
        print(f"[{secs:.3f}s] {Path(wav).name}: {text}")
    print(summarise("speech-to-text", times))
    return 0


def cmd_cleanup(args) -> int:
    system_prompt = build_system_prompt(args.prompt, args.dictionary)
    times, failed = [], 0
    for case in load_cases(args.cases):
        for _ in range(args.runs):
            out, secs = cleanup(args.llm_url, args.llm_model, system_prompt, case["input"], args.llm_key)
            times.append(secs)
        problems = check_case(case, out)
        failed += bool(problems)
        status = "PASS" if not problems else "FAIL " + "; ".join(problems)
        print(f"[{secs:.3f}s] {case['id']}: {status}\n    in : {case['input']}\n    out: {out}")
    total = len(load_cases(args.cases))
    print(summarise("clean-up", times))
    print(f"eval: {total - failed}/{total} passed")
    return 1 if failed else 0


def cmd_e2e(args) -> int:
    system_prompt = build_system_prompt(args.prompt, args.dictionary)
    stt_t, llm_t, all_t = [], [], []
    for wav in args.wav:
        for _ in range(args.runs):
            raw, s1 = transcribe(args.stt_url, wav, args.stt_model, args.stt_key)
            out, s2 = cleanup(args.llm_url, args.llm_model, system_prompt, raw, args.llm_key)
            stt_t.append(s1); llm_t.append(s2); all_t.append(s1 + s2)
        print(f"{Path(wav).name}\n    raw  : {raw}\n    clean: {out}")
    print(summarise("speech-to-text", stt_t))
    print(summarise("clean-up", llm_t))
    print(summarise("end-to-end", all_t))
    return 0


def main(argv: list[str] | None = None) -> int:
    env = os.environ.get
    # 127.0.0.1, not localhost: on Windows localhost tries IPv6 first and adds ~2 s per request to IPv4-only servers.
    spark = env("SPARK_HOST", "127.0.0.1")
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--stt-url", default=env("STT_URL", f"http://{spark}:8010/v1"))
    p.add_argument("--stt-model", default=env("STT_MODEL", "parakeet-tdt-0.6b-v3"))
    p.add_argument("--stt-key", default=env("STT_API_KEY"))
    p.add_argument("--llm-url", default=env("LLM_URL", f"http://{spark}:8000/v1"))
    p.add_argument("--llm-model", default=env("LLM_MODEL", "cleanup"))
    p.add_argument("--llm-key", default=env("LLM_API_KEY"))
    p.add_argument("--prompt", default=str(DEFAULT_PROMPT))
    p.add_argument("--dictionary", default=str(DEFAULT_DICT))
    p.add_argument("--runs", type=int, default=1, help="repeat each request N times for latency stats")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("stt"); s.add_argument("wav", nargs="+"); s.set_defaults(fn=cmd_stt)
    c = sub.add_parser("cleanup"); c.add_argument("--cases", default=str(DEFAULT_CASES)); c.set_defaults(fn=cmd_cleanup)
    e = sub.add_parser("e2e"); e.add_argument("wav", nargs="+"); e.set_defaults(fn=cmd_e2e)
    args = p.parse_args(argv)
    try:
        return args.fn(args)
    except (RuntimeError, urllib.error.URLError, OSError) as e:
        print(f"error: {e}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())

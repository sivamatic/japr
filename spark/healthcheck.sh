#!/usr/bin/env bash
# End-to-end health check, run on the Spark (or anywhere with SPARK_HOST set).
# Sends a real 1-second WAV to speech-to-text and a real eval run to the clean-up LLM.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck disable=SC1091
[[ -f "$REPO/spark/.env" ]] && source "$REPO/spark/.env"
HOST="${SPARK_HOST:-${SPARK_BIND:-localhost}}"
[[ "$HOST" == "0.0.0.0" ]] && HOST=localhost
# Model servers listen on MODEL_BIND (127.0.0.1 by default), so run this on the Spark itself.
MHOST="${MODEL_HOST:-${MODEL_BIND:-127.0.0.1}}"
[[ "$MHOST" == "0.0.0.0" ]] && MHOST=localhost
BENCH=(python3 "$REPO/tools/dictation_bench.py"
  --stt-url "http://$MHOST:${STT_PORT:-8010}/v1"
  --llm-url "http://$MHOST:${LLM_PORT:-8000}/v1" --llm-model "${LLM_ALIAS:-cleanup}" --llm-key "${LLM_API_KEY:-}")

echo "== llama-server /health"
curl -sf "http://$MHOST:${LLM_PORT:-8000}/health" && echo

echo "== speech-to-text round trip (1 s of silence; expect empty or near-empty text)"
wav="$(mktemp --suffix .wav)"; trap 'rm -f "$wav"' EXIT
python3 - "$wav" <<'PY'
import sys, wave
with wave.open(sys.argv[1], "wb") as w:
    w.setnchannels(1); w.setsampwidth(2); w.setframerate(16000); w.writeframes(b"\0\0" * 16000)
PY
"${BENCH[@]}" stt "$wav"

echo "== clean-up eval (exit 1 if any case fails)"
"${BENCH[@]}" cleanup

echo "== dictation engine (full pipeline through the API clients use)"
curl -sf "http://$HOST:${ENGINE_PORT:-8080}/health" && echo
curl -sf -H "Authorization: Bearer ${ENGINE_TOKEN:-}" -H "Content-Type: application/json" \
  -d '{"text":"um so lets meet at three no wait four","context":{"app":"OUTLOOK.EXE"}}' \
  "http://$HOST:${ENGINE_PORT:-8080}/v1/text/clean" && echo

if [[ -n "${PUBLIC_HOSTNAME:-}" ]]; then
  echo "== public URL https://$PUBLIC_HOSTNAME/health (Cloudflare Tunnel)"
  access=()
  [[ -n "${CF_ACCESS_CLIENT_ID:-}" ]] && access=(-H "CF-Access-Client-Id: $CF_ACCESS_CLIENT_ID" -H "CF-Access-Client-Secret: ${CF_ACCESS_CLIENT_SECRET:-}")
  if curl -sf --max-time 15 "${access[@]}" "https://$PUBLIC_HOSTNAME/health"; then echo
  else echo "warning: public URL not reachable; see docs/deployment.md#troubleshooting" >&2; fi
fi

# Dictation engine

The shared brain. Every client (Windows today; macOS and Android planned) calls this one service on the home server.

## Run locally

```powershell
pip install -e engine
$env:STT_URL="http://<spark>:8010/v1"; $env:LLM_URL="http://<spark>:8000/v1"; $env:LLM_API_KEY="<key>"
$env:ENGINE_TOKEN="dev-token"
dictation-engine --port 8080
```

To point a dev engine at a Spark from another machine like this, the Spark needs `MODEL_BIND` set to its LAN or Tailscale IP (the default, `127.0.0.1`, keeps the model servers local), and `LLM_API_KEY` is the Spark's key from `spark/.env`.

On a DGX Spark, `spark/setup-spark.sh` installs it as the `dictation-engine` systemd user service. On any other Linux box it runs as the `ghcr.io/sivamatic/japr-engine` image ([server/](../server/README.md)).

`LLM_PROMPT_SHAPE`: `japr` (the full prompt in `prompts/`, for general models such as Qwen3) or `openwhispr` (the short prompt OpenWhispr's clean-up models were trained on; Command Mode returns 400). Empty means: `openwhispr` if `LLM_MODEL` contains `openwhispr-text-edit` (or the old name `openwhispr-cleanup`), otherwise `japr`.

## Pipeline

1. Speech-to-text (Parakeet).
2. A trailing "press enter" becomes `action: "enter"`.
3. Snippet cues become placeholders (`⟦S1⟧`) so the LLM can't reword them.
4. Two words or fewer: quick local formatting, no LLM.
5. Otherwise LLM clean-up with: base prompt + style for the app category + dictionary + field text (context only).
6. Placeholders are restored; any the model dropped are appended.
7. History is written (text storage can be turned off with `HISTORY_ENABLED=0`).

## API

All routes except `/health` need `Authorization: Bearer $ENGINE_TOKEN` when the token is set.

| Method | Path | Body | Returns |
| --- | --- | --- | --- |
| GET | `/health` | | version, upstream URLs |
| POST | `/v1/dictate` | multipart: `file` (WAV), `context` (JSON string) | `text, raw, category, style, action, stt_ms, llm_ms, used_llm` |
| POST | `/v1/text/clean` | `{"text", "context"}` | same, for clients that transcribe on the device |
| POST | `/v1/command` | multipart: `file` or `instruction`, `context` | `text, replace_selection` |
| POST | `/v1/command/text` | `{"instruction", "context"}` | same |
| POST | `/v1/audio/transcriptions` | OpenAI format | `{"text"}` cleaned. For OpenWhispr and other apps with a custom speech-to-text URL |
| GET/POST/DELETE | `/v1/dictionary`, `/v1/dictionary/{term}` | `{"term"}` | |
| GET/POST/DELETE | `/v1/snippets`, `/v1/snippets/{cue}` | `{"cue", "text"}` | |
| GET/PUT | `/v1/styles` | `{"category", "style"}` | category → style map |
| GET/DELETE | `/v1/history?q=&limit=` | | newest first |
| GET | `/v1/stats` | | dictations, words, average latency, top apps |
| POST | `/v1/learn` | `{"original", "corrected"}` | terms added to the dictionary |

`context` fields: `app` (exe, macOS app or Android package), `title`, `url`, `field_text`, `selected_text`, `language`, `style` (override).

Categories: `email`, `work_messaging`, `personal_messaging`, `code`, `document`, `other`. Styles: `formal`, `casual`, `very_casual`, `excited`, `code`.

## Tests

```powershell
cd engine; python -m unittest discover -s tests
```

The tests mock Parakeet and llama-server with `httpx.MockTransport`.

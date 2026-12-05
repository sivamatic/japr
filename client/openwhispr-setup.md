# OpenWhispr client setup

OpenWhispr is now the **stopgap** client (ADR-5). There are two ways to wire it up.

| Option | Transcription URL | OpenWhispr clean-up | You get |
| --- | --- | --- | --- |
| **A. Through the engine** (preferred) | `http://<spark>:8080/v1` | **Off** (else text is cleaned twice) | Engine dictionary, snippets, history. No per-app styles (OpenWhispr doesn't send the app) |
| B. Direct to the models | `http://<spark>:8010/v1` | On, sections 3–4 below | Same as before the engine existed |

Option A needs OpenWhispr to send `Authorization: Bearer <ENGINE_TOKEN>`. If its Self-Hosted mode has no API-key field in your version, the engine answers 401: use option B. Not verified yet.

Install OpenWhispr on the machine you dictate from. Replace `<spark>` with the Spark's Tailscale name or IP.

## 1. Install

- Download the latest release from <https://github.com/OpenWhispr/openwhispr/releases/latest> (Windows `.exe`, macOS `.dmg`, Linux `.AppImage`/`.deb`).
- Skip sign-in. Everything below works without an account.
  - The account only unlocks OpenWhispr Cloud, which we don't use.
- Record the version you installed in `HANDOFF.md`.
  - Upgrade on purpose, not automatically, and re-run the eval after each upgrade.

## 2. Transcription: Spark Parakeet

Settings → Transcription:

| Field | Value |
| --- | --- |
| Mode | **Self-Hosted** |
| Server URL | `http://<spark>:8010/v1` |
| Model | `parakeet-tdt-0.6b-v3` |

- OpenWhispr POSTs to `{Server URL}/audio/transcriptions`.
  - If you get a 404, try the URL without `/v1`.
- Self-Hosted mode is batch only: it uploads the whole clip when you release the hotkey.
  - That's fine for dictation: Parakeet transcribes a 15-second clip in well under a second.

Fallback when the Spark is unreachable:

- Switch Mode to **Local** and pick Parakeet. It runs on the laptop CPU.

## 3. Clean-up: Spark LLM

Settings → AI / Reasoning (dictation clean-up):

| Field | Value |
| --- | --- |
| Provider | **Custom** (OpenAI-compatible) |
| Base URL | `http://<spark>:8000/v1` |
| API key | value of `LLM_API_KEY` in `spark/.env` |
| Model | `cleanup` |
| System prompt | paste `prompts/cleanup-system-prompt.txt` |

- OpenWhispr sends `reasoning_effort: "none"` to custom OpenAI-style endpoints, so thinking is suppressed on the client as well.
- To A/B the small model, change the Base URL to port `8001` and the Model to `cleanup-small`.

## 4. Dictionary

Settings → Dictionary: add every line of `prompts/dictionary.txt` (names, product terms).

## 5. Hotkey

- Pick a push-to-talk hotkey that doesn't clash with Windows or Teams.
- Dictate into Notepad first. Compare against the eval cases in `tools/eval_cases.jsonl`.

## Work devices

Check your employer's device and data policy before you:

- install OpenWhispr on a managed laptop, or
- send work dictation to a personal Spark.

Win+H is the built-in fallback.

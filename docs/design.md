# Japr · Design

As of Dec 2026 · Visual version: [`design.html`](design.html) · Detailed reference: [`architecture.html`](architecture.html)

Your PC records. Your home server (e.g. a DGX Spark) listens, then polishes. The text lands where you were typing.

![Laptop, secure tunnel and a home server (e.g. a DGX Spark) with two model chips](img/hero.webp)

> **With a home server, the app runs no models.** It records audio and reads where you're typing; Parakeet and Qwen run on the server (e.g. a DGX Spark) and the app gets finished text back. Without a server, the app can run Parakeet itself and use OpenWhispr 2B in Ollama on the same PC: see [`topologies.md`](topologies.md).

## 1. One dictation

```mermaid
sequenceDiagram
  participant A as App (your PC)
  participant E as Engine :8080 (home server, DGX Spark shown)
  participant P as Parakeet :8010
  participant Q as Qwen3 :8000
  Note over A: 1 Record: hold the talk key, speak, release
  A->>E: POST /v1/dictate (WAV + app, title, field text)
  Note over E: 2 Receive: check token (if set)
  E->>P: 3 Transcribe: audio only
  P-->>E: "um so lets meet tuesday no wait wednesday at three press enter"
  Note over E: 4 Prepare: "press enter" becomes an action, snippets become placeholders, style from app
  E->>Q: 5 Clean up: transcript + style + dictionary terms + end of field text
  Q-->>E: "Let's meet Wednesday at 3."
  Note over E: 6 Finish: restore snippets, log history
  E-->>A: text + action "enter"
  Note over A: 7 Paste into the focused field, press Enter
  opt 8-9 Learn (another dictation, pasted without Enter, Learn from edits on)
    Note over A: 8 You fix "cooper netties" to "Kubernetes" within ~20 s
    A->>E: 9 POST /v1/learn {original, corrected}
    E-->>A: {learned: ["Kubernetes"]}
  end
```

- The engine is the conductor: Parakeet and Qwen never talk to each other.
- Snippet-only text, or two words or fewer (`PASSTHROUGH_WORDS`), skips Qwen.
- The app-to-engine hop is HTTPS through Cloudflare, or whatever your LAN uses.
- With your own key, the app runs steps 2, 4, 6 and 9 itself. It sends audio to your speech URL and the transcript, style and dictionary terms to your chat URL, plus the end of the field text for general models (OpenWhispr models get no field text, except in the code style).

| Hop | Target |
| --- | --- |
| Upload + network | ~0.1 s |
| Parakeet | ~0.1 s |
| Qwen clean-up | ~0.3–0.6 s |
| Release to text | < 1 s |

Targets only. Measure on your server with `tools/dictation_bench.py`.

## 2. Two models

| | Parakeet TDT 0.6B v3 | Qwen3-30B-A3B |
| --- | --- | --- |
| Job | Speech → exact words | Words → what you meant |
| Does | Fast, 25 languages | Fillers, self-corrections, lists, tone per app, your dictionary, Command Mode |
| Can't | Follow instructions | Hear audio |

Either half can be swapped. Single speech-LLMs (Canary-Qwen-2.5B, Voxtral) are candidates to test with `tools/dictation_bench.py`.

## 3. Where it runs

```mermaid
flowchart LR
  subgraph dev[Your devices]
    W[Windows app ✓]
    M[macOS · next]
    D[Android keyboard · planned]
  end
  subgraph cf[Cloudflare edge]
    T[Tunnel + optional Access]
  end
  subgraph sp[Home server · DGX Spark 128 GB shown]
    CD[cloudflared · dials out] --> E[Engine :8080]
    E --> P[Parakeet :8010 private]
    E --> Q[Qwen3 llama-server :8000 private]
  end
  W & M & D -->|HTTPS| T --> CD
  subgraph loc[This computer only]
    WL["Windows app<br/>built-in engine: styles, dictionary, snippets"] --> LP[Parakeet · built in]
    WL --> LO[Ollama · OpenWhispr 2B]
  end
```

## 4. Inside the engine

```mermaid
flowchart LR
  A[Transcribe] --> B[Detect app] --> C[Pick style] --> D["'press enter'"] --> S[Snippets] --> X{≤ 2 words?}
  X -- yes --> F[Simple format]
  X -- no --> G[Qwen clean-up]
  F & G --> H[Save history] --> I[Paste]
  I -.edit.-> J[Learn → dictionary ✦]
```

Code: `engine/dictation_engine/pipeline.py`.

## 5. Four ways to connect

Running everything on one PC, a home server or your own key: see [`topologies.md`](topologies.md) ([visual](topologies.html)).

| Mode | You fill in | Audio goes to | Dictionary lives |
| --- | --- | --- | --- |
| Spark · internet | `https://dictation.<domain>` + token | Your Spark via Cloudflare | Spark |
| Spark · home | `http://<spark-ip>:8080` + token | Your Spark | Spark |
| Your key | Groq / OpenAI / OpenRouter key | That provider | This PC |
| Your endpoint | Any OpenAI-compatible URL | Where you point it | This PC |

## 6. Security rings

1. TLS at the Cloudflare edge; no inbound port.
2. Cloudflare Access service token (optional).
3. Engine bearer token on every route except `/health`, when `ENGINE_TOKEN` is set (the deploy scripts always set it); invited users' tokens also work.
4. 25 MB upload cap.
5. Model ports never published: on the Spark they're bound to `127.0.0.1` (`MODEL_BIND`); with `server/` they stay on the internal Docker network. Never tunnelled.
6. Shared users: hashed tokens, daily limits, private data per person.

## 7. Apps

| App | Stack | Status |
| --- | --- | --- |
| Windows | .NET 8 WPF, one exe | Built |
| macOS | Port of Windows, Swift or Avalonia | Next |
| Android | Kotlin keyboard | Planned |

## 8. Decisions

ADR-1 to ADR-12 in [`decisions.md`](decisions.md). ADR-12: on-device mode, built-in Parakeet plus OpenWhispr 2B. ADR-1 (OpenWhispr) is superseded by ADR-5 (one engine) and ADR-7 (native WPF). ADR-9: Apache-2.0 with a free-forever charter. ADR-10: "a key we provide" means free shared engines, never a key shipped in the app ([sharing.md](sharing.md)).

## 9. Next

| # | Step |
| --- | --- |
| 1 | macOS app (port of the Windows app) |
| 2 | Signed Windows installer with auto-update |
| 3 | Android keyboard: dictate into any app on the phone |

Full list: [`ROADMAP.md`](../ROADMAP.md).

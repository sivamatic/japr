# Decision record

Status: accepted, 29 Nov 2026. Revisit when a listed trigger fires.

## ADR-1 · Client app: OpenWhispr (fallback: Handy)

| Option | Licence | Sends speech-to-text to the Spark | Sends clean-up to the Spark | Windows | Verdict |
| --- | --- | --- | --- | --- | --- |
| **OpenWhispr** | MIT | ✓ (Self-Hosted mode) | ✓ (Custom provider) | ✓ | **Use** |
| Handy | MIT | ✗ (transcribes on the laptop) | ✓ (Custom post-processing) | ✓ | Fallback |
| Build our own client | n/a | ✓ | ✓ | after weeks of work | No |
| VoiceInk | GPL | n/a | n/a | ✗ (macOS only) | No |
| Wispr Flow | proprietary, paid | ✗ (cloud only) | ✗ | ✓ | What we replace |

Why OpenWhispr:

- It's the only mature open-source client that sends **both** stages to our own server.
- No telemetry, and no account needed for local or self-hosted use.
- Active development.
- It already ships a fine-tuned clean-up model (`openwhispr-text-edit-4b`, formerly `openwhispr-cleanup-4b`) we can A/B against ours.

Why not build our own:

- The hard client parts are already solved: global hotkey, audio capture, and pasting into any app.
- Our value is the server, the prompt and the eval.

Risks we accept:

- **Bloat.** It's an Electron app with meetings, notes and an agent we won't use.
- **Open core.** Cloud features are paid, so self-hosted support could get worse.
- **Batch only.** Self-Hosted mode doesn't stream; it uploads the clip when you release the hotkey.

Revisit and switch to Handy (Spark used only for clean-up) if:

- self-hosted mode gets paywalled or breaks, or
- the app becomes too heavy.

## ADR-2 · Speech-to-text: NVIDIA Parakeet TDT 0.6B v3

| Model | Average WER (Open ASR Leaderboard) | Languages | Notes |
| --- | --- | --- | --- |
| **Parakeet TDT 0.6B v3** | ~6.3% | 25 European | Fastest on the leaderboard; punctuation built in; Spark Docker image exists |
| Canary-Qwen-2.5B | ~5.6% | English | Most accurate English model; slower; swap in if accuracy disappoints |
| Whisper large-v3-turbo | higher | ~99 | Only if you dictate in non-European languages (Hindi, Telugu, …) |

Why we don't run it on the laptop:

- Parakeet also runs on a laptop CPU, which stays our offline fallback.
- Running it on the Spark keeps one place to upgrade models and serves any device on the network.

## ADR-3 · Clean-up LLM: Qwen3-30B-A3B-Instruct-2507 (A/B: openwhispr-text-edit-4b)

| Model | Decode on Spark | Prompt read on Spark | Why |
| --- | --- | --- | --- |
| **Qwen3-30B-A3B-Instruct-2507** Q4_K_M | 90.3 tok/s | 3,635 tok/s | Fastest strong model measured on the Spark; non-reasoning, so no thinking delay |
| openwhispr-text-edit-4b Q4_K_M | not measured | not measured | Qwen3.5-4B fine-tuned for exactly this job; likely faster; A/B on port 8001 |
| gpt-oss-20b MXFP4 | 82.2 tok/s | 5,166 tok/s | Backup; needs reasoning set to low or none |
| Any dense 70B | <5 tok/s | n/a | Too slow: the Spark's 273 GB/s memory bandwidth is the limit |

Pick the winner using the eval and latency, not reputation:

```
python tools/dictation_bench.py --runs 3 cleanup
```

- Run it once against each server and compare.
- Keep the small model if it passes 10/10 and is faster.

## ADR-4 · Serving and network

- **Clean-up model:** llama.cpp `llama-server`.
  - Built for `sm_121a`, per NVIDIA's DGX Spark llama.cpp playbook.
  - Runs as a systemd user service with an API key.
  - Chosen over vLLM because it starts quickly, handles GGUF and makes A/B swaps easy.
- **Speech-to-text:** runs in Docker, from a community image (not NVIDIA's).
  - Pin its digest after the first pull.
- **Network:** prefer binding to a **Tailscale IP**.
  - Otherwise run `spark/firewall.sh`.
  - Docker-published ports bypass ufw, so the script adds a DOCKER-USER rule.
- **Never** expose either port to the internet.
  - The speech-to-text container has no authentication.

## ADR-5 · One engine on the Spark, thin clients (supersedes ADR-1 for the long term)

Added 29 Nov 2026, when the goal grew to our own Windows, macOS and Android apps with Wispr parity.

| Option | Verdict | Why |
| --- | --- | --- |
| **Engine service + thin clients** | **Use** | Styles, dictionary, snippets, Command Mode, learning and history are written once and shared by every device |
| Logic in each client | No | Three copies of the same features in Rust, Kotlin and Python, and dictionaries that drift apart |
| Keep OpenWhispr as the product | No | Can't do per-app styles, snippets as placeholders or Command Mode against our server; iOS-first mobile |

- The engine is FastAPI on port 8080, with a bearer token and SQLite in `~/.dictation-engine`.
- Clients only talk to the engine. Parakeet and llama-server stay internal.
- The engine also serves OpenAI-compatible `/v1/audio/transcriptions`, so other apps such as OpenWhispr can use your server too ([other-apps.md](other-apps.md)). Turn off OpenWhispr's own clean-up when pointing it at the engine, or the text gets cleaned twice.

Cost: one extra local HTTP hop (a few milliseconds), and one more service to run.

## ADR-6 · Client stacks

| Platform | Stack | Why |
| --- | --- | --- |
| Windows, now | Python test client (since replaced by `apps/windows`) | Worked with the tools at hand; proved the flow |
| Windows + macOS, P1 | Fork Handy (Tauri 2, Rust, MIT) | Hotkeys, audio, paste and installers already solved on both; small native app |
| Android, P2 | Native Kotlin: floating bubble + AccessibilityService | Matches Wispr's Android design; React Native can't do overlays or accessibility well |

Revisit if: Handy's licence or activity changes, or Android accessibility insert proves unreliable in key apps (then add the IME keyboard).

The Windows row for P1 is superseded by ADR-7.

## ADR-7 · Windows app: native WPF, no Handy fork (supersedes ADR-6 for Windows)

Added 29 Nov 2026. The goal changed to "Wispr's UX, Windows first, plus bring-your-own-key".

| Option | Verdict | Why |
| --- | --- | --- |
| **Native WPF (.NET 8), P/Invoke only** | **Use** | Needs only the .NET SDK. A WS_EX_NOACTIVATE bar, low-level keyboard hook, waveIn and UI Automation are first-class on Windows. Single exe, no packages to audit (ADR-12 later added one NuGet package, `org.k2fsa.sherpa.onnx`, Apache-2.0) |
| Fork Handy (Tauri + Rust) | No, for now | Needs Rust and the C++ build tools as well. Handy's UX is a settings window, not Wispr's bar and hub, so we would rewrite most of the UI anyway |
| Fork OpenWhispr (Electron) | No | Heavy and open-core, with meetings and an agent we don't want |
| Python client | Dogfood only | No real UI, needs Python installed, and is hard to ship |

- `Japr.Core` (net8.0, no UI) holds the hotkey state machine, both backends and the C# port of the engine pipeline. It has unit tests, and macOS can reuse it if we go with .NET (Avalonia) there.
- **BYOK runs in-process.** `DirectBackend` mirrors `engine/dictation_engine/pipeline.py` and uses the same embedded system prompt, so Groq or OpenAI output matches the engine's output. Without the Spark, dictionary, snippets and history live in `%APPDATA%`.
- Cost: two copies of the pipeline (Python and C#). This is mitigated by mirrored unit tests and a shared prompt file. If they drift, the engine is the reference.
- Revisit if: we need Linux, or the macOS port shows the UI layer should be shared (then consider Avalonia or Tauri for both).

## ADR-8 · Public endpoint: Cloudflare Tunnel, with layered auth

Added 29 Nov 2026.

| Option | Verdict | Why |
| --- | --- | --- |
| **Cloudflare Tunnel (named) + engine bearer token, optional Access service token** | **Use** | No inbound port on the Spark, TLS at the edge, free, and works from any network including phones on mobile data |
| Tailscale only | Keep as the LAN/VPN option | Most private, but every device needs the Tailscale client, and it can't be shared with anyone outside the tailnet |
| Port-forward + Let's Encrypt | No | Opens the home network; dynamic IPs |
| Cloudflare quick tunnel | Testing only | Random URL each run, no SLA |

- Only the engine (port 8080) is routed. Parakeet (8010) and llama-server (8000/8001) are never public.
- Auth layers: the engine bearer token (always), Cloudflare Access with a Service Auth policy (optional; the app sends the `CF-Access-Client-Id`/`Secret` headers), and a WAF rate limit (suggested).
- The app detects Cloudflare's Access login page and 530/1033 errors and explains them in plain words.
- Users without a Spark can **bring their own key or endpoint** (ADR-7). Then no tunnel is needed.
- Steps and troubleshooting: `docs/deployment.md`.

## ADR-9 · Open source: Apache-2.0, a free-forever charter, DCO

Added 30 Nov 2026. The goal changed to "an open-source project everyone wants to own, free for everyone".

| Option | Verdict | Why |
| --- | --- | --- |
| **Apache-2.0 + charter in GOVERNANCE.md + DCO sign-off** | **Use** | Permissive like Handy and OpenWhispr (MIT), plus an explicit patent grant. The charter (free, no telemetry, data stays where you send it, no shipped keys, open by default) is the promise; the license alone cannot promise "free forever" |
| MIT | No | Fine, but no patent grant |
| GPL-3 / AGPL | No | Stops forks from closing the code, but scares away companies who would self-host and contribute |
| CLA | No | Adds friction; DCO is enough for a project with no company behind it |

- Model licenses stay with their owners: Parakeet TDT 0.6B v3 is CC BY 4.0 (attribution in THIRD_PARTY_NOTICES.md), Qwen3 is Apache-2.0, and the OpenWhispr Text Edit models (ADR-12) are AGPL-3.0, downloaded by the user and not shipped with Japr.
- Decisions are made by ADR in this file with lazy consensus (GOVERNANCE.md).

## ADR-10 · "A key we provide" means shared engines, not a shipped key

Added 30 Nov 2026.

| Option | Verdict | Why |
| --- | --- | --- |
| **Shared engines: a GPU owner invites people, each with a token, a daily limit and private data** | **Use** | Free for the people invited, costs nothing for the project, and keeps the self-hosted promise |
| **Free local presets (Speaches + Ollama on the same PC)** | **Use** | Works with no key and no GPU server |
| An API key built into the app | No | Gets extracted within days, then abused, and someone has to pay. Breaks "free" |
| A project-run hosted service | No | Needs money, an operator and a privacy policy for other people's audio |

- `engine/dictation_engine/users.py` stores SHA-256 token hashes, limits and usage. Per-user data lives in `data_dir/users/<name>/`.
- Limits count seconds of speech (exact for WAV; text at 0.4 s per word). Over the limit the engine returns 429.
- The host can see what invited people dictate. `docs/sharing.md` says so plainly.
- Revisit if: abuse appears on public shared engines (then add per-IP limits or Cloudflare Access per user).

## ADR-11 · Shortcuts: one state machine, recorded chords, checked before saving

Added 1 Dec 2026.

| Option | Verdict | Why |
| --- | --- | --- |
| **Low-level keyboard hook + pure `HotkeyMachine` (Idle, Holding, Latched) driven by `ShortcutSettings`** | **Use** | Hold, toggle and double-tap need key-up and timing, which `RegisterHotKey` cannot give. The pure machine is unit-tested without Windows |
| `RegisterHotKey` | No | No key-up events, so there is no hold-to-talk. Combinations are limited and Windows-reserved keys fail silently |
| Free-text shortcut box | No | Typos and unknown key names. Recording what the user presses is faster and always valid |

- Only the trigger key is swallowed; modifiers always pass through so they cannot stick. Win and Alt key-ups are masked after an action so Start and the window menu stay closed.
- A tap shorter than `min_hold_ms`, or another key within 600 ms, means the press was a different shortcut, so the recording is discarded without a sound.
- `ShortcutSettings.Validate` returns errors (not saved), warnings and info. It knows about 38 Windows and common app shortcuts.
- Injected keys are ignored so the app's own paste cannot trigger it. Mouse buttons are mapped to F13 in vendor software.
- Revisit if: macOS and Android need the same model (then move `Shortcuts.cs` rules into a shared spec).

## ADR-12 · On-device mode: built-in Parakeet + OpenWhispr clean-up models

Added 6 Dec 2026. The Spark server stays on Qwen3-30B-A3B-Instruct-2507 Q4_K_M (ADR-3).

| Option | Verdict | Why |
| --- | --- | --- |
| **Speech-to-text: Parakeet TDT 0.6B v3 int8 inside the app (sherpa-onnx), downloaded on first Save and test (670 MB, SHA-256 pinned)** | **Use** | Same model as the Spark, so the output matches. No extra server to install. 15 s of speech in 0.41 s on one ARM64 laptop CPU (our internal test) |
| **Clean-up: OpenWhispr Text Edit 0.8B / 2B / 4B through Ollama, in their trained prompt shape** | **Use** | Fine-tuned for dictation clean-up. 19/20 each on our internal test set on one ARM64 laptop (not `tools/eval_cases.jsonl`); p50 175 / 206 / 305 ms with thinking off |
| Speaches + faster-whisper-small | Keep as an option | Needs a separate server and is less accurate than Parakeet |
| Ollama with a general Qwen3 8B | No | Thinking on by default (about 12 s); slower and no better at clean-up |

- OpenWhispr models are dictation-only. Command Mode says it needs a general model. Code style uses Japr's own prompt, because only 4B gets spoken code casing right.
- The models sometimes drop the brackets of snippet placeholders. `TextRules.RepairPlaceholders` puts them back.
- Local chat URLs use `127.0.0.1` (Windows tries IPv6 first on `localhost`, adding about 2 s) and send `reasoning_effort: "none"`.
- Parakeet v3 covers 25 European languages. Other languages need a cloud or custom speech-to-text provider.
- Revisit if: dictations over 600 words lose quality (OpenWhispr suggests splitting them), or a multilingual on-device model fits in the same budget.

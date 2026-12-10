# Japr for Windows

A native Windows app that works like Wispr Flow: hold a key, talk, and clean text appears where your cursor is. The speech-to-text and clean-up models run on your home server, on this PC, or on any OpenAI-compatible provider you bring.

## Use it

| Shortcut | What happens |
| --- | --- |
| Hold **Ctrl + Win** | Records while held. Release to insert the text. A tap shorter than 250 ms is ignored |
| **Ctrl + Win + Space** | Hands-free. Recording keeps going after you let go. Press Ctrl + Win again, or click ✓ on the bar, to finish |
| **Ctrl + Win + Alt** | Command Mode. Select text first, then say what to do ("make this shorter", "translate to English"). With nothing selected, it drafts new text |
| **Esc** | Cancels while recording |
| **Alt + Shift + Z** | Pastes the last result again. If the last one failed, it retries the saved recording |
| Say "press enter" at the end | Inserts, then presses Enter (sends the chat message) |

These are the defaults. Every shortcut can be changed on the hub's **Shortcuts** page: record any keys, pick hold, toggle or double-tap, apply a one-click layout (Right Alt, Caps Lock, F13 for a mouse button, no holding), and try them in practice mode. See [`docs/shortcuts.md`](../../docs/shortcuts.md).

The dictation bar sits at the bottom centre of the monitor you're working on:

- It follows the active window across monitors, and shows on every virtual desktop.
- Drag it to any screen edge (bottom, top, left or right). It snaps there and remembers the spot. You can also pick the edge in **Settings → Bar position**.
- It never takes focus from the app you're typing in.
- While recording it shows a live waveform and a timer.
- It shows dots while the text is being cleaned up, and short messages after.

The hub window (tray icon → Open) has these pages:

| Page | What's on it |
| --- | --- |
| Home | Words dictated, time saved, average latency, a practice box, unsent recordings (retry, save audio, delete), and searchable history with copy |
| Dictionary | Words to always spell your way. Entries learned from your corrections are marked ✦ |
| Snippets | Say a cue and get the full text inserted exactly (links, addresses, sign-offs) |
| Style | Tone per kind of app: personal messages, work messages, email, documents, code, other |
| Settings | Connection, microphone, language, sounds, start at sign-in, learn from edits, history, clipboard, theme |

## Connect it (pick one)

| Mode | Fill in | Where your audio goes |
| --- | --- | --- |
| **My home server** over the internet | Engine URL `https://dictation.example.com` (your Cloudflare hostname) and the `ENGINE_TOKEN` from the server's `.env`. Cloudflare Access service token is optional, under the expander | Your server, through Cloudflare's TLS tunnel |
| **My home server** on the LAN or Tailscale | Engine URL `http://<server-ip>:8080` and the token | Your server only |
| **Bring your own key**: Groq | Pick Groq for both halves and paste one key (from console.groq.com/keys). Defaults: `whisper-large-v3-turbo` and `llama-3.3-70b-versatile` | Groq |
| **Bring your own key**: OpenAI | Pick OpenAI for both halves. Defaults: `gpt-4o-mini-transcribe` and `gpt-4.1-mini` | OpenAI |
| **Bring your own key**: mixed | For example Groq for speech-to-text and OpenRouter for clean-up | Both providers |
| **Bring your own endpoint** | Choose Custom and enter any OpenAI-compatible base URL, key and model. This covers vLLM, llama-server, LM Studio, Ollama's `/v1`, or a proxy | Wherever you point it |
| **Spark model servers directly** (LAN) | Choose "Spark model servers (LAN)" for speech-to-text and "Spark llama-server (LAN)" for clean-up, and paste the Spark's `LLM_API_KEY` as the clean-up key. The Spark must have `MODEL_BIND` set to its LAN or Tailscale IP first (the default, `127.0.0.1`, only lets the engine reach them) | Your Spark, without the engine |
| **Nothing but this PC** (free, no key) | Speech-to-text: "Parakeet on this PC (built-in, free)". Clean-up: one of the "Ollama on this PC: OpenWhispr" presets, after installing Ollama and running the `ollama pull` below | This PC only |

### On-device setup

One step: run `setup-local.ps1` from the latest release (`powershell -ExecutionPolicy Bypass -File setup-local.ps1`). It does steps 1 and 2 below, picks the model by RAM (`-Model 0.8b|2b|4b` to choose), and backs up `settings.json` first. By hand:

1. Install [Ollama](https://ollama.com) and pull the clean-up model that fits your PC:

   | Preset | Pull | Best for | Our internal test (20 cases, one ARM64 laptop) |
   | --- | --- | --- | --- |
   | OpenWhispr 0.8B | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-0.8b-GGUF:Q8_0` | Under 12 GB RAM, no GPU | 19/20, 175 ms |
   | OpenWhispr 2B (default) | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-2b-GGUF:Q4_K_M` | 12 GB RAM or more | 19/20, 206 ms |
   | OpenWhispr 4B | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-4b-GGUF:Q4_K_M` | A GPU, 16 GB+ | 19/20, 305 ms; best at code style |

   The test numbers come from our internal test set (not `tools/eval_cases.jsonl`) on one ARM64 laptop. Your results will vary.

2. Pick the presets and click **Save and test**. The first time, it downloads the Parakeet speech model (670 MB, checked against pinned SHA-256 hashes) into `%APPDATA%\Japr\models`.

Limits of on-device mode:

- Command Mode needs a general model. The OpenWhispr models only clean up dictation, so pick Custom with a general model (for example `qwen3:8b`) if you need commands.
- Parakeet v3 understands 25 European languages. For other languages, use a cloud speech-to-text provider.
- Spoken code casing ("camel case user id") is reliable only on 4B.

Then click **Save and test**:

- **Engine mode** checks `/health`, then calls an authenticated route to prove the token.
- **BYOK mode** sends a tiny chat request and 0.5 s of silence to transcription. With built-in Parakeet, it downloads the model first if needed.

How the two modes differ:

- **Engine mode** keeps your dictionary, snippets, styles and history on the Spark, shared by every device.
- **BYOK mode** keeps them on this PC in `local-store.json`. It runs the same clean-up pipeline (a C# port of the engine), so the output is the same.

Model names change over time. The provider defaults are editable.

To put the Spark online, see [`docs/deployment.md`](../../docs/deployment.md). One command, `./spark/deploy.sh`, starts the models, the engine and the Cloudflare tunnel.

## Build and run

Requirements: Windows 10 or 11 and the .NET 8 SDK. The only NuGet package outside the tests is sherpa-onnx (built-in speech-to-text).

```powershell
cd apps\windows
dotnet test tests\Japr.Core.Tests          # 85 unit tests
dotnet run --project src\Japr              # debug run
.\publish.ps1 -Test                                  # dist\Japr.exe (single file, ~80 MB, no .NET needed; this PC's architecture)
.\publish.ps1 -Runtime win-arm64                     # or win-x64: cross-build for the other architecture
```

Japr starts at sign-in by default; untick "Start Japr when I sign in" to stop it. The setting adds `"…\Japr.exe" --background` to `HKCU\…\Run`. With `--background`, the app starts in the tray only, unless it isn't connected yet.

The live test against a running engine is skipped unless you set its environment variables:

```powershell
$env:SPARK_ENGINE_E2E="http://<spark>:8080"; $env:SPARK_ENGINE_TOKEN="<token>"
dotnet test tests\Japr.Core.Tests --filter LiveEngineTests
```

## Where things are stored

| What | Where |
| --- | --- |
| Settings | `%APPDATA%\Japr\settings.json`. The token and keys are encrypted with Windows DPAPI for your user |
| BYOK dictionary, snippets, styles, history | `%APPDATA%\Japr\local-store.json` (history capped at 5,000) |
| Log | `%APPDATA%\Japr\logs\japr.log`. It records timings, app names, errors (exception messages, which can include a provider's reply) and words learned for the dictionary. It doesn't record the dictated text |
| Unsent recordings | `%APPDATA%\Japr\pending`. Only recordings that failed to send, encrypted with DPAPI, deleted once sent or after 7 days (50 at most) |
| Built-in speech model | `%APPDATA%\Japr\models` (670 MB, only if you pick "Parakeet on this PC") |
| Portable or test profile | Set `JAPR_HOME` to use another folder |

## How it's built

```
src/Japr.Core      net8.0, no UI, fully unit-tested
  HotkeyMachine              pure state machine for the shortcuts (hold, toggle, double-tap, hands-free, command, cancel, paste-last)
  Shortcuts                  key chords, the recorder, validation (errors, warnings, info) and the one-click layouts
  EngineBackend              Spark engine client: bearer token, CF Access headers, friendly 401/403/502/530 errors
  DirectBackend + LocalStore BYOK: C# port of engine/pipeline.py (snippets, styles, dictionary, press-enter, learn)
  OpenAiClient               /audio/transcriptions + /chat/completions for any OpenAI-compatible provider
  LocalParakeet              built-in speech-to-text (sherpa-onnx, Parakeet TDT 0.6B v3 int8), verified download
  Categorizer, TextRules     ports of engine/context.py and prompts.py; same system prompt (embedded)
src/Japr           WPF app, P/Invoke only (no third-party UI packages)
  Interop/KeyboardHook       WH_KEYBOARD_LL; records new shortcuts; masks Start and the window menu after Win/Alt shortcuts; ignores injected keys
  Interop/MicRecorder        waveIn, 16 kHz mono, live level for the waveform
  Interop/ContextReader      UI Automation: app, title, browser URL, field text, selection (read while you talk)
  Interop/TextInjector       clipboard paste with restore, waits for modifier keys to be released
  Services/DictationController  record → context → backend → paste → learn from edits
  UI/DictationBar, HubWindow light and dark themes, persisted
```

## Limits and things not verified

- Not yet tested with a real microphone, in real apps, or against the real Spark from this machine. The automated checks cover unit tests, a live engine round trip with stub models, and a launch of both the debug and published exe.
- Pasting goes through the clipboard. A few apps block synthetic Ctrl+V, such as some elevated windows and remote desktops. In those, use Alt+Shift+Z after focusing a normal field, or copy from the history.
- The app runs without admin rights, so it can't type into windows running as administrator. Shortcuts also don't fire while an administrator window has focus, because Windows hides those keys from normal apps.
- Browser URL detection uses UI Automation. It works in Edge and Chrome, but not always in Firefox.
- Learning from edits only works in apps that expose their text through UI Automation, which most do. Word and some Electron apps may not.
- Some managed work PCs block global keyboard hooks or unsigned exes. The exe is not code-signed yet, so Windows SmartScreen may warn on first run. Choose **More info → Run anyway**, or build it yourself from source. Release builds carry a GitHub build-provenance attestation you can check with `gh attestation verify Japr-win-x64.exe -R sivamatic/japr`.
- macOS and Android are next. The engine API, prompts and `Japr.Core` logic are the reference for those ports.

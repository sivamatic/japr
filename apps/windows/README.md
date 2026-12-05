# Japr for Windows

Owner: Siva · As of 29 Nov 2026 · v0.1.0

A native Windows app that works like Wispr Flow: hold a key, talk, and clean text appears where your cursor is. The speech-to-text and clean-up models run on your DGX Spark, or on any OpenAI-compatible provider you bring.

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
| **My Spark engine** over the internet | Engine URL `https://dictation.example.com` (your Cloudflare hostname) and the `ENGINE_TOKEN` from `spark/.env`. Cloudflare Access service token is optional, under the expander | Your Spark, through Cloudflare's TLS tunnel |
| **My Spark engine** on the LAN or Tailscale | Engine URL `http://<spark-ip>:8080` and the token | Your Spark only |
| **Bring your own key**: Groq | Pick Groq for both halves and paste one key (from console.groq.com/keys). Defaults: `whisper-large-v3-turbo` and `llama-3.3-70b-versatile` | Groq |
| **Bring your own key**: OpenAI | Pick OpenAI for both halves. Defaults: `gpt-4o-mini-transcribe` and `gpt-4.1-mini` | OpenAI |
| **Bring your own key**: mixed | For example Groq for speech-to-text and OpenRouter for clean-up | Both providers |
| **Bring your own endpoint** | Choose Custom and enter any OpenAI-compatible base URL, key and model. This covers vLLM, llama-server, LM Studio, Ollama's `/v1`, or a proxy | Wherever you point it |
| **Spark model servers directly** (LAN) | Choose "Spark model servers (LAN)" for speech-to-text and "Spark llama-server (LAN)" for clean-up | Your Spark, without the engine |

Then click **Save and test**:

- **Engine mode** checks `/health`, then calls an authenticated route to prove the token.
- **BYOK mode** sends a tiny chat request and 0.5 s of silence to transcription.

How the two modes differ:

- **Engine mode** keeps your dictionary, snippets, styles and history on the Spark, shared by every device.
- **BYOK mode** keeps them on this PC in `local-store.json`. It runs the same clean-up pipeline (a C# port of the engine), so the output is the same.

Model names change over time. The provider defaults are editable.

To put the Spark online, see [`docs/deployment.md`](../../docs/deployment.md). One command, `./spark/deploy.sh`, starts the models, the engine and the Cloudflare tunnel.

## Build and run

Requirements: Windows 10 or 11 and the .NET 8 SDK. There are no NuGet packages beyond the test project.

```powershell
cd apps\windows
dotnet test tests\Japr.Core.Tests          # 74 unit tests
dotnet run --project src\Japr              # debug run
.\publish.ps1 -Test                                  # dist\Japr.exe (single file, ~68 MB, no .NET needed)
```

To start it at sign-in, tick "Start Japr when I sign in". This adds `"…\Japr.exe" --background` to `HKCU\…\Run`. With `--background`, the app starts in the tray only, unless it isn't connected yet.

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
| Log | `%APPDATA%\Japr\logs\japr.log`. It records timings, app names and errors, never your text |
| Unsent recordings | `%APPDATA%\Japr\pending`. Only recordings that failed to send, encrypted with DPAPI, deleted once sent or after 7 days (50 at most) |
| Portable or test profile | Set `JAPR_HOME` to use another folder |

## How it's built

```
src/Japr.Core      net8.0, no UI, fully unit-tested
  HotkeyMachine              pure state machine for the shortcuts (hold, toggle, double-tap, hands-free, command, cancel, paste-last)
  Shortcuts                  key chords, the recorder, validation (errors, warnings, info) and the one-click layouts
  EngineBackend              Spark engine client: bearer token, CF Access headers, friendly 401/403/502/530 errors
  DirectBackend + LocalStore BYOK: C# port of engine/pipeline.py (snippets, styles, dictionary, press-enter, learn)
  OpenAiClient               /audio/transcriptions + /chat/completions for any OpenAI-compatible provider
  Categorizer, TextRules     ports of engine/context.py and prompts.py; same system prompt (embedded)
src/Japr           WPF app, P/Invoke only (no third-party packages)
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
- Some managed work PCs block global keyboard hooks or unsigned exes. The exe is not code-signed yet, so Windows SmartScreen may warn on first run. Choose **More info → Run anyway**, or build it yourself from source. Release builds carry a GitHub build-provenance attestation you can check with `gh attestation verify Japr.exe -R sivamatic/japr`.
- macOS and Android are next. The engine API, prompts and `Japr.Core` logic are the reference for those ports.

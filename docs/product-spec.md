# Product spec: our own Wispr Flow

As of 29 Nov 2026 · Owner: Siva

## Goal

- You hold a key, speak, and polished text lands in whatever app you're in.
- Works on Windows, macOS and Android.
- Everything runs on your DGX Spark. No subscription, no cloud, your data stays home.
- Feature parity with Wispr Flow, plus the extras listed below.

## Architecture in one line

Put the intelligence in one **engine** on the Spark. Keep each **client** thin: it records, reports the app and field, and pastes.

```mermaid
flowchart LR
  W["Windows client"] --> E
  M["macOS client"] --> E
  A["Android bubble"] --> E
  O["OpenWhispr / Handy<br/>(OpenAI route)"] --> E
  subgraph Spark
    E["Dictation engine :8080<br/>styles · dictionary · snippets<br/>Command Mode · learning · history"]
    E --> S["Parakeet :8010"]
    E --> L["Qwen3-30B-A3B :8000"]
  end
```

Why this split:

- A new feature ships once, in the engine, and every device gets it.
- Your dictionary, snippets and history are shared across devices for free.
- Each client is about 300–1,500 lines of platform code, not a second product.

## Parity matrix

Status: ✅ built and tested here (unit and integration tests; not yet on real hardware) · 🟡 partial · ⬜ planned. Phases: P0 engine, P1 Windows app (done), then macOS, P2 Android, P3 extras.

| # | Wispr Flow feature | How we do it | Where | Status |
| --- | --- | --- | --- | --- |
| 1 | Push-to-talk hotkey, paste into any app | Hold Ctrl+Win (or any keys you record, see `docs/shortcuts.md`), release to paste (clipboard swap, then restore); Start menu suppressed | Client | ✅ Windows app · ⬜ Mac |
| 2 | Hands-free mode | Ctrl+Win+Space locks recording; Ctrl+Win again or ✓ on the bar finishes (Wispr's Windows keys) | Client | ✅ Windows app |
| 3 | Clean-up: fillers, "no wait" corrections, lists, punctuation | LLM clean-up with the shared prompt and a 10-case eval | Engine | ✅ |
| 4 | Short replies stay instant | Two words or fewer skip the LLM | Engine | ✅ |
| 5 | Styles per app category | 6 categories (Wispr has 4) × 5 styles; editable via `/v1/styles` | Engine | ✅ |
| 6 | Context awareness (app and website) | App exe, package or bundle name, window title, URL → category | Engine + client | ✅ engine · ✅ Windows app (UI Automation URL in Edge/Chrome) |
| 7 | Spells names that are on screen | Last 600 characters of the field go to the prompt as context only | Engine + client | ✅ engine · ✅ Windows app (UIA, read while you talk) · ⬜ Android |
| 8 | Personal dictionary | `/v1/dictionary`; seeded from `prompts/dictionary.txt` | Engine | ✅ |
| 9 | Learns from your corrections | Client re-reads the field for ~20 s after pasting; changed words → `/v1/learn` | Engine + client | ✅ engine · ✅ Windows app · ⬜ Android |
| 10 | Snippets (voice shortcuts) | Cue → placeholder → LLM → restored verbatim, so links and addresses are never reworded | Engine | ✅ |
| 11 | Command Mode (rewrite selection or draft) | Ctrl+Win+Alt: copies the selection, speaks the instruction, replaces it | Engine + client | ✅ |
| 12 | "Press enter" | Trailing "press enter / send" → action `enter` | Engine + client | ✅ |
| 13 | Paste last transcript | Alt+Shift+Z (also retries a failed dictation from saved audio) | Client | ✅ Windows app |
| 14 | Developer mode: casing, symbols, file names | `code` style: "camel case user id" → `userId`, "dot py" → `.py` | Engine | ✅ prompt · ⬜ eval cases |
| 15 | File tagging in Cursor / VS Code | Match spoken file names against the workspace file list sent by the client | Engine + client | ⬜ P3 |
| 16 | Whisper mode (quiet speech) | Client gain plus a quiet-speech eval set; Parakeet accuracy on whispers unknown | Client | ⬜ P1 |
| 17 | 100+ languages | Parakeet v3 covers 25 European languages; route to Whisper large-v3-turbo per request `language` | Engine | 🟡 single model today |
| 18 | History, word counts, time saved | Searchable history, stats cards and copy in the hub; text storage can be turned off | Engine + client | ✅ |
| 19 | Android | Floating bubble over any keyboard + AccessibilityService to read and insert | Client | ⬜ P2 · see `clients/android/README.md` |
| 20 | macOS | Port the Windows app; reuse `Japr.Core` logic and the engine | Client | ⬜ next |
| 21 | Team: shared dictionary, snippets, dashboards | Per-user tokens and stores in the engine | Engine | ⬜ P3 |
| — | iPhone keyboard | Not needed (Android user) | — | Non-goal |

## Beyond Wispr

| Extra | Why it matters | Status |
| --- | --- | --- |
| Fully private, self-hosted | Audio and text never leave your network | ✅ |
| No subscription | Wispr Pro is $15/month or $144/year | ✅ |
| Your GPU, your model | Swap the clean-up model in one line; A/B with `tools/dictation_bench.py` | ✅ |
| Open eval harness | Every prompt or model change is scored before you trust it | ✅ |
| Editable style rules | Styles are text in `engine/dictation_engine/prompts.py`, not a black box | ✅ |
| Bring your own key or endpoint | No Spark? Groq, OpenAI, OpenRouter or any OpenAI-compatible URL, with the same pipeline running in the app | ✅ Windows app |
| Public endpoint without opening ports | Cloudflare Tunnel + token (+ optional Access service token) | ✅ `spark/deploy.sh` |
| Any client works | OpenAI-compatible `/v1/audio/transcriptions` returns cleaned text to OpenWhispr, Handy or scripts | ✅ |
| Per-request style override | Say it once in "excited" without changing your defaults | ✅ API |
| Offline fallback | Parakeet on the laptop CPU, or sherpa-onnx on the phone, when the Spark is unreachable | ⬜ P3 |
| Speak one language, type another | Command Mode: "translate this to English" | ✅ via Command Mode |

## Non-goals

- iOS app.
- Enterprise features: SSO, SOC 2, admin console.
- Meeting transcription and notes (OpenWhispr and Plaud already cover these).
- Selling it. This is a personal tool first; revisit only after a month of daily use.

## Risks

| Risk | Impact | Mitigation | Owner |
| --- | --- | --- | --- |
| Latency from the phone over Tailscale | Feels slower than Wispr | Measure p95 on 4G/5G; target ≤ 2 s | Siva |
| Android Accessibility API is policy-sensitive | Play Store rejection | Sideload or use F-Droid; it's for personal use | Siva |
| Managed work laptop blocks global hooks or unknown exes | Windows client unusable at work | Confirm policy first; fall back to OpenWhispr | Siva |
| Prompt injection: dictated text that reads like instructions | Clean-up "answers" instead of transcribing | Eval cases for "do not answer"; field text is marked context-only | Siva |

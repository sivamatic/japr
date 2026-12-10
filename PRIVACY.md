# Privacy

The short version: no telemetry, no accounts, no servers of ours. Your audio and text go only where you send them.

## Where your data goes, by mode

| Mode | Audio goes to | Text goes to | History, dictionary and snippets live on |
| --- | --- | --- | --- |
| **Your engine** (your GPU box, through LAN, Tailscale or Cloudflare Tunnel) | Your engine, then your Parakeet | Your engine, then your LLM | Your engine |
| **Shared engine** (someone invited you) | Their engine | Their engine | Their engine, in a folder only your token can reach |
| **Your own key** (Groq, OpenAI, OpenRouter, custom) | That provider | That provider | This PC |
| **Local, no key** (built-in Parakeet + Ollama on this PC) | This PC | This PC | This PC |

"Text" is more than what you said. To match the style and spelling to where you're typing, the Windows app also sends context with each request:

- **Engine modes:** the app name, window title, browser URL, the text already in the field, and the selected text. When learning from edits is on, the app also sends the original and your corrected text to the engine's `/v1/learn` route.
- **Your own key:** the app name, the text already in the field and, for Command Mode, the selected text go to the clean-up provider. The window title and URL are only used on this PC to pick a style, and learning from edits happens on this PC.

## What is stored

| Data | Stored? | Where | How to remove |
| --- | --- | --- | --- |
| Audio | **Only if sending fails** (Windows app, on by default) | Otherwise held in memory for the request only. A recording that can't be sent is kept, with its context (app, window title, URL, field and selected text), in `%APPDATA%\Japr\pending`, encrypted with Windows DPAPI, until it is sent, deleted, or 7 days old | Hub → Home → Unsent recordings → Delete, or turn off Settings → "Keep recordings that fail to send" |
| Raw and cleaned text history | Yes, by default | Engine `engine.db`, or `%APPDATA%\Japr\local-store.json` on the PC in your-own-key and local modes | Hub → Home → Clear history. To stop storing it: `HISTORY_ENABLED=0` on the engine, or untick Settings → "Keep dictation text in history" in your-own-key and local modes (that setting doesn't affect the engine) |
| App names, categories, word counts and timings per dictation | Yes, even with history off | Engine `engine.db` (also with `HISTORY_ENABLED=0`), or `local-store.json` on the PC | Hub → Home → Clear history |
| App log | Yes | `%APPDATA%\Japr\logs\japr.log` on this PC. Timings, app names, errors (which can include error messages from the engine or provider) and words learned for the dictionary | Delete the file |
| Dictionary, snippets, styles | Yes | Same as history | Hub → Dictionary / Snippets |
| API keys and tokens | Yes, encrypted (Windows DPAPI) | This PC only | Hub → Settings |
| Shared-user tokens | Only as SHA-256 hashes | Engine `users.json` | `./spark/share.sh remove <name>` |
| Shared-user usage | Seconds and request count per day | Engine `users.usage.db` | Delete the file |

## Trust

- **Whoever runs the engine can see what passes through it.** If you use someone else's shared engine, you are trusting them. If that matters, run your own engine or use the local mode.
- **Cloudflare Tunnel:** TLS ends at Cloudflare's edge, so in principle Cloudflare can see the traffic. If you don't want that, use Tailscale or LAN only (see `docs/deployment.md`).
- **Providers you choose** handle data under their own terms.

## Telemetry

There is none. The project will never add telemetry, analytics or crash reporting that is on by default (see the charter in [GOVERNANCE.md](GOVERNANCE.md)).

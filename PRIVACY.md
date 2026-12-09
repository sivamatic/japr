# Privacy

The short version: no telemetry, no accounts, no servers of ours. Your audio and text go only where you send them.

## Where your data goes, by mode

| Mode | Audio goes to | Text goes to | History, dictionary and snippets live on |
| --- | --- | --- | --- |
| **Your engine** (your GPU box, through LAN, Tailscale or Cloudflare Tunnel) | Your engine, then your Parakeet | Your engine, then your LLM | Your engine |
| **Shared engine** (someone invited you) | Their engine | Their engine | Their engine, in a folder only your token can reach |
| **Your own key** (Groq, OpenAI, OpenRouter, custom) | That provider | That provider | This PC |
| **Local, no key** (built-in Parakeet + Ollama on this PC) | This PC | This PC | This PC |

## What is stored

| Data | Stored? | Where | How to remove |
| --- | --- | --- | --- |
| Audio | **Only if sending fails** (Windows app, on by default) | Otherwise held in memory for the request only. A recording that can't be sent is kept in `%APPDATA%\Japr\pending`, encrypted with Windows DPAPI, until it is sent, deleted, or 7 days old | Hub → Home → Unsent recordings → Delete, or turn off Settings → "Keep recordings that fail to send" |
| Raw and cleaned text history | Yes, by default | Engine `engine.db`, or `%APPDATA%\Japr` on the PC in your-own-key mode | Hub → History → Clear, or `HISTORY_ENABLED=0` on the engine |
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

# Security policy

## Reporting a vulnerability

Please don't open a public issue. Report it privately through **GitHub → Security → Report a vulnerability** (private vulnerability reporting) on this repository.

| Step | Target time |
| --- | --- |
| We confirm we received it | 3 business days |
| First assessment and severity (CVSS 3.1) | 10 business days |
| Fix released for High/Critical | 30 days |
| Public advisory and credit | When the fix ships, or 90 days after the report, whichever comes first |

We credit reporters in the advisory unless you ask us not to.

## Supported versions

| Version | Supported |
| --- | --- |
| Latest minor release | ✅ |
| Older releases | ❌ Please upgrade |

## In scope

- The engine (`engine/`): auth bypass, reading another shared user's data, getting around the daily limit, upload limits, injection into upstream calls.
- The apps (`apps/`): secret storage (DPAPI on Windows), leaking text or audio, unsafe text injection, auto-update or install paths.
- Deploy scripts and images (`spark/`, `server/`, `stt/`): ports exposed by default, secrets written to logs, unsafe permissions.

## Out of scope

- Prompt injection that only changes the user's own text. The LLM rewrites what you said; its output is not trusted for anything else.
- Attacks that need an already-compromised host or a malicious engine owner. Whoever runs the engine can read what goes through it. That is part of the design; see [PRIVACY.md](PRIVACY.md).
- Missing hardening on providers you chose yourself (Groq, OpenAI and so on).

## How the code is built to be safe

- **Engine tokens:**
  - Compared in constant time.
  - Shared-user tokens are stored only as SHA-256 hashes, and every user's hash is checked so timing doesn't reveal which one matched.
- **Model servers** (Parakeet, llama-server): on the Spark they listen on `127.0.0.1` by default (`MODEL_BIND`); with `server/` they stay on the internal Docker network. Either way only the engine can reach them.
- **The engine** listens on `0.0.0.0:8080` by default (`SPARK_BIND` on the Spark, `ENGINE_BIND` in `server/`), in plain HTTP, so anyone on the LAN can reach it; the token protects every route except `/health`. Set the bind address to a Tailscale IP to limit it, and don't forward the port on your router. The Cloudflare Tunnel publishes it over HTTPS without inbound ports.
- **Audio:** the engine doesn't keep it, and uploads are capped at 25 MB. Uploads over 1 MB are briefly spooled to a temporary file that is deleted when the request ends. The Windows app keeps recordings that fail to send in `%APPDATA%\Japr\pending`, encrypted with DPAPI, for up to 7 days; this can be turned off in Settings.
- **App secrets** are encrypted with Windows DPAPI for the current user.
- **CI** runs CodeQL and Dependabot. Branch protection on `master` blocks force pushes and requires these checks to pass: Deploy scripts, Engine (Python 3.10), Engine (Python 3.12) and Windows app.

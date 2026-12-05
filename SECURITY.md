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
- Deploy scripts (`spark/`): ports exposed by default, secrets written to logs, unsafe permissions.

## Out of scope

- Prompt injection that only changes the user's own text. The LLM rewrites what you said; its output is not trusted for anything else.
- Attacks that need an already-compromised host or a malicious engine owner. Whoever runs the engine can read what goes through it. That is part of the design; see [PRIVACY.md](PRIVACY.md).
- Missing hardening on providers you chose yourself (Groq, OpenAI and so on).

## How the code is built to be safe

- **Engine tokens:**
  - Compared in constant time.
  - Shared-user tokens are stored only as SHA-256 hashes, and every user's hash is checked so timing doesn't reveal which one matched.
- **Model servers** (Parakeet, llama-server) listen on `127.0.0.1` by default (`MODEL_BIND`), so only the engine can reach them. The engine is published through the Cloudflare Tunnel, which needs no inbound ports.
- **Audio** is never written to disk. Uploads are capped at 25 MB.
- **App secrets** are encrypted with Windows DPAPI for the current user.
- **CI** runs CodeQL and Dependabot. Branch protection on `master` requires CI to pass and blocks force pushes.

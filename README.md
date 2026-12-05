<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/japr-logo-dark.svg">
    <img src="docs/brand/japr-logo-light.svg" alt="Japr" width="360">
  </picture>
</p>

<p align="center"><strong>Speak softly. Write clearly.</strong><br>Free, self-hosted voice dictation for everyone.</p>

<p align="center">
  <a href="https://github.com/sivamatic/japr/actions/workflows/ci.yml"><img src="https://github.com/sivamatic/japr/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-blue" alt="License: Apache-2.0"></a>
  <a href="https://github.com/sivamatic/japr/releases"><img src="https://img.shields.io/github/v/release/sivamatic/japr?include_prereleases&sort=semver" alt="Release"></a>
</p>

Hold a key, speak, and clean, punctuated text appears in whatever app you are using. It runs on your own GPU, a friend's shared engine, your own API key, or entirely on your PC.

> **Why "Japr"?** From the Sanskrit root *jap* (जप्), "to utter softly, to murmur", as in *japa*, a quietly spoken repetition. Say it *JUP-er*.

- **Free forever.** No accounts, tiers, ads or telemetry. That promise is written into [GOVERNANCE.md](GOVERNANCE.md); the license alone can't make it.
- **Your audio goes where you send it** and nowhere else. See [PRIVACY.md](PRIVACY.md).
- **Simple by default.** One command on the GPU box and one `.exe` on Windows.
- Apache-2.0. Contributions welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## Ways to run it

| You have | Choose in Settings | Cost |
| --- | --- | --- |
| A GPU box (DGX Spark, RTX PC, Linux server) | **My Spark engine (private)**. Run `spark/deploy.sh` on the box. | Free |
| An invite from someone's engine | Paste the invite link into the engine URL | Free for you |
| Nothing but this PC | **Bring your own key / endpoint**, then the presets "Speaches on this PC" and "Ollama on this PC" (no key needed) | Free |
| An API key (Groq, OpenAI, any OpenAI-compatible URL) | **Bring your own key / endpoint** | Your provider's price |

## What makes it different (as of December 2026)

- **One engine for every device.** Your dictionary, snippets, styles and history live on the engine, not in each app.
- **Free shared engines.** Invite family or a team to your GPU, each with a daily limit and private data ([docs/sharing.md](docs/sharing.md)).
- **Shortcuts you fully own.** Record any key; choose hold, toggle or double-tap; apply a one-click layout; the checker warns about clashes with Windows; practice mode lets you try it all safely ([docs/shortcuts.md](docs/shortcuts.md)).
- **OpenAI-compatible endpoint.** Other dictation apps such as OpenWhispr and Handy can use your engine too.
- **Evals in the repo.** Every clean-up prompt or model change is checked against eval cases.

Wispr Flow is a polished hosted service; Japr is the free, self-hosted alternative. OpenWhispr and Handy are good open-source desktop apps that run models on each PC; Japr adds a shared engine and the features that need one. More in [ROADMAP.md](ROADMAP.md).

## How it works
```mermaid
flowchart LR
  W["Windows app (apps/windows)"] -->|"HTTPS via Cloudflare Tunnel<br/>or LAN/Tailscale"| E
  W -. "BYOK: Groq / OpenAI / any OpenAI-compatible URL" .-> P["Your provider"]
  M["macOS client (next)"] --> E
  A["Android bubble (later)"] --> E
  O["OpenWhispr / Handy"] -- "OpenAI /audio/transcriptions" --> E
  subgraph Spark
    E["Dictation engine :8080<br/>styles · dictionary · snippets<br/>Command Mode · learning · history"]
    E --> S["Parakeet TDT 0.6B v3 :8010"]
    E --> L["llama-server · Qwen3-30B-A3B :8000"]
  end
```

- **Engine:** styles, dictionary, snippets, Command Mode, learning and history. Clients stay thin.
- **Speech-to-text:** Parakeet. **Clean-up:** a fast local LLM.
- **Windows app:** native WPF, with a dictation bar, hub, tray and fully customizable shortcuts. It works with the Spark or with your own key.
- **Expected latency:** about 1–1.3 s from releasing the key to pasted text for a 15-second clip. Internal estimate; `HANDOFF.md` says how to measure it.

Visual version: [`docs/architecture.html`](docs/architecture.html). Short visual design: [`docs/design.html`](docs/design.html) ([Markdown](docs/design.md)).

## Quick start

On the Spark (clone this repo to `~/japr`):

```bash
cp spark/.env.example spark/.env    # set LLM_API_KEY, ENGINE_TOKEN; optional CLOUDFLARE_TUNNEL_TOKEN + PUBLIC_HOSTNAME
./spark/deploy.sh                   # models, engine, health check, Cloudflare tunnel; prints the URL to use
```

On Windows:

```powershell
cd apps\windows; .\publish.ps1      # or download Japr.exe from Releases
.\dist\Japr.exe                     # Settings → Engine URL + token (or bring your own key) → Save and test
```

Hold **Ctrl + Win** and talk. Change any shortcut on the **Shortcuts** page. Details: [`apps/windows/README.md`](apps/windows/README.md) and [`docs/deployment.md`](docs/deployment.md).

## Layout

| Path | What |
| --- | --- |
| `HANDOFF.md` | Status, phases, runbook, acceptance criteria, open items |
| `docs/product-spec.md` | Wispr parity matrix, extras, non-goals, risks |
| `docs/decisions.md` | ADR-1 to ADR-11 |
| `docs/shortcuts.md` | Customizing shortcuts, layouts, the checker and practice mode |
| `docs/sharing.md` | Sharing your engine for free |
| `docs/deployment.md` | One-command Spark deploy, Cloudflare Tunnel, security layers |
| `docs/architecture.html` | Visual companion (light/dark) |
| `docs/design.html` / `docs/design.md` | Short animated design overview |
| `engine/` | Dictation engine (FastAPI) and its tests |
| `apps/windows/` | **Windows app** (WPF, .NET 8): bar, hub, tray, hotkeys, Spark or BYOK |
| `clients/windows/` | Python dogfood client (superseded by `apps/windows`) |
| `clients/desktop/` | Old Handy-fork plan (superseded; kept for the macOS discussion) |
| `clients/android/` | Plan for the Android bubble app |
| `client/openwhispr-setup.md` | Using OpenWhispr as a stopgap client |
| `spark/` | `deploy.sh`, `quick-tunnel.sh`, setup, systemd units, Docker Compose (+ cloudflared), firewall, health check |
| `prompts/` | Clean-up system prompt and seed dictionary |
| `tools/` | Latency and eval bench, eval cases, Windows TTS sample generator, brand asset builder |
| `docs/brand/` | Logo, icon, wordmark and social preview ([usage](docs/brand/README.md)) |

## Tests

```powershell
python -m unittest discover -s tests                        # bench tool
cd engine; python -m unittest discover -s tests; cd ..      # engine
python -m unittest discover -s clients\windows\tests        # Python dogfood client
dotnet test apps\windows\tests\Japr.Core.Tests                # Windows app core (74)
```

## Community

- Questions and ideas: GitHub Discussions. Bugs: issues (templates provided). Security: [SECURITY.md](SECURITY.md).
- How decisions are made: [GOVERNANCE.md](GOVERNANCE.md). Conduct: [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Help: [SUPPORT.md](SUPPORT.md).
- Model licenses: Parakeet TDT 0.6B v3 is CC BY 4.0 and Qwen3 is Apache-2.0 ([THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).

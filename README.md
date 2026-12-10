<p align="center">
  <img src="docs/brand/japr-logo-light.svg#gh-light-mode-only" alt="Japr" width="360">
  <img src="docs/brand/japr-logo-dark.svg#gh-dark-mode-only" alt="Japr" width="360">
</p>

<p align="center"><strong>Speak softly. Write clearly.</strong><br>Free, self-hosted voice dictation for everyone.</p>

<p align="center">
  <a href="https://github.com/sivamatic/japr/actions/workflows/ci.yml"><img src="https://github.com/sivamatic/japr/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-blue" alt="License: Apache-2.0"></a>
  <a href="https://github.com/sivamatic/japr/releases"><img src="https://img.shields.io/github/v/release/sivamatic/japr?include_prereleases&sort=semver" alt="Release"></a>
</p>

Hold a key, speak, and clean, punctuated text appears in whatever app you are using. It runs on your own GPU, a friend's shared engine, your own API key, or entirely on your PC.

> **Why "Japr"?** From the Sanskrit word *Japa* (*japam* in Telugu), a word for softly repeating something under your breath. Say it *JUP-er*.

- **Free forever.** No accounts, tiers, ads or telemetry. That promise is written into [GOVERNANCE.md](GOVERNANCE.md); the license alone can't make it.
- **Your audio goes where you send it** and nowhere else. See [PRIVACY.md](PRIVACY.md).
- **Simple by default.** One command on the server and one `.exe` on Windows, x64 or ARM64.
- Apache-2.0. Contributions welcome; see [CONTRIBUTING.md](CONTRIBUTING.md).

## Ways to run it

Three topologies, with diagrams: [`docs/topologies.html`](docs/topologies.html) ([Markdown](docs/topologies.md)).

| Topology | You have | Choose in Settings | Cost |
| --- | --- | --- | --- |
| **1. Home server** | A Linux box with Docker, or a Windows PC with Docker Desktop, serving every device on your network: an NVIDIA GPU with 24 GB+ for everything, or CPU only for dictation. Or an invite to someone's | **My home server (private)**. Run `japr-server.sh` on the box ([server/README.md](server/README.md)) | Free |
| **2. This computer only** | Just this PC (8 GB RAM or more) | Run `setup-local.ps1` once; it sets **Bring your own key / endpoint** to "Parakeet on this PC (built-in, free)" and "Ollama on this PC: OpenWhispr 2B (free)", or "Ollama on this PC: OpenWhispr 0.8B, 8 GB PCs (free)" under 12 GB RAM (no key needed) | Free |
| **3. Your own key** | A Groq or OpenAI key, or any OpenAI-compatible URL. OpenRouter covers clean-up only; pair it with Groq, OpenAI or Parakeet on this PC for speech | **Bring your own key / endpoint** | Your provider's price |

## What makes it different (as of December 2026)

- **One engine for every device.** Your dictionary, snippets, styles and history live on the engine, not in each app.
- **Free shared engines.** Invite family or a team to your GPU, each with a daily limit and private data ([docs/sharing.md](docs/sharing.md)).
- **Shortcuts you fully own.** Record any key; choose hold, toggle or double-tap; apply a one-click layout; the checker warns about clashes with Windows; practice mode lets you try it all safely ([docs/shortcuts.md](docs/shortcuts.md)).
- **OpenAI-compatible endpoint.** Other dictation apps that accept a custom speech-to-text URL, such as OpenWhispr, can use your engine too.
- **Evals in the repo.** Every clean-up prompt or model change is checked against eval cases.

Wispr Flow is a polished hosted service; Japr is the free, self-hosted alternative. OpenWhispr and Handy are good open-source desktop apps that run models on each PC; Japr adds a shared engine and the features that need one. More in [ROADMAP.md](ROADMAP.md).

## How it works
```mermaid
flowchart LR
  subgraph Local["2 · This computer only"]
    WL["Windows app<br/>(built-in engine: styles,<br/>dictionary, snippets)"] --> LP["Parakeet, built into the app"]
    WL --> LO["Ollama · OpenWhispr 2B"]
  end
  subgraph Clients["Your devices"]
    W["Windows app"]
    M["macOS app (next)"]
    A["iOS / Android (coming soon)"]
  end
  O["OpenWhispr or other apps"]
  W -->|"LAN, Tailscale or<br/>Cloudflare Tunnel"| E
  M --> E
  A --> E
  O -- "speech-to-text address<br/>(OpenAI format)" --> E
  subgraph Spark["1 · Home server (Linux x64/ARM64, or Windows + Docker Desktop)"]
    E["Dictation engine :8080<br/>styles · dictionary · snippets<br/>Command Mode · learning · history"]
    E --> S["Parakeet TDT 0.6B v3"]
    E --> L["llama.cpp · Qwen3-30B-A3B (GPU)<br/>or OpenWhispr 2B (CPU)"]
  end
  W -. "3 · Your own key" .-> P["Groq / OpenAI / any OpenAI-compatible URL"]
```

- **Three ways to run it:** a home GPU server for every device, everything on this computer, or your own API key. See [`docs/topologies.html`](docs/topologies.html).
- **Engine:** styles, dictionary, snippets, Command Mode, learning and history. Clients stay thin.
- **Speech-to-text:** Parakeet, on the server or built into the app. **Clean-up:** Qwen3-30B-A3B on a GPU server, OpenWhispr 2B on a CPU server or a PC.
- **Windows app:** native WPF, with a dictation bar, hub, tray and fully customizable shortcuts. It works with the server, on its own, or with your own key.
- **Other apps:** anything that accepts a custom speech-to-text URL, such as OpenWhispr, can send audio to the engine and get cleaned text back.
- **Expected latency:** with a home server, about 0.5 s per dictation on the `gpu` profile and 2–3 s on the `cpu` profile (measured on our test PC: ARM64, 24 GB NVIDIA GPU). On this computer only or with your own key, it depends on your hardware or provider.

Visual version: [`docs/architecture.html`](docs/architecture.html). Short visual design: [`docs/design.html`](docs/design.html) ([Markdown](docs/design.md)).

## Download

Every [release](https://github.com/sivamatic/japr/releases/latest) has ready-to-run files for both chip types. Not sure which you have? Windows: Settings → System → About → System type. Linux: `uname -m` (`x86_64` or `aarch64`).

| Setup | Intel / AMD (x64) | ARM64 | Then |
| --- | --- | --- | --- |
| **Windows app** (every setup) | `Japr-win-x64.exe` | `Japr-win-arm64.exe` (Snapdragon / Copilot+ PCs) | Run it. No installer, no .NET needed |
| **This computer only** | `setup-local.ps1` | same file | Right-click → Run with PowerShell. Installs the app, Ollama and both models, then starts Japr |
| **Home server** (Linux + Docker) | `japr-server.tar.gz` | same file | `./japr-server.sh`. The images are multi-arch, Docker picks the right one |
| **macOS app** | next | next | |

Each release has a `SHA256SUMS.txt` and GitHub build attestations (`gh attestation verify <file> -R sivamatic/japr`).

## Quick start

**Home server**, on the Linux box (on Windows, see [server/README.md](server/README.md#on-windows)):

```bash
curl -fLO https://github.com/sivamatic/japr/releases/latest/download/japr-server.tar.gz
tar -xzf japr-server.tar.gz && cd japr-server && ./japr-server.sh   # prints the URL to use
```

A DGX Spark can use `./spark/deploy.sh` from a git clone (`git clone https://github.com/sivamatic/japr`) instead, which builds llama.cpp natively for it ([docs/deployment.md](docs/deployment.md)).

**This computer only**, on Windows:

```powershell
irm https://github.com/sivamatic/japr/releases/latest/download/setup-local.ps1 -OutFile setup-local.ps1
powershell -ExecutionPolicy Bypass -File setup-local.ps1      # add -Model 0.8b for 8 GB PCs, -Model 4b with a GPU
```

**Windows app from source:** `cd apps\windows; .\publish.ps1` (add `-Runtime win-arm64` or `win-x64` to cross-build), then `.\dist\Japr.exe`.

Hold **Ctrl + Win** and talk. Change any shortcut on the **Shortcuts** page. Details: [`apps/windows/README.md`](apps/windows/README.md) and [`docs/deployment.md`](docs/deployment.md).

## Layout

| Path | What |
| --- | --- |
| `docs/decisions.md` | ADR-1 to ADR-12 |
| `docs/shortcuts.md` | Customizing shortcuts, layouts, the checker and practice mode |
| `docs/sharing.md` | Sharing your engine for free |
| `docs/deployment.md` | Home server (Linux or Windows) and DGX Spark deploy, Cloudflare Tunnel, security layers |
| `docs/architecture.html` | Visual companion (light/dark) |
| `docs/design.html` / `docs/design.md` | Short animated design overview |
| `docs/topologies.html` / `docs/topologies.md` | The three ways to run it: home server, this computer only, your own key |
| `engine/` | Dictation engine (FastAPI) and its tests |
| `apps/windows/` | **Windows app** (WPF, .NET 8, x64 and ARM64): bar, hub, tray, hotkeys, home server, this computer only or BYOK; `setup-local.ps1` |
| `docs/other-apps.md` | Using other dictation apps (e.g. OpenWhispr) with your server |
| `server/` | One-command home server from prebuilt multi-arch images (any x64 or ARM64 Linux, or Windows with Docker Desktop; GPU or CPU) |
| `stt/` | Speech-to-text service: Parakeet on the CPU, OpenAI-compatible |
| `spark/` | `deploy.sh`, `quick-tunnel.sh`, setup, systemd units, Docker Compose (+ cloudflared), firewall, health check |
| `prompts/` | Clean-up system prompt and seed dictionary |
| `tools/` | Latency and eval bench, eval cases, Windows TTS sample generator, brand asset builder |
| `docs/brand/` | Logo, icon, wordmark and social preview ([usage](docs/brand/README.md)) |

## Tests

```powershell
python -m unittest discover -s tests                        # bench tool
cd engine; python -m unittest discover -s tests; cd ..      # engine
pip install -r stt\requirements.txt httpx2                   # speech-to-text test requirements
python -m unittest discover -s stt\tests                     # speech-to-text service
dotnet test apps\windows\tests\Japr.Core.Tests                # Windows app core (85)
```

## Community

- Questions and ideas: GitHub Discussions. Bugs: issues (templates provided). Security: [SECURITY.md](SECURITY.md).
- How decisions are made: [GOVERNANCE.md](GOVERNANCE.md). Conduct: [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Help: [SUPPORT.md](SUPPORT.md).
- Model licenses: Parakeet TDT 0.6B v3 is CC BY 4.0; Qwen3 is Apache-2.0; the OpenWhispr Text Edit models are AGPL-3.0 and are downloaded by you, not shipped with Japr ([THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).

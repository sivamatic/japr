# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.2.2] - 2026-12-09

### Fixed

- `setup-local.ps1` failed on Windows PowerShell 5.1 with `model ... not found` before pulling the clean-up model.
  5.1 turns a native tool's stderr into a terminating error when `$ErrorActionPreference` is `Stop`; native calls now run with
  `Continue` and the script checks exit codes. A new CI job runs the script under 5.1 on x64 and ARM64.
- `japr-server.sh` picked the `gpu` profile on any NVIDIA GPU; it now needs a GPU with 24 GB or more.
- The llama.cpp containers showed as unhealthy because the image's healthcheck probes port 8080; compose now checks 8000.

### Added

- The home server runs on Windows with Docker Desktop: `japr-server.sh` works from Git Bash and prints the PC's LAN
  address and Windows paths. See [server/README.md](server/README.md#on-windows).

### Docs

- Corrected the public docs: privacy and security details (unsent recordings, context sent per mode, logs), licences
  of bundled components, preset names and the 12 GB RAM cutoff, OpenRouter (clean-up only), server updates and the
  DGX Spark, Cloudflare steps, and measured-versus-unverified performance figures.

## [0.2.1] - 2026-12-08

First public release.

### Engine and server

- Speech-to-text with Parakeet TDT 0.6B v3 and clean-up with a local LLM (Qwen3-30B-A3B on a GPU, OpenWhispr Text Edit 2B on a CPU).
- Context-aware styles, dictionary, snippets, Command Mode, learning from your edits, and history.
- An OpenAI-compatible `/v1/audio/transcriptions` route, so other dictation apps can use your server. See [docs/other-apps.md](docs/other-apps.md).
- **Shared engines:** invite people to your GPU for free. Each person gets their own token, a daily-minutes limit and
  private data. See [docs/sharing.md](docs/sharing.md).
- [`server/`](server/README.md): one-command home server on any Linux box with Docker; `gpu` or `cpu` profile picked automatically.
- [`stt/`](stt/): OpenAI-compatible speech-to-text service running Parakeet on the CPU.
- One-command deploy for an NVIDIA DGX Spark (`spark/deploy.sh`) with Cloudflare Tunnel publishing. Model servers
  listen on `127.0.0.1` by default.

### Windows app

- A native WPF app with a dictation bar, hub, tray icon, push-to-talk and hands-free modes.
- Three ways to run: your home server, this computer only, or your own API key. See [docs/topologies.html](docs/topologies.html).
- **This computer only:** Parakeet runs inside the app (670 MB model, downloaded on first **Save and test**); clean-up
  runs in Ollama with an OpenWhispr Text Edit model picked by RAM. `setup-local.ps1` sets it all up in one step.
- Every shortcut can be changed on the **Shortcuts** page, with layouts, a clash checker and practice mode.
  See [docs/shortcuts.md](docs/shortcuts.md).
- The dictation bar follows the active monitor, shows on every virtual desktop and can be dragged to any screen edge.
- Recordings that fail to send are kept encrypted on the PC and retried automatically when the engine is back.

### Downloads

- `Japr-win-x64.exe`, `Japr-win-arm64.exe`, `setup-local.ps1`, `japr-server.tar.gz`/`.zip`, `SHA256SUMS.txt`, and
  multi-arch images `ghcr.io/sivamatic/japr-engine` and `ghcr.io/sivamatic/japr-stt` (linux/amd64, linux/arm64).

### Project

- Apache-2.0 license, governance charter, code of conduct, security and privacy policies, contributing guide (DCO).
- CI, CodeQL, Dependabot, and a release workflow with build provenance attestation.
- The OpenWhispr Text Edit models are AGPL-3.0; Japr does not ship or modify them. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

[Unreleased]: https://github.com/sivamatic/japr/compare/v0.2.2...HEAD
[0.2.2]: https://github.com/sivamatic/japr/compare/v0.2.1...v0.2.2
[0.2.1]: https://github.com/sivamatic/japr/releases/tag/v0.2.1

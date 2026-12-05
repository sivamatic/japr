# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Release builds sign `Japr.exe` with Azure Artifact Signing and verify the signature, once the signing variables are configured.

### Fixed

- **Start at sign-in** is applied on every launch, so it keeps working if the exe moves or settings come from another install.

## [0.1.0] - 2026-12-04

First public release.

### Engine

- Speech-to-text with Parakeet TDT 0.6B v3 and clean-up with a local LLM (Qwen3-30B-A3B by default).
- Context-aware styles, dictionary, snippets, Command Mode, learning from your edits, and history.
- An OpenAI-compatible `/audio/transcriptions` route, so other dictation apps can use your engine.
- **Shared engines:** invite people to your GPU for free. Each person gets their own token, a daily-minutes limit and
  private data. Managed with `spark/share.sh` or `dictation-engine users`. See [docs/sharing.md](docs/sharing.md).
- One-command deploy for an NVIDIA DGX Spark (`spark/deploy.sh`) with Cloudflare Tunnel publishing. The model servers
  listen on `127.0.0.1` by default.

### Windows app

- A native WPF app with a dictation bar, hub, tray icon, push-to-talk and hands-free modes.
- Works with your engine, a shared invite link, your own API key, or free local presets (Speaches, Ollama).
- Every shortcut can be changed on the **Shortcuts** page, with layouts, a clash checker and practice mode.
  See [docs/shortcuts.md](docs/shortcuts.md).
- The dictation bar follows the active monitor, shows on every virtual desktop and can be dragged to any screen edge.
- Recordings that fail to send are kept encrypted on the PC and retried automatically when the engine is back.
- Shortcuts keep working after lock, unlock and resume; the keyboard hook runs on its own thread.

### Project

- Apache-2.0 license, governance charter, code of conduct, security and privacy policies, contributing guide (DCO).
- CI, CodeQL, Dependabot, and a release workflow with build provenance attestation.
- The Japr brand: icon, logo and social preview, built from [`tools/brand/build.py`](tools/brand/build.py).

[Unreleased]: https://github.com/sivamatic/japr/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/sivamatic/japr/releases/tag/v0.1.0

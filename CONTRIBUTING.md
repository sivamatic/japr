# Contributing

Thanks for helping. This project is free for everyone forever (see [GOVERNANCE.md](GOVERNANCE.md)), and every contribution keeps it that way.

## Ground rules

- Be kind. We follow the [Code of Conduct](CODE_OF_CONDUCT.md).
- **Sign off every commit** (Developer Certificate of Origin, <https://developercertificate.org>). Use `git commit -s`, which adds `Signed-off-by: Your Name <you@example.com>`. No CLA.
- **Never commit secrets, API keys, real recordings or other people's text.** Use `spark/.env` (git-ignored) and synthetic samples (`tools/make_samples.ps1`).
- **No telemetry, no paywalls, no shared keys.** PRs that add any of these will be closed.
- Open an issue before large changes, new dependencies or API changes. Architecture changes need an ADR in `docs/decisions.md`.

## Repo map

| Path | What | Language |
| --- | --- | --- |
| `engine/` | Dictation engine: speech-to-text, then LLM clean-up, styles, dictionary, snippets, Command Mode, learning, history, shared users | Python 3.10+, FastAPI |
| `apps/windows/` | Windows app: bar, hub, tray, hotkeys | C#, .NET 8, WPF |
| `spark/` | One-command deploy for an NVIDIA DGX Spark, Cloudflare Tunnel, sharing | Bash, Docker Compose, systemd |
| `tools/` | Latency and quality bench plus eval cases | Python |
| `prompts/` | Clean-up system prompt and seed dictionary | Text |
| `docs/` | Architecture, decisions, deployment, sharing | Markdown + HTML |

## Set up and test

```powershell
# Engine (any OS), from the repo root
python -m venv .venv; .venv\Scripts\pip install -e engine ruff
.venv\Scripts\python -m ruff check engine
.venv\Scripts\python -m unittest discover -s engine\tests

# Bench tool tests (tests\test_bench.py)
.venv\Scripts\python -m unittest discover -s tests

# Windows app (Windows, .NET 8 SDK)
dotnet test apps\windows\tests\Japr.Core.Tests
dotnet build apps\windows\src\Japr\Japr.csproj
```

You don't need a GPU to develop. The engine tests use fake model servers. To run the full app on any PC, start the engine and point it at a provider (`STT_URL`, `LLM_URL`, plus keys), or use the built-in Parakeet and Ollama locally.

## Pull requests

1. Fork, then branch from `master`.
2. Keep PRs small and focused. Add or update tests for behaviour you change.
3. CI must pass. Branch protection requires Deploy scripts, Engine (Python 3.10 and 3.12) and Windows app; please also fix any CodeQL or other CI failure.
4. Update the docs in the same PR, and add a line under **Unreleased** in `CHANGELOG.md`.
5. A committer or maintainer reviews. We aim to respond within 5 business days.

## Style

- **Python:** ruff (config in `engine/pyproject.toml`), type hints, line length 120.
- **C#:** `.editorconfig`, nullable enabled, no new warnings.
- **Comments:** only where the code needs clarification.
- **Docs:** short sentences, tables over walls of text, real file paths.

## Changing model defaults

Run `tools/dictation_bench.py` before and after the change, and paste both results into the PR. A new default must match or beat the current one on the eval score and on p95 latency.

## Good first issues

Look for the `good first issue` label. Ideas: more app categories in `engine/dictation_engine/context.py`, more eval cases in `tools/eval_cases.jsonl`, and translations of the prompt rules.

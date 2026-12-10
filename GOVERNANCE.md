# Governance

## Charter: free for everyone, forever

These rules bind the project. Changing them needs every maintainer to agree and a 30-day public comment period.

1. **No one pays to use this project.** No paid tiers, no feature gates, no "pro" build, no hosted plan we charge for.
2. **No telemetry.** The apps and the engine never send usage, crash or analytics data anywhere. Network calls go only to the engine or providers the user configured.
3. **Your data stays where you put it.** Audio is not stored, except recordings that fail to send, which the Windows app keeps encrypted on the PC with their context for up to 7 days (this can be turned off). Text history is on by default, lives only on the engine or device the user chose, and can be turned off or deleted.
4. **No API keys in the code.** We never ship a shared key. Free access comes from local models, your own GPU, or someone who shares theirs (see [docs/sharing.md](docs/sharing.md)).
5. **Open by default.** Code, models, prompts, evals and decisions are public. Decisions are recorded as ADRs in [docs/decisions.md](docs/decisions.md).

The Apache-2.0 license lets anyone, including companies, fork and sell their own builds. The charter binds this project, not forks.

## Roles

| Role | Who | Can |
| --- | --- | --- |
| Contributor | Anyone who opens an issue or PR | Propose changes, review, vote with 👍 |
| Committer | Contributors with sustained, good-quality merged work | Review and merge PRs in their area (see `.github/CODEOWNERS`) |
| Maintainer | Listed in [MAINTAINERS.md](MAINTAINERS.md) | Merge anywhere, cut releases, change governance, enforce the Code of Conduct |

- **Becoming a committer:** about 5 merged non-trivial PRs and a maintainer nomination. No maintainer objects within 7 days.
- **Becoming a maintainer:** existing maintainers agree by consensus.
- **Stepping down:** anyone can step down at any time. Maintainers inactive for 12 months move to emeritus.

## How decisions are made

| Change | Process |
| --- | --- |
| Bug fix, docs, small feature | One approving review from a committer or maintainer |
| New feature, new API route, new dependency | Issue first, then a PR with one maintainer approval |
| Architecture, model defaults, data handling, security | ADR PR in `docs/decisions.md`, open for at least 7 days, maintainer consensus |
| Charter or governance | Every maintainer agrees, plus 30 days of public comment |

- **Lazy consensus:** silence after the review window counts as agreement.
- **If consensus fails:** maintainers vote, and a simple majority wins. With a single maintainer, that maintainer decides and records the reason in the ADR.

## Releases

- Semantic versioning. The engine API (`/v1/*`) is stable from 1.0. Breaking changes need a major version and a migration note.
- Every release has a `CHANGELOG.md` entry, tagged source, and build artifacts produced by CI.
- Model defaults can change in minor releases if `tools/dictation_bench.py` shows equal or better quality and latency.

## Trademarks

We name other products only to compare or to say we're compatible, for example "an open alternative to Wispr Flow". We don't use their logos or suggest they endorse us.

# Roadmap

Japr is free, self-hosted dictation with the feel of Wispr Flow. This page lists what makes it
different today and what comes next. Dates are not promised; open a Discussion to help shape the order.

## What only we do (as of Dec 2026)

| Feature | Status |
| --- | --- |
| **One engine for all your devices.** Dictionary, snippets, styles and history follow you across devices. | Built |
| **Free shared engines.** Invite family or a team to your GPU with per-person limits and private data. | Built |
| **Pick your brain per setup.** Your GPU, someone's shared engine, your own API key, or free local models. | Built |
| **OpenAI-compatible endpoint.** Other dictation apps with a custom speech-to-text URL (such as OpenWhispr) can use your engine. | Built |
| **Evals in the repo.** A bench and eval cases to check clean-up model changes (run by hand before a change; not in CI). | Built |
| **Shortcuts you fully own.** Record any key, choose hold, toggle or double-tap, apply one-click layouts, catch clashes with Windows before they bite, and rehearse in practice mode. | Built (Windows) |

## Next

| Item | Why |
| --- | --- |
| **Privacy receipt** for every dictation: where the audio went, which model ran, what was stored | Trust you can check |
| **Offline fallback** to a small on-device model when the engine cannot be reached | Dictation never just fails |
| **Personal style** learned from your edits, not only word fixes | Text that sounds like you |
| **macOS app** | Platform parity |
| **Android keyboard** | Dictate into any app on the phone |
| **Our own Parakeet image on the Spark too.** `japr-stt` already ships for `server/`; the Spark still uses a third-party image | Supply-chain safety |
| **Signed Windows installer** with auto-update | Easy, safe install |

## Not planned

- Paid tiers, ads or telemetry (see the charter in [GOVERNANCE.md](GOVERNANCE.md)).
- A shared API key shipped inside the app. Keys get extracted and someone has to pay for them.

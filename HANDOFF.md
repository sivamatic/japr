# Handoff

As of 4 Dec 2026 · Maintainer: [@sivamatic](https://github.com/sivamatic)

## Status

| Item | State |
| --- | --- |
| Decisions (client, models, serving, network, engine, client stacks) | ✅ Done · `docs/decisions.md` ADR-1 to ADR-11 |
| Product spec and Wispr parity matrix | ✅ `docs/product-spec.md` |
| Dictation engine (styles, dictionary, snippets, Command Mode, learning, history, OpenAI route) | ✅ Written · 19 unit tests pass · end-to-end smoke test passes with fake model servers |
| Windows dogfood client (Python) | ✅ Written · 2 unit tests pass · superseded by the Windows app |
| **Windows app** (`apps/windows`, WPF .NET 8): bar, hub, tray, customizable shortcuts (`docs/shortcuts.md`), Command Mode, hands-free, learn from edits, Spark or BYOK | ✅ Builds with 0 warnings · 61 unit tests pass · Shortcuts page checked with UI Automation (record, practice, sliders keep saved values) · live round trip against the real engine (stub models) passes · debug and published exe launch and render in light and dark · ⬜ not yet used with a real mic and Spark |
| One-command Spark deploy + Cloudflare Tunnel (`spark/deploy.sh`, `quick-tunnel.sh`, cloudflared in Compose) | ✅ Written · bash syntax and Compose config checked · ⬜ not run on the Spark |
| Spark setup, systemd units, Compose, firewall, health check | ✅ Written · bash syntax checked · unit templates render |
| Bench and eval tool + 10 eval cases | ✅ Written · 7 unit tests pass against a mock server |
| Spoken test clips | ✅ `tools/make_samples.ps1` works (11 clips, one 13.9 s) |
| macOS app | ⬜ Next · reuse `Japr.Core` logic and the engine API |
| Android app | ⬜ P2 · plan in `clients/android/README.md` · needs JDK 17 + Android Studio |
| Run on the real Spark | ⬜ Not done (no Spark access from this machine) |
| Measured latency and eval score | ⬜ Not done |

## Phases

| Phase | Scope | Done when | Owner |
| --- | --- | --- | --- |
| P0 | Spark models + engine + one-command deploy + Cloudflare | Runbook below complete | Siva |
| P1 | Windows app (`apps/windows`) | ✅ Built. Done for real when used daily for one week with the Spark | Siva |
| P1b | macOS app | Parity rows 1–14, 16, 18 in `docs/product-spec.md` | Siva |
| P2 | Android bubble app | Dictation into WhatsApp, Gmail, Teams with the right style; p95 ≤ 2 s on mobile data | Siva |
| P3 | Extras: offline fallback, file tagging, multi-language routing, team sharing | Each row in the spec marked ✅ | Siva |

## Runbook (about 1 hour)

| # | Where | Step | Done when |
| --- | --- | --- | --- |
| 1 | Spark | Clone the repo to `~/japr`. Run `cp spark/.env.example spark/.env`, then set `LLM_API_KEY` and `ENGINE_TOKEN` (`openssl rand -hex 24` each). For a public URL also set `CLOUDFLARE_TUNNEL_TOKEN` and `PUBLIC_HOSTNAME` (`docs/deployment.md`) | `.env` filled in |
| 2 | Spark | `./spark/deploy.sh --with-small` (builds llama.cpp, installs units, starts Parakeet, engine and cloudflared, runs the health check) | Final block prints "Connect your app" with the Engine URL |
| 3 | Spark | Pin the Parakeet and cloudflared image digests in `spark/docker-compose.yml` | `docker images --digests` values copied |
| 4 | Spark | If not using Tailscale: `./spark/firewall.sh`. Make sure ufw allows SSH before you enable it | Ports reachable only from the laptop (and `ENGINE_ALLOW` devices for 8080) |
| 5 | Spark | `./spark/healthcheck.sh` | Eval 10/10 (or note the failures); engine returns cleaned text |
| 6 | Laptop | `powershell -File tools\make_samples.ps1`, then `python tools\dictation_bench.py --runs 5 e2e samples\long-15s.wav` | p95 end-to-end recorded below |
| 7 | Laptop | A/B: `python tools\dictation_bench.py --llm-url http://<spark>:8001/v1 --llm-model cleanup-small --runs 3 cleanup` | Winner chosen and recorded below |
| 8 | Laptop | `apps\windows\publish.ps1 -Test`, run `dist\Japr.exe`, Settings → Engine URL + token → Save and test | "✓ Connected to engine"; dictating into Notepad, Outlook and Teams works with formal vs casual style; Ctrl+Win+Space and Command Mode work; a changed shortcut on the Shortcuts page works straight away |
| 9 | Laptop | Record 5 real clips of yourself (fast speech, jargon, a list) and run `e2e` on them | Real-voice results recorded |
| 10 | Laptop | Add snippets and dictionary terms: `curl -H "Authorization: Bearer $T" -H "Content-Type: application/json" -d '{"cue":"my calendly","text":"https://..."}' http://<spark>:8080/v1/snippets` | Saying the cue pastes the snippet verbatim |

## Acceptance criteria

| Metric | Target | Measured |
| --- | --- | --- |
| End-to-end p95, 15 s clip (`e2e --runs 5`) | ≤ 1.5 s | _fill in_ |
| Clean-up eval | 10/10 (≥ 9/10 acceptable, with a note) | _fill in_ |
| Speech-to-text on own voice (5 clips) | No term errors after the dictionary is added | _fill in_ |
| Daily use for one week | Prefer it over Win+H | _fill in_ |

## If something fails

| Symptom | Likely cause | Fix |
| --- | --- | --- |
| `no kernel image is available` | llama.cpp built for the wrong architecture | Rebuild; the setup script uses `121a`, and needs CUDA 13 |
| Clean-up slow (> 2 s) | Model is thinking, or the wrong model is loaded | Check `--reasoning-budget 0`; check that `/v1/models` shows `cleanup` |
| Clean-up answers the question or obeys the dictation | Prompt too weak for this model | Tighten `prompts/cleanup-system-prompt.txt`; re-run the eval |
| OpenWhispr 404 on transcription | Server URL path | Try the URL with and without `/v1` |
| Parakeet container exits | NGC key, or GPU not visible to Docker | `docker logs parakeet-asr`; check the NVIDIA Container Toolkit |
| Ports reachable from the LAN despite ufw | Docker bypasses ufw | Run `spark/firewall.sh` (DOCKER-USER rule) or bind to Tailscale |
| Non-English dictation is poor | Parakeet v3 covers only 25 European languages | Switch speech-to-text to Whisper large-v3-turbo |
| Client gets 401 from the engine | Missing or wrong `ENGINE_TOKEN` | Match the client's token to `spark/.env` |
| Client gets 502 from the engine | Parakeet or llama-server down, or wrong URL in the unit | `systemctl --user cat dictation-engine`; check ports 8010 and 8000 |
| Text pasted twice-cleaned or odd via OpenWhispr | OpenWhispr's clean-up is still on while pointed at the engine | Turn its clean-up off (`client/openwhispr-setup.md`, option A) |
| Ctrl+Win opens the Start menu | The app isn't running, or a window running as admin has focus | Check the tray icon; the app can't hook keys inside elevated windows |
| App says "Blocked by Cloudflare Access" or "Got an HTML page instead of the engine" | Access is on and the service token is missing | Settings → Cloudflare Access service token |
| App says "Cloudflare tunnel is down" | cloudflared not running (HTTP 530) | `docker logs cloudflared` on the Spark |

## Open items

| Item | Owner |
| --- | --- |
| Run steps 1–10 and fill in the measured values | Siva |
| Use the Windows app daily for a week; log issues | Siva |
| Code-sign the exe (or an MSIX) before sharing it | Siva |
| Decide on the macOS stack (Swift native vs Avalonia reusing `Japr.Core`) | Siva |
| Install JDK 17 + Android Studio, start P2 | Siva |
| Add eval cases for the `code` style and snippets | Siva |
| Confirm policy before using on a managed work laptop | Siva |
| Optional: measure Canary-Qwen-2.5B if English accuracy disappoints | Siva |

## Not verified (treat as estimates)

- End-to-end latency of about 1–1.3 s: calculated from published Spark benchmarks, not measured.
- That `openwhispr-cleanup-4b` is faster or better: not tested.
- The exact OpenWhispr settings labels: taken from its docs and code (via DeepWiki).
  - Labels may differ slightly by version.
- That the community Parakeet image is up to date and safe: review its Dockerfile before relying on it.

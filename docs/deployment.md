# Deployment

Two ways to run the home server. Either way, only the dictation engine is ever reachable; the model servers stay private.

| Server | Use | Models |
| --- | --- | --- |
| Any Linux box with Docker, x64 or ARM64, GPU or not, or a Windows PC with Docker Desktop | [`server/japr-server.sh`](../server/README.md) with prebuilt multi-arch images | Parakeet on the CPU; Qwen3-30B-A3B on an NVIDIA GPU, or OpenWhispr 2B without one |
| DGX Spark | `spark/deploy.sh` (this page): native llama.cpp build for GB10, systemd services | Parakeet on the GPU; Qwen3-30B-A3B |

The rest of this page covers the Spark. Cloudflare Tunnel and the security layers apply to both; with `server/`, put the tunnel token in `server/.env` and route the hostname to `http://engine:8080`.

```mermaid
flowchart LR
  app[Windows app] -->|HTTPS + Bearer token| cf[Cloudflare edge<br/>TLS, optional Access, WAF]
  cf -->|outbound tunnel| cfd[cloudflared<br/>container, host network]
  subgraph spark[DGX Spark]
    cfd -->|http://127.0.0.1:8080| eng[Dictation engine :8080]
    eng --> stt[Parakeet STT :8010]
    eng --> llm[llama-server :8000]
  end
```

## What runs where

| Service | Port | Bound to | Public? | Auth |
| --- | --- | --- | --- | --- |
| Dictation engine (systemd user) | `ENGINE_PORT` 8080 | `SPARK_BIND` | Yes, only through the tunnel | `Authorization: Bearer ENGINE_TOKEN` |
| llama-server clean-up LLM (systemd user) | `LLM_PORT` 8000 | `MODEL_BIND` (127.0.0.1) | Never | `LLM_API_KEY` |
| llama-server A/B model (optional) | `SMALL_PORT` 8001 | `MODEL_BIND` (127.0.0.1) | Never | `LLM_API_KEY` |
| Parakeet STT (Docker) | `STT_PORT` 8010 | `MODEL_BIND` (127.0.0.1) | Never | None, keep private |
| cloudflared (Docker, profile `public`) | none inbound | host network, outbound only | Is the public path | `CLOUDFLARE_TUNNEL_TOKEN` |

The model servers listen only on `127.0.0.1` by default (`MODEL_BIND`), so only the engine can reach them. If an app on another machine needs the models directly (the "Spark model servers (LAN)" presets), set `MODEL_BIND` to the same value as `SPARK_BIND` and run `./spark/firewall.sh`.

## One-command deploy

Run these from a git clone (`git clone https://github.com/sivamatic/japr`); `spark/` is not in the release bundle.

```bash
cp spark/.env.example spark/.env    # set LLM_API_KEY, ENGINE_TOKEN (openssl rand -hex 24)
./spark/deploy.sh                   # or: bash spark/deploy.sh (if not executable)
```

| Flag | Effect |
| --- | --- |
| `--with-small` | Also install the 4B A/B model |
| `--skip-build` | Skip `setup-spark.sh` (llama.cpp build, systemd units) |
| `--show-token` | Print `ENGINE_TOKEN` in the final block |

Steps: check `.env` secrets → `setup-spark.sh` → `docker compose up -d` (+ `--profile public` if `CLOUDFLARE_TUNNEL_TOKEN` is set) → wait for llama-server, STT and engine → `healthcheck.sh` → print **Connect your app** (Engine URL + how to read the token).

Wait limits (seconds, override in the shell): `LLM_WAIT=1800`, `STT_WAIT=900`, `ENGINE_WAIT=120`. The first run downloads the models.

## Cloudflare Tunnel (named, permanent)

| # | Step |
| --- | --- |
| 1 | Cloudflare dashboard → **Networking** → **Tunnels** → **Create a tunnel** |
| 2 | Choose the **Docker** connector and copy the token (the long string after `--token`) |
| 3 | In `spark/.env`: `CLOUDFLARE_TUNNEL_TOKEN=<token>` and `PUBLIC_HOSTNAME=dictation.example.com` |
| 4 | Select the tunnel → **Routes** tab → **Add route** → **Published application**: `dictation.example.com`, **Service URL** `http://127.0.0.1:8080` |
| 5 | `./spark/deploy.sh` (starts the `cloudflared` container) |
| 6 | In the app: Engine URL `https://dictation.example.com`, token from `spark/.env` |

If `SPARK_BIND` is not `0.0.0.0` (for example a Tailscale IP), the engine does not listen on 127.0.0.1: use `http://<SPARK_BIND>:8080` as the Service URL in step 4. Never route 8000, 8001 or 8010.

Image: `cloudflare/cloudflared:2026.11.2` (multi-arch, arm64 included). After the first pull, pin the digest: `docker images --digests cloudflare/cloudflared`.

## Quick tunnel (testing only)

```bash
./spark/quick-tunnel.sh
```

Prints a random `https://<name>.trycloudflare.com` URL. No account or domain needed. The URL changes on every run and dies with Ctrl+C. Don't give it to anyone; use the named tunnel for real use.

## Security layers

| Layer | Where | What it stops |
| --- | --- | --- |
| TLS at the Cloudflare edge | Cloudflare | Eavesdropping; no inbound port opened on the Spark |
| Cloudflare Access, Service Auth policy (optional) | Cloudflare | Anyone without `CF-Access-Client-Id` / `CF-Access-Client-Secret` headers; the app can send them |
| Engine bearer token | Engine | Requests without `ENGINE_TOKEN` (all routes except `/health`) |
| 25 MB upload cap | Engine | Oversized audio (HTTP 413) |
| WAF rate-limit rule (suggested) | Cloudflare → Security → WAF → Rate limiting | Token guessing and floods; e.g. 60 requests/min per IP on the hostname |
| Private model ports | `SPARK_BIND`, never in the tunnel | Direct use of STT/LLM from the internet |
| `spark/firewall.sh` | Spark (ufw + DOCKER-USER) | Other LAN devices reaching 8000/8001/8010/8080 |

To add Access: Zero Trust → Access controls → Service credentials → **Service Tokens** → create; then Access controls → Applications → self-hosted app on `PUBLIC_HOSTNAME` with a **Service Auth** policy including that token. Put the ID and secret in the app (and in `CF_ACCESS_CLIENT_ID` / `CF_ACCESS_CLIENT_SECRET` in `spark/.env` so `healthcheck.sh` can pass).

## Bring your own key (no Spark)

The Windows app can skip the Spark entirely and use Groq, OpenAI or any OpenAI-compatible endpoint. See `apps/windows/README.md`.

## Troubleshooting

| Symptom | Likely cause | Fix |
| --- | --- | --- |
| Cloudflare error **1033** | `cloudflared` not running or bad token | `docker logs cloudflared`; check `CLOUDFLARE_TUNNEL_TOKEN`; re-run `deploy.sh` |
| **502** Bad Gateway | Tunnel up, but the route can't reach the engine | Route must be `http://127.0.0.1:8080` (or `SPARK_BIND`); `systemctl --user status dictation-engine` |
| **401** | Missing or wrong bearer token | Copy `ENGINE_TOKEN` from `spark/.env` into the app |
| **403** from Cloudflare | Access is on and service token headers are missing | Add `CF-Access-Client-Id` / `CF-Access-Client-Secret` in the app |
| **413** | Audio over 25 MB | Shorter clip; normal dictation is far below this |
| **524** / timeouts | Request took over Cloudflare's 100 s proxy read timeout | Dictation returns in seconds, so 100 s is fine; check `journalctl --user -u llama-cleanup` if it happens |
| Public check fails in `healthcheck.sh` | DNS not propagated, wrong `PUBLIC_HOSTNAME`, or Access on | It's a warning only; fix the above and re-run |

## Unverified

- Cloudflare dashboard menu names change often; step labels above match the docs as of Dec 2026 but were not clicked through.
- `cloudflare/cloudflared:2026.11.2` tag and arm64 manifest were confirmed on Docker Hub; not yet pulled on the Spark.
- Not yet run end to end on the Spark.

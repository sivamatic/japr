# Japr home server

One server for every computer in the house. Runs on any 64-bit Linux box with Docker, x86-64 or ARM64.

| What runs | Image | Where |
|---|---|---|
| Dictation engine (styles, dictionary, snippets, commands, sharing) | `ghcr.io/sivamatic/japr-engine` | port 8080, the only one published |
| Speech-to-text: NVIDIA Parakeet TDT 0.6B v3, 25 languages | `ghcr.io/sivamatic/japr-stt` | internal network |
| Clean-up model | `ghcr.io/ggml-org/llama.cpp` | internal network |

All three images are multi-arch, so the same commands work on an Intel/AMD PC, a Raspberry Pi 5, an Ampere box or a DGX Spark.

## Pick a profile

| Profile | Hardware | Clean-up model | Commands ("make this shorter") |
|---|---|---|---|
| `gpu` | NVIDIA GPU with 24 GB+ (RTX 3090/4090/5090) and the [NVIDIA Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) | Qwen3-30B-A3B, 18 GB download | Yes |
| `cpu` | No GPU: mini PC, NAS, old laptop. 8 GB RAM is enough | OpenWhispr 2B, 1.3 GB download | No, clean-up only |

`./japr-server.sh` picks `gpu` when `nvidia-smi` works and `cpu` otherwise. On the CPU, a 5-second clip takes about 1 second end to end on a modern 8-core machine.

DGX Spark owners: [`spark/deploy.sh`](../spark/deploy.sh) builds llama.cpp natively for GB10 and is faster than the `gpu` profile.

## Start

From a release (no git needed):

```bash
curl -fLO https://github.com/sivamatic/japr/releases/latest/download/japr-server.tar.gz
tar -xzf japr-server.tar.gz && cd japr-server
./japr-server.sh
```

From a clone: `./server/japr-server.sh`.

The first start creates `.env` with a random `ENGINE_TOKEN`, downloads the models into Docker volumes and waits until everything answers. It ends by printing the engine URL.

## Connect the computers

On each computer: Japr → Settings → Connection → **My home server (private)**.

| Field | Value |
|---|---|
| Engine URL | `http://<server-ip>:8080` (printed by the script) |
| Engine token | `ENGINE_TOKEN` from `.env`, or a personal token (below) |

Give each person their own token, so you can limit or remove them later:

```bash
docker compose -f docker-compose.yml exec engine dictation-engine users add priya
```

## Reach it from outside the house

| Option | How | When |
|---|---|---|
| [Tailscale](https://tailscale.com/download) | Install on the server and each laptop, use `http://<tailscale-name>:8080` | Simplest. Nothing is exposed to the internet |
| [Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/) | Create a tunnel, route your hostname to `http://engine:8080`, put the token in `CLOUDFLARE_TUNNEL_TOKEN` and `PUBLIC_URL` in `.env`, run the script again | You want an `https://` address without installing anything on the clients |

Don't forward port 8080 on your router: the engine speaks plain HTTP.

## Manage

| Task | Command |
|---|---|
| Stop | `./japr-server.sh stop` |
| Update to the newest images | `./japr-server.sh update` |
| Follow logs | `./japr-server.sh logs` |
| Switch profile | `./japr-server.sh gpu` or `./japr-server.sh cpu` |
| Pin a version | `JAPR_VERSION=0.2.1` in `.env` |
| Turn history off | `HISTORY_ENABLED=0` in `.env` |

Every setting is documented in [`.env.example`](.env.example).

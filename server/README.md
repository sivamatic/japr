# Japr home server

One server for every computer in the house. Runs on any 64-bit Linux box with Docker, x86-64 or ARM64, or on a Windows PC with Docker Desktop ([see below](#on-windows)).

| What runs | Image | Where |
|---|---|---|
| Dictation engine (styles, dictionary, snippets, commands, sharing) | `ghcr.io/sivamatic/japr-engine` | port 8080, the only one published |
| Speech-to-text: NVIDIA Parakeet TDT 0.6B v3, 25 languages | `ghcr.io/sivamatic/japr-stt` | internal network |
| Clean-up model | `ghcr.io/ggml-org/llama.cpp` | internal network |

All three images are multi-arch, so the same commands work on an Intel/AMD PC, a Raspberry Pi 5 or an Ampere box.

## Pick a profile

| Profile | Hardware | Clean-up model | Commands ("make this shorter") |
|---|---|---|---|
| `gpu` | NVIDIA GPU with 24 GB+ (RTX 3090/4090/5090) and the [NVIDIA Container Toolkit](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) | Qwen3-30B-A3B, 18 GB download | Yes |
| `cpu` | No GPU: mini PC, NAS, old laptop. 8 GB RAM is enough | OpenWhispr 2B, 1.3 GB download | No, clean-up only |

`./japr-server.sh` picks `gpu` when an NVIDIA GPU has 24 GB or more of memory and `cpu` otherwise. On the CPU, expect 2–3 s per dictation on our test PC (ARM64); it depends on the CPU.

DGX Spark owners: the `gpu` profile's `server-cuda` image is built for CUDA 12, and the Spark's GB10 needs CUDA 13. Use [`spark/deploy.sh`](https://github.com/sivamatic/japr/blob/master/spark/deploy.sh) instead, which builds llama.cpp natively for GB10. It needs a git clone of the repo; it isn't in the release bundle.

## Start

From a release (no git needed):

```bash
curl -fLO https://github.com/sivamatic/japr/releases/latest/download/japr-server.tar.gz
tar -xzf japr-server.tar.gz && cd japr-server
./japr-server.sh
```

From a clone: `./server/japr-server.sh`.

The first start creates `.env` with a random `ENGINE_TOKEN`, downloads the models into Docker volumes and waits until everything answers. It ends by printing the engine URL.

### On Windows

Tested on Windows 11 x64 with Docker Desktop and the `cpu` profile (about 1 s per dictation on that PC's CPU).

1. Install [Docker Desktop](https://docs.docker.com/desktop/setup/install/windows-install/) and [Git for Windows](https://git-scm.com/downloads/win) (for Git Bash), then start Docker Desktop.
2. Download `japr-server.zip` from the [latest release](https://github.com/sivamatic/japr/releases/latest) and extract it.
3. Open **Git Bash** in the extracted `japr-server` folder and run `./japr-server.sh`. It prints the PC's LAN address to use as the engine URL.

Good to know:

- The server runs only while Docker Desktop is running and the PC is awake. To keep it up, turn on Docker Desktop → Settings → General → "Start Docker Desktop when you sign in to your computer" and stop the PC from sleeping. The containers restart on their own when Docker starts.
- Docker Desktop adds a Windows Firewall rule for itself when it's installed. If other computers still can't connect, allow inbound TCP 8080 on private networks.
- We haven't tested the `gpu` profile on Windows (Docker Desktop supports NVIDIA GPUs through WSL 2), or Windows on Arm.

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
| Re-pull the images for your `JAPR_VERSION` and restart | `./japr-server.sh update` |
| Move to a new release | Set `JAPR_VERSION` in `.env` to the new tag (for example `0.2.2`), then `./japr-server.sh update`. Or download the new bundle, copy your `.env` into it and set `JAPR_VERSION` there to the new tag |
| Follow logs | `./japr-server.sh logs` |
| Switch profile | `./japr-server.sh gpu` or `./japr-server.sh cpu` |
| Pin a version | A release bundle already pins `JAPR_VERSION` to its release tag. `latest` follows every release |
| Turn history off | `HISTORY_ENABLED=0` in `.env` |

Every setting is documented in [`.env.example`](.env.example).

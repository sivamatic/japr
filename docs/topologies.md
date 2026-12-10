# Japr · Three ways to run it

As of 6 Dec 2026 · Visual version: [`topologies.html`](topologies.html)

Same app, same clean-up. The only choice is **where the two models run**: speech-to-text (Parakeet) and clean-up (a small LLM).

| | 1. Home server | 2. This computer only | 3. Your own key |
| --- | --- | --- | --- |
| **For** | A household or team with one always-on box | One person, one computer | People with no GPU who already pay for an API |
| **Models run on** | Your server (any Linux, x64 or ARM64, or Windows with Docker Desktop) | Your PC (Windows today; macOS next; iOS and Android coming soon) | Groq, OpenAI or any OpenAI-compatible URL |
| **You need** | Docker. An NVIDIA GPU with 24 GB+ for the big model and Command Mode; CPU only works for dictation | 8 GB RAM or more, and about 2 GB for models, plus Ollama (more with 4B) | An API key |
| **Audio goes to** | Your server | Nowhere | That provider |
| **Speed per dictation** | About 0.5 s with the `gpu` profile, 2–3 s with `cpu` (measured on our test PC: ARM64, 24 GB NVIDIA GPU) | Depends on hardware | Depends on the provider |
| **Cost** | Free | Free | Your provider's price |

## 1. Home server (client–server)

```mermaid
flowchart LR
  subgraph home[Your home or office]
    L1[Laptop] -->|"http://192.168.x.x:8080"| E
    L2[Desktop] --> E
    subgraph gpu[Server]
      E[Engine :8080] --> P[Parakeet, private]
      E --> Q["Qwen3-30B-A3B (GPU) or OpenWhispr 2B (CPU), private"]
    end
  end
  R[Laptop away from home] -->|"Tailscale, or HTTPS via Cloudflare Tunnel"| E
```

- One always-on box runs both models. Every device on the network points at it.
- Your dictionary, snippets, styles and history live on the server, so every device shares them. You can invite family or a team ([sharing.md](sharing.md)).
- Best quality with a GPU: the clean-up model is Qwen3-30B-A3B, 15× larger than the on-device one. Without a GPU the server runs OpenWhispr 2B, the same quality as on-device, but every device shares the dictionary.
- Set up with one command: download `japr-server.tar.gz` from the latest release and run `./japr-server.sh` ([server/README.md](../server/README.md); on Windows, `japr-server.zip` and Git Bash). A DGX Spark can use `./spark/deploy.sh` from a git clone (`git clone https://github.com/sivamatic/japr`) ([deployment.md](deployment.md)). On each device: Settings → Connection → **My home server (private)**.

How devices reach it:

| Where you are | Use | Why |
| --- | --- | --- |
| Same network | `http://<server-ip>:8080` + token | Fastest. Nothing to set up |
| Away from home (just you) | [Tailscale](https://tailscale.com): `http://<tailscale-ip>:8080` | Private and encrypted, no ports opened, free for personal use |
| Away from home (others, or no Tailscale) | Cloudflare Tunnel: `https://dictation.<your-domain>` | A public HTTPS address. The tunnel dials out, so no router port forwarding is needed |

> Never forward port 8080 (or 8000, 8010) on your router. Use Tailscale or the tunnel instead.

## 2. This computer only (local)

```mermaid
flowchart LR
  subgraph pc[Your PC]
    A["Japr app (built-in engine)"] --> P["Parakeet, built into the app (670 MB)"]
    A --> O["OpenWhispr 2B via Ollama (1.3 GB)"]
  end
```

- Nothing leaves the computer. Works offline once the models are downloaded.
- One step: download `setup-local.ps1` from the latest release and run it. It installs the app, Ollama and both models, and sets everything below.
- Or by hand: Settings → Connection → **Bring your own key / endpoint**. Speech: **Parakeet on this PC (built-in, free)**. Clean-up: **Ollama on this PC: OpenWhispr 2B (free)**, or **Ollama on this PC: OpenWhispr 0.8B, 8 GB PCs (free)** (`setup-local.ps1` picks 0.8B under 12 GB RAM and 2B otherwise). Save and test downloads Parakeet on first use.

| Platform | Status |
| --- | --- |
| Windows 10/11 (x64 and ARM64) | Available |
| macOS (Apple Silicon) | Next |
| iOS, Android | Coming soon |

| Your PC | Clean-up model | Pull |
| --- | --- | --- |
| 12 GB RAM or more (default) | OpenWhispr 2B | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-2b-GGUF:Q4_K_M` |
| Under 12 GB RAM (default) | OpenWhispr 0.8B | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-0.8b-GGUF:Q8_0` |
| A GPU, or you dictate code | OpenWhispr 4B | `ollama pull hf.co/OpenWhispr/openwhispr-text-edit-4b-GGUF:Q4_K_M` |

Limits: Command Mode needs a general model (pick Custom); Parakeet covers 25 European languages; the dictionary stays on this PC.

## 3. Your own key (optional)

In Settings → Connection → **Bring your own key / endpoint**, pick Groq or OpenAI and paste a key, or choose Custom for any OpenAI-compatible URL. OpenRouter covers clean-up only; pair it with Groq, OpenAI or **Parakeet on this PC (built-in, free)** for speech. Audio and text go to that provider; the dictionary stays on this PC.

## Which one?

| | Home server | This computer | Your key |
| --- | --- | --- | --- |
| Best clean-up quality | Yes | Good | Depends on model |
| Several devices share one dictionary | Yes | No | No |
| Invite family or a team | Yes | No | No |
| Works with no internet | On the home network | Yes | No |
| Command Mode | With a GPU | Needs a general model | Yes |
| Audio stays with you | Yes | Yes | No |

Start with **this computer only**. Move to a home server when you want the bigger model or more than one device.

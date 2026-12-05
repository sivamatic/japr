# Third-party notices

This repository does not include any model weights or third-party binaries. These are downloaded at install time, or are used through their APIs, under their own licenses.

## Models (downloaded by `spark/deploy.sh`)

| Model | Used for | License | Notes |
| --- | --- | --- | --- |
| NVIDIA Parakeet TDT 0.6B v3 (`nvidia/parakeet-tdt-0.6b-v3`) | Speech-to-text | CC BY 4.0 | Attribution required. If you redistribute weights, credit NVIDIA and link the license |
| Qwen3-30B-A3B (GGUF) | Clean-up and Command Mode | Apache-2.0 | From the Qwen team (Alibaba Cloud) |
| Smaller Qwen3 option (`--with-small`) | Faster clean-up | Apache-2.0 | |

Check each model card before you redistribute anything. The licenses above were read in Nov 2026.

## Runtime software (installed or pulled, not vendored)

| Component | License | Used by |
| --- | --- | --- |
| llama.cpp (`llama-server`) | MIT | Spark: serving the LLM |
| Parakeet server image (`martinb78/parakeet-tdt-v3-spark`) | See the image's source repo | Spark: serving speech-to-text |
| cloudflared | Apache-2.0 | Spark: tunnel |
| FastAPI, Uvicorn, HTTPX, python-multipart | MIT / BSD-3-Clause | Engine |
| .NET 8 runtime and WPF | MIT | Windows app |
| xUnit, coverlet | Apache-2.0 / MIT | Windows app tests only |

## Optional local tools (users install them)

| Tool | License |
| --- | --- |
| Ollama | MIT |
| Speaches | MIT |

If you find a missing or wrong entry, please open an issue.

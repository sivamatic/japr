# Third-party notices

**The repository** (source code) does not include any model weights or third-party binaries. Models are downloaded at install time, or used through their APIs, under their own licenses.

**The release artifacts** do bundle third-party software (see [Bundled in release artifacts](#bundled-in-release-artifacts)): the Windows exe is self-contained, and the `japr-stt` and `japr-engine` images contain their Python dependencies.

## Models (downloaded by `spark/deploy.sh`)

| Model | Used for | License | Notes |
| --- | --- | --- | --- |
| NVIDIA Parakeet TDT 0.6B v3 (`nvidia/parakeet-tdt-0.6b-v3`) | Speech-to-text | CC BY 4.0 | Attribution required. If you redistribute weights, credit NVIDIA and link the license |
| Qwen3-30B-A3B (GGUF) | Clean-up and Command Mode | Apache-2.0 | From the Qwen team (Alibaba Cloud) |
| OpenWhispr Text Edit 4B (`--with-small`, `OpenWhispr/openwhispr-text-edit-4b-GGUF`) | Optional A/B clean-up model | AGPL-3.0 | Downloaded by `setup-spark.sh`, never bundled or modified by Japr |

## Models (downloaded on the user's PC for on-device mode)

| Model | Used for | License | Notes |
| --- | --- | --- | --- |
| Parakeet TDT 0.6B v3, int8 ONNX export (`csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8`) | Built-in speech-to-text in the Windows app | CC BY 4.0 | Derived from NVIDIA's model. Downloaded by the app, not bundled |
| OpenWhispr Text Edit 0.8B / 2B / 4B (GGUF, `OpenWhispr/openwhispr-text-edit-*-GGUF`) | Clean-up through Ollama, or the home server's cpu profile | AGPL-3.0 | Fine-tuned from Qwen3.5 by OpenWhispr. Formerly named `openwhispr-cleanup-*`. Downloaded by the user (`ollama pull`) or the server container, never bundled or modified by Japr. Commercial licences: OpenWhispr |

The prompt wording used with the OpenWhispr models follows OpenWhispr's own prompts (github.com/OpenWhispr/openwhispr, MIT).

Check each model card before you redistribute anything. The licenses above were read in Dec 2026.

## Bundled in release artifacts

| Artifact | Bundled component | License |
| --- | --- | --- |
| `Japr-win-x64.exe`, `Japr-win-arm64.exe` (self-contained) | .NET 8 runtime and WPF | MIT |
| | sherpa-onnx (`org.k2fsa.sherpa.onnx`) native libraries | Apache-2.0 |
| | ONNX Runtime native libraries | MIT |
| `ghcr.io/sivamatic/japr-stt` image | numpy | BSD-3-Clause (its wheels also bundle OpenBLAS and other libraries under their own licenses) |
| | sherpa-onnx (Python, with ONNX Runtime) | Apache-2.0 / MIT |
| | imageio-ffmpeg | BSD-2-Clause |
| | FFmpeg executable shipped inside imageio-ffmpeg | GPL-3.0-or-later (built with `--enable-gpl --enable-version3`) |
| | FastAPI, Uvicorn, python-multipart | MIT / BSD-3-Clause / Apache-2.0 |
| `ghcr.io/sivamatic/japr-engine` image | FastAPI, Uvicorn, HTTPX, python-multipart | MIT / BSD-3-Clause / BSD-3-Clause / Apache-2.0 |

Both images are built on the official Python image (`python:3.12-slim`, Debian), whose packages carry their own licenses.

## Runtime software (installed or pulled)

| Component | License | Used by |
| --- | --- | --- |
| llama.cpp (`llama-server`) | MIT | Spark: serving the LLM |
| Parakeet server image (`martinb78/parakeet-tdt-v3-spark`) | None declared: its source repo has no licence | Spark: serving speech-to-text |
| cloudflared | Apache-2.0 | Spark: tunnel |
| FastAPI, Uvicorn, HTTPX, python-multipart | MIT / BSD-3-Clause / BSD-3-Clause / Apache-2.0 | Engine |
| .NET 8 runtime and WPF | MIT | Windows app |
| sherpa-onnx (`org.k2fsa.sherpa.onnx`) and ONNX Runtime | Apache-2.0 / MIT | Windows app: built-in speech-to-text |
| xUnit, coverlet | Apache-2.0 / MIT | Windows app tests only |

## Optional local tools (users install them)

| Tool | License |
| --- | --- |
| Ollama | MIT |
| Speaches | MIT |

If you find a missing or wrong entry, please open an issue.

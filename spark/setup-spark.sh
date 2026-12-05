#!/usr/bin/env bash
# One-time setup on the DGX Spark: build llama.cpp for GB10 and install the clean-up LLM as a
# systemd user service. Idempotent: re-run to update llama.cpp or reinstall the units.
#
#   ./spark/setup-spark.sh               # main clean-up model on $LLM_PORT
#   ./spark/setup-spark.sh --with-small  # also the 4B A/B model on $SMALL_PORT
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LLAMA="${LLAMA_DIR:-$HOME/llama.cpp}"
WITH_SMALL=0
[[ "${1:-}" == "--with-small" ]] && WITH_SMALL=1

die() { echo "error: $*" >&2; exit 1; }

[[ -f "$REPO/spark/.env" ]] || die "copy spark/.env.example to spark/.env and fill it in first"
# shellcheck disable=SC1091
source "$REPO/spark/.env"
[[ "${LLM_API_KEY:-change-me}" != "change-me" ]] || die "set LLM_API_KEY in spark/.env (openssl rand -hex 24)"
MODEL_BIND="${MODEL_BIND:-127.0.0.1}"

echo "== Checking GPU and CUDA"
cap="$(nvidia-smi --query-gpu=compute_cap --format=csv,noheader | head -n1 | tr -d ' ')"
[[ "$cap" == "12.1" ]] || die "expected GB10 compute capability 12.1, got '$cap'"
export PATH="/usr/local/cuda/bin:$PATH"
nvcc --version | grep -q "release 13" || die "CUDA 13.x nvcc required (older toolkits do not know sm_121)"

echo "== Installing build dependencies"
sudo apt-get update -qq
sudo apt-get install -y -qq git cmake build-essential libssl-dev curl python3

echo "== Building llama.cpp in $LLAMA"
if [[ -d "$LLAMA/.git" ]]; then git -C "$LLAMA" pull --ff-only; else git clone https://github.com/ggml-org/llama.cpp "$LLAMA"; fi
cmake -S "$LLAMA" -B "$LLAMA/build" -DGGML_CUDA=ON -DCMAKE_CUDA_ARCHITECTURES=121a \
  -DLLAMA_OPENSSL=ON -DCMAKE_BUILD_TYPE=Release
cmake --build "$LLAMA/build" --config Release --target llama-server -j"$(nproc)"

install_unit() {  # name model_var alias_var port_var
  local unit="$HOME/.config/systemd/user/$1.service"
  mkdir -p "$(dirname "$unit")"
  sed -e "s|@NAME@|$1|; s|@REPO@|$REPO|; s|@LLAMA@|$LLAMA|; s|@MODEL_VAR@|$2|; s|@ALIAS_VAR@|$3|; s|@PORT_VAR@|$4|; s|@MODEL_BIND@|$MODEL_BIND|" \
    "$REPO/spark/systemd/llama-cleanup.service.in" > "$unit"
  systemctl --user daemon-reload
  systemctl --user enable --now "$1.service"
  echo "   installed $unit"
}

echo "== Installing systemd user services (first start downloads the model, allow a few minutes)"
sudo loginctl enable-linger "$USER"   # keep user services running without a login session
install_unit llama-cleanup LLM_MODEL_HF LLM_ALIAS LLM_PORT
if (( WITH_SMALL )); then install_unit llama-cleanup-small SMALL_MODEL_HF SMALL_ALIAS SMALL_PORT; fi

echo "== Installing the dictation engine (port ${ENGINE_PORT:-8080})"
[[ "${ENGINE_TOKEN:-change-me}" != "change-me" ]] || die "set ENGINE_TOKEN in spark/.env (openssl rand -hex 24)"
sudo apt-get install -y -qq python3-venv
python3 -m venv "$REPO/engine/.venv"
"$REPO/engine/.venv/bin/pip" install -q --upgrade pip
"$REPO/engine/.venv/bin/pip" install -q -e "$REPO/engine"
# The engine calls the other servers on the same box; 0.0.0.0 is not a connectable address.
LOCAL="$MODEL_BIND"; [[ "$LOCAL" == "0.0.0.0" ]] && LOCAL=127.0.0.1
unit="$HOME/.config/systemd/user/dictation-engine.service"
sed -e "s|@REPO@|$REPO|g; s|@LOCAL@|$LOCAL|g; s|@STT_PORT@|${STT_PORT:-8010}|; s|@LLM_PORT@|${LLM_PORT:-8000}|; s|@LLM_ALIAS@|${LLM_ALIAS:-cleanup}|" \
  "$REPO/spark/systemd/dictation-engine.service.in" > "$unit"
systemctl --user daemon-reload
systemctl --user enable --now dictation-engine.service
echo "   installed $unit"

echo "== Done. Follow the download:  journalctl --user -u llama-cleanup -f"
echo "   Then start speech-to-text:   docker compose -f spark/docker-compose.yml --env-file spark/.env up -d"
echo "   Then verify:                 ./spark/healthcheck.sh"

#!/usr/bin/env bash
# Japr home server from prebuilt images, on any x86-64 or ARM64 Linux box with Docker.
#
#   ./server/japr-server.sh            # start (GPU if nvidia-smi works, otherwise CPU)
#   ./server/japr-server.sh gpu|cpu    # force a profile
#   ./server/japr-server.sh stop       # stop everything
#   ./server/japr-server.sh update     # pull newer images and restart
#   ./server/japr-server.sh logs       # follow logs
#
# DGX Spark owners can use spark/deploy.sh instead (native llama.cpp build tuned for GB10).
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENV_FILE="$DIR/.env"
die() { echo "error: $*" >&2; exit 1; }

command -v docker >/dev/null || die "install Docker first: https://docs.docker.com/engine/install/"
docker compose version >/dev/null 2>&1 || die "Docker Compose v2 is missing (docker compose version)"

if [[ ! -f "$ENV_FILE" ]]; then
  cp "$DIR/.env.example" "$ENV_FILE"
  echo "== Created server/.env"
fi
for var in ENGINE_TOKEN LLM_API_KEY; do
  if grep -q "^$var=change-me" "$ENV_FILE"; then
    sed -i "s|^$var=change-me|$var=$(openssl rand -hex 24)|" "$ENV_FILE"
    echo "== Generated $var in server/.env"
  fi
done
chmod 600 "$ENV_FILE"
# shellcheck disable=SC1090
source "$ENV_FILE"

cmd="${1:-auto}"
if [[ "$cmd" == "auto" ]]; then
  if command -v nvidia-smi >/dev/null && nvidia-smi >/dev/null 2>&1; then cmd=gpu; else cmd=cpu; fi
fi

profiles=(--profile gpu --profile cpu --profile public)
compose() { docker compose -f "$DIR/docker-compose.yml" --env-file "$ENV_FILE" "$@"; }

case "$cmd" in
  stop) compose "${profiles[@]}" down; exit 0 ;;
  logs) compose "${profiles[@]}" logs -f; exit 0 ;;
  update) compose "${profiles[@]}" pull --ignore-pull-failures; cmd="$(cat "$DIR/.profile" 2>/dev/null || echo cpu)" ;;
  gpu|cpu) ;;
  *) sed -n '2,9p' "${BASH_SOURCE[0]}"; exit 2 ;;
esac
echo "$cmd" > "$DIR/.profile"

if [[ "$cmd" == "gpu" ]]; then
  docker info 2>/dev/null | grep -qi nvidia ||
    echo "warning: Docker has no NVIDIA runtime. Install the NVIDIA Container Toolkit if the LLM fails to start."
  export LLM_PROMPT_SHAPE="${LLM_PROMPT_SHAPE:-japr}"
else
  # OpenWhispr's clean-up models need their own short prompt.
  export LLM_PROMPT_SHAPE="${LLM_PROMPT_SHAPE:-openwhispr}"
fi

run=(--profile "$cmd")
[[ -n "${CLOUDFLARE_TUNNEL_TOKEN:-}" ]] && run+=(--profile public)
# Stop the other LLM if the profile changed.
compose "${profiles[@]}" rm -sf "llm-$([[ $cmd == gpu ]] && echo cpu || echo gpu)" >/dev/null 2>&1 || true

echo "== Starting Japr server ($cmd)"
compose "${run[@]}" up -d

# Probe from inside the engine container: the models are only on the internal network.
probe() { compose "${run[@]}" exec -T engine python -c "import urllib.request;urllib.request.urlopen('$1')" >/dev/null 2>&1; }
wait_for() {  # label url
  local start=$SECONDS
  printf '== Waiting for %s' "$1"
  until probe "$2"; do
    (( SECONDS - start < 3600 )) || { echo; die "$1 not ready after an hour; see: $0 logs"; }
    printf '.'; sleep 10
  done
  echo " ok"
}
# First start downloads the models; later starts take seconds.
wait_for "engine" http://127.0.0.1:8080/health
wait_for "speech-to-text (first start downloads 670 MB)" http://stt:8000/health
wait_for "clean-up model (first start downloads 1-18 GB)" http://llm:8000/health

host="${ENGINE_BIND:-0.0.0.0}"
[[ "$host" == "0.0.0.0" ]] && host="$( (hostname -I 2>/dev/null || true) | awk '{print $1}')"
[[ -n "$host" && "$host" != "0.0.0.0" ]] || host="$(hostname 2>/dev/null || echo localhost)"
url="${PUBLIC_URL:-http://$host:${ENGINE_PORT:-8080}}"

cat <<EOF

Japr server is running ($cmd).
On each computer: Japr > Settings > Connection > My home server (private)
  Engine URL:   $url
  Engine token: ENGINE_TOKEN in $ENV_FILE
Give someone their own token: docker compose -f $DIR/docker-compose.yml exec engine dictation-engine users add <name>
EOF

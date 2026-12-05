#!/usr/bin/env bash
# One-command deploy on the DGX Spark: build + services, speech-to-text, optional Cloudflare Tunnel,
# wait until healthy, run the health check, print what the app needs. Idempotent: safe to re-run.
#
#   ./spark/deploy.sh                 # full deploy
#   ./spark/deploy.sh --with-small    # also the 4B A/B clean-up model
#   ./spark/deploy.sh --skip-build    # skip setup-spark.sh (llama.cpp build, systemd units)
#   ./spark/deploy.sh --show-token    # print ENGINE_TOKEN in the final block
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ENV_FILE="$REPO/spark/.env"
COMPOSE=(docker compose -f "$REPO/spark/docker-compose.yml" --env-file "$ENV_FILE")
WITH_SMALL=0 SKIP_BUILD=0 SHOW_TOKEN=0

die() { echo "error: $*" >&2; exit 1; }

for arg in "$@"; do
  case "$arg" in
    --with-small) WITH_SMALL=1 ;;
    --skip-build) SKIP_BUILD=1 ;;
    --show-token) SHOW_TOKEN=1 ;;
    -h|--help) sed -n '2,8p' "${BASH_SOURCE[0]}"; exit 0 ;;
    *) die "unknown option: $arg" ;;
  esac
done

echo "== Checking spark/.env"
[[ -f "$ENV_FILE" ]] || die "copy spark/.env.example to spark/.env and fill it in first"
# shellcheck disable=SC1090
source "$ENV_FILE"
for var in LLM_API_KEY ENGINE_TOKEN; do
  val="${!var:-}"
  [[ -n "$val" && "$val" != "change-me" ]] || die "set $var in spark/.env (openssl rand -hex 24)"
done
LOCAL="${SPARK_BIND:-0.0.0.0}"; [[ "$LOCAL" == "0.0.0.0" ]] && LOCAL=127.0.0.1
MODELS="${MODEL_BIND:-127.0.0.1}"; [[ "$MODELS" == "0.0.0.0" ]] && MODELS=127.0.0.1

if (( SKIP_BUILD )); then
  echo "== Skipping setup-spark.sh (--skip-build)"
else
  args=(); (( WITH_SMALL )) && args+=(--with-small)
  bash "$REPO/spark/setup-spark.sh" "${args[@]}"
fi

if [[ -n "${CLOUDFLARE_TUNNEL_TOKEN:-}" ]]; then
  echo "== Starting speech-to-text and Cloudflare Tunnel"
  "${COMPOSE[@]}" --profile public up -d
else
  echo "== Starting speech-to-text (no CLOUDFLARE_TUNNEL_TOKEN: engine stays private)"
  "${COMPOSE[@]}" up -d
  "${COMPOSE[@]}" --profile public rm -sf cloudflared >/dev/null 2>&1 || true
fi

wait_for() {  # label timeout_seconds command...
  local label="$1" timeout="$2" start=$SECONDS; shift 2
  printf '== Waiting for %s (up to %ss)' "$label" "$timeout"
  until "$@" >/dev/null 2>&1; do
    (( SECONDS - start < timeout )) || { echo; die "$label not ready after ${timeout}s"; }
    printf '.'; sleep 5
  done
  echo " ok"
}
tcp_open() { (exec 3<>"/dev/tcp/$1/$2"); }

# First run downloads the LLM (~18 GB) and the Parakeet model; later runs return in seconds.
wait_for "llama-server /health" "${LLM_WAIT:-1800}" curl -sf "http://$MODELS:${LLM_PORT:-8000}/health"
wait_for "speech-to-text port ${STT_PORT:-8010}" "${STT_WAIT:-900}" tcp_open "$MODELS" "${STT_PORT:-8010}"
wait_for "engine /health" "${ENGINE_WAIT:-120}" curl -sf "http://$LOCAL:${ENGINE_PORT:-8080}/health"

echo "== Health check"
bash "$REPO/spark/healthcheck.sh"

if [[ -n "${PUBLIC_HOSTNAME:-}" ]]; then
  url="https://$PUBLIC_HOSTNAME"
else
  host="${SPARK_BIND:-0.0.0.0}"
  [[ "$host" == "0.0.0.0" ]] && host="$(hostname -I | awk '{print $1}')"
  url="http://$host:${ENGINE_PORT:-8080}"
fi
[[ -n "${CLOUDFLARE_TUNNEL_TOKEN:-}" && -z "${PUBLIC_HOSTNAME:-}" ]] &&
  echo "warning: tunnel is running but PUBLIC_HOSTNAME is empty; set it to the hostname routed in Cloudflare" >&2

cat <<EOF

================ Connect your app ================
Engine URL : $url
Token      : $( (( SHOW_TOKEN )) && echo "$ENGINE_TOKEN" || echo "grep '^ENGINE_TOKEN=' spark/.env | cut -d= -f2-   (or re-run with --show-token)" )
Header     : Authorization: Bearer <token>
EOF
[[ -n "${CF_ACCESS_CLIENT_ID:-}" ]] &&
  echo "Access     : also send CF-Access-Client-Id / CF-Access-Client-Secret (values in spark/.env)"
echo "=================================================="

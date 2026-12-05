#!/usr/bin/env bash
# Testing only: expose the engine on a random https://*.trycloudflare.com URL, no domain or
# Cloudflare account needed. The URL changes every run and stops when you press Ctrl+C.
# Use the named tunnel in deploy.sh (docs/deployment.md) for anything you rely on.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck disable=SC1091
[[ -f "$REPO/spark/.env" ]] && source "$REPO/spark/.env"
LOCAL="${SPARK_BIND:-0.0.0.0}"; [[ "$LOCAL" == "0.0.0.0" ]] && LOCAL=127.0.0.1
TARGET="http://$LOCAL:${ENGINE_PORT:-8080}"

curl -sf "$TARGET/health" >/dev/null || { echo "error: engine not answering at $TARGET; run ./spark/deploy.sh first" >&2; exit 1; }

cat <<EOF
== Quick tunnel to $TARGET (ephemeral, testing only)
   Copy the https://<random>.trycloudflare.com URL printed below into the app as the Engine URL.
   The engine bearer token still applies. Ctrl+C stops the tunnel.
EOF
exec docker run --rm --network host cloudflare/cloudflared:2026.11.2 tunnel --no-autoupdate --url "$TARGET"

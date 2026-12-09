#!/usr/bin/env bash
# Share this engine for free with family, friends or a team. Each person gets their own token,
# a daily limit and a private dictionary, snippets, styles and history. Changes apply without a restart.
#
#   ./spark/share.sh add priya --minutes 60     # prints a one-line invite to send
#   ./spark/share.sh list
#   ./spark/share.sh limit priya 120            # 0 = no limit
#   ./spark/share.sh disable priya | enable priya | reset-token priya | remove priya
set -euo pipefail
REPO="$(cd "$(dirname "$0")/.." && pwd)"
ENV_FILE="$REPO/spark/.env"
# shellcheck disable=SC1090
[[ -f "$ENV_FILE" ]] && set -a && . "$ENV_FILE" && set +a
if [[ -n "${PUBLIC_HOSTNAME:-}" && -z "${PUBLIC_URL:-}" ]]; then
  export PUBLIC_URL="https://$PUBLIC_HOSTNAME"
fi
[[ $# -eq 0 ]] && set -- list
exec "$REPO/engine/.venv/bin/dictation-engine" users "$@"

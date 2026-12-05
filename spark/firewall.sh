#!/usr/bin/env bash
# Restrict the dictation servers to one laptop. Not needed if SPARK_BIND is a Tailscale IP.
# - llama-server runs on the host, so ufw covers it.
# - The Parakeet container is published by Docker, which bypasses ufw, so it gets a DOCKER-USER rule.
#   DOCKER-USER rules do not survive a reboot; re-run this script or use iptables-persistent.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck disable=SC1091
source "$REPO/spark/.env"
: "${LAPTOP_IP:?set LAPTOP_IP in spark/.env}"

for port in "${LLM_PORT:-8000}" "${SMALL_PORT:-8001}"; do
  sudo ufw allow from "$LAPTOP_IP" to any port "$port" proto tcp
  sudo ufw deny "$port"/tcp
done

# The engine is what phones and other computers call; it has its own bearer token.
for ip in "$LAPTOP_IP" ${ENGINE_ALLOW:-}; do
  sudo ufw allow from "$ip" to any port "${ENGINE_PORT:-8080}" proto tcp
done
sudo ufw deny "${ENGINE_PORT:-8080}"/tcp

rule=(DOCKER-USER -p tcp -m conntrack --ctorigdstport "${STT_PORT:-8010}" ! -s "$LAPTOP_IP" -j DROP)
sudo iptables -C "${rule[@]}" 2>/dev/null || sudo iptables -I "${rule[@]}"

sudo ufw status numbered
sudo iptables -L DOCKER-USER -n --line-numbers

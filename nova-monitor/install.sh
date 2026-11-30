#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Run as root: sudo bash install.sh"; exit 1; }
[[ -r /dev/tty ]] && exec </dev/tty
BASE=https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor
mkdir -p /tmp/nova-monitor-install
cd /tmp/nova-monitor-install
curl -fsSL "$BASE/server.py?nocache=$(date +%s)" -o server.py
curl -fsSL "$BASE/install-central.sh?nocache=$(date +%s)" -o install-central.sh
curl -fsSL "$BASE/update.sh?nocache=$(date +%s)" -o update.sh
chmod +x install-central.sh update.sh
./install-central.sh

#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Run as root: sudo bash install.sh"; exit 1; }
[[ -r /dev/tty ]] && exec </dev/tty
BASE=https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor
REV=a6446bbc185e1fca272392e0973c64a009ed2414
mkdir -p /tmp/nova-monitor-install
cd /tmp/nova-monitor-install
curl -fsSL "$BASE/server.py?rev=$REV" -o server.py
curl -fsSL "$BASE/install-central.sh?rev=$REV" -o install-central.sh
curl -fsSL "$BASE/update.sh?rev=$REV" -o update.sh
chmod +x install-central.sh update.sh
./install-central.sh

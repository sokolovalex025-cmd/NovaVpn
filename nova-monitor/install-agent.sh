#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
URL="${1:-}";TOKEN="${2:-}";ID="${3:-}";NAME="${4:-}";COUNTRY="${5:-}";LAT="${6:-0}";LON="${7:-0}"
apt-get update;apt-get install -y python3 python3-venv
mkdir -p /opt/nova-agent
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
if [[ -f "$SCRIPT_DIR/agent.py" ]]; then install -m 0644 "$SCRIPT_DIR/agent.py" /opt/nova-agent/agent.py
else curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/agent.py -o /opt/nova-agent/agent.py; fi
python3 -m venv /opt/nova-agent/venv;/opt/nova-agent/venv/bin/pip install psutil
if [[ -z "$URL" ]];then read -rp 'Central URL (HTTPS): ' URL;fi
if [[ -z "$TOKEN" ]];then read -rp 'Agent token: ' TOKEN;fi
if [[ -z "$ID" ]];then read -rp 'Server ID: ' ID;fi
if [[ -z "$NAME" ]];then read -rp 'Display name: ' NAME;fi
if [[ -z "$COUNTRY" ]];then read -rp 'Country: ' COUNTRY;fi
cat >/etc/nova-agent.env <<EOF
NOVA_URL=$URL
NOVA_TOKEN=$TOKEN
NOVA_ID=$ID
NOVA_NAME=$NAME
NOVA_COUNTRY=$COUNTRY
NOVA_LAT=$LAT
NOVA_LON=$LON
EOF
chmod 600 /etc/nova-agent.env
cat >/etc/systemd/system/nova-agent.service <<'EOF'
[Unit]
Description=NOVA Monitor Agent
After=network-online.target
Wants=network-online.target
[Service]
EnvironmentFile=/etc/nova-agent.env
ExecStart=/opt/nova-agent/venv/bin/python /opt/nova-agent/agent.py
Restart=always
RestartSec=5
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload;systemctl enable --now nova-agent
echo 'NOVA Agent installed and running.'

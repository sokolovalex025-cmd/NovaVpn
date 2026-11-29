#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
URL="${1:-}";TOKEN="${2:-}";ID="${3:-}";NAME="${4:-}";COUNTRY="${5:-}";LAT="${6:-0}";LON="${7:-0}"
cd "$(dirname "$0")";apt-get update;apt-get install -y python3 python3-venv
mkdir -p /opt/nova-agent;install -m 0644 agent.py /opt/nova-agent/agent.py
python3 -m venv /opt/nova-agent/venv;/opt/nova-agent/venv/bin/pip install psutil
read -rp 'Central URL (HTTPS): ' URL
read -rp 'Agent token: ' TOKEN
read -rp 'Server ID (unique): ' ID
read -rp 'Display name: ' NAME
read -rp 'Country (blank = auto): ' COUNTRY
read -rp 'Latitude (0 = auto): ' LAT
read -rp 'Longitude (0 = auto): ' LON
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
echo 'Agent installed and running.'

#!/bin/bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then echo 'Run as root'; exit 1; fi
apt-get update
apt-get install -y python3 python3-venv
mkdir -p /opt/nova-monitor
cp server.py /opt/nova-monitor/server.py
python3 -m venv /opt/nova-monitor/venv
/opt/nova-monitor/venv/bin/pip install --upgrade pip fastapi uvicorn
TOKEN=${NOVA_TOKEN:-$(python3 -c 'import secrets; print(secrets.token_urlsafe(32))')}
printf '%s\n' "$TOKEN" > /opt/nova-monitor/token
chmod 600 /opt/nova-monitor/token
cat >/etc/systemd/system/nova-monitor.service <<EOF
[Unit]
Description=NOVA Monitor Central
After=network.target
[Service]
Type=simple
WorkingDirectory=/opt/nova-monitor
Environment=NOVA_TOKEN=$TOKEN
Environment=NOVA_DB=/opt/nova-monitor/data.sqlite3
ExecStart=/opt/nova-monitor/venv/bin/uvicorn server:app --host 0.0.0.0 --port 8787
Restart=always
RestartSec=3
User=root
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable --now nova-monitor
 echo "NOVA Monitor listening on port 8787. Token saved /opt/nova-monitor/token. Configure firewall/reverse proxy and HTTPS before exposing publicly."
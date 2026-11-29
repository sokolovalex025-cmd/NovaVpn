#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
cd "$(dirname "$0")"
apt-get update;apt-get install -y python3 python3-venv
mkdir -p /opt/nova-monitor
install -m 0644 server.py /opt/nova-monitor/server.py
python3 -m venv /opt/nova-monitor/venv
/opt/nova-monitor/venv/bin/pip install --upgrade pip fastapi uvicorn
TOKEN=${NOVA_TOKEN:-$(python3 -c 'import secrets;print(secrets.token_urlsafe(32))')}
read -rp 'Dashboard username [admin]: ' USER;USER=${USER:-admin}
read -rsp 'Dashboard password (min 12 chars): ' PASS;echo
[[ ${#PASS} -ge 12 && "$PASS" =~ ^[a-zA-Z0-9._-]+$ ]] || { echo 'Use a password of at least 12 characters: letters, digits, . _ - only';exit 1; }
read -rsp 'Telegram bot token (optional, Enter to skip): ' TG_TOKEN;echo
read -rp 'Telegram chat ID (optional, Enter to skip): ' TG_CHAT
install -d -m 700 /opt/nova-monitor
printf '%s\n' "$TOKEN" >/opt/nova-monitor/token;chmod 600 /opt/nova-monitor/token
cat >/etc/nova-monitor.env <<EOF
NOVA_TOKEN=$TOKEN
NOVA_USER=$USER
NOVA_PASS=$PASS
NOVA_DB=/opt/nova-monitor/data.sqlite3
TG_TOKEN=$TG_TOKEN
TG_CHAT=$TG_CHAT
EOF
chmod 600 /etc/nova-monitor.env
cat >/etc/systemd/system/nova-monitor.service <<'EOF'
[Unit]
Description=NOVA Monitor Central
After=network-online.target
Wants=network-online.target
[Service]
Type=simple
WorkingDirectory=/opt/nova-monitor
EnvironmentFile=/etc/nova-monitor.env
ExecStart=/opt/nova-monitor/venv/bin/uvicorn server:app --host 127.0.0.1 --port 8787
Restart=always
RestartSec=3
User=root
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload;systemctl enable --now nova-monitor
echo 'Central installed. Bound to localhost:8787. Use HTTPS reverse proxy; token: /opt/nova-monitor/token'

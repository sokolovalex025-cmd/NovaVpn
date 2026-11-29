#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
[[ -r /dev/tty ]] && exec </dev/tty
cd "$(dirname "$0")";apt-get update;apt-get install -y python3 python3-venv curl
mkdir -p /opt/nova-monitor;install -m 0644 server.py /opt/nova-monitor/server.py
curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/update.sh -o /opt/nova-monitor/update.sh
chmod 0755 /opt/nova-monitor/update.sh
python3 -m venv /opt/nova-monitor/venv;/opt/nova-monitor/venv/bin/pip install --upgrade pip fastapi uvicorn
TOKEN=${NOVA_TOKEN:-$(python3 -c 'import secrets;print(secrets.token_urlsafe(32))')}
read -rp 'Dashboard username [admin]: ' USER;USER=${USER:-admin}
read -rsp 'Dashboard password (12+ chars, letters/digits/._- only): ' PASS;echo
[[ ${#PASS} -ge 12 && "$PASS" =~ ^[a-zA-Z0-9._-]+$ ]] || { echo 'Password format/length invalid';exit 1; }
read -rsp 'Telegram bot token (optional): ' TG_TOKEN;echo
read -rp 'Public HTTPS dashboard URL (e.g. https://monitor.example.com): ' CENTRAL_URL
read -rp 'Telegram chat ID (optional): ' TG_CHAT
printf '%s
' "$TOKEN" >/opt/nova-monitor/token;chmod 600 /opt/nova-monitor/token
cat >/etc/nova-monitor.env <<EOF
NOVA_TOKEN=$TOKEN
NOVA_USER=$USER
NOVA_PASS=$PASS
NOVA_DB=/opt/nova-monitor/data.sqlite3
TG_TOKEN=$TG_TOKEN
TG_CHAT=$TG_CHAT
EOF
 echo "NOVA_CENTRAL_URL=$CENTRAL_URL" >> /etc/nova-monitor.env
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
echo 'Central installed, localhost port 8787. HTTPS reverse proxy required. Agent token: /opt/nova-monitor/token'

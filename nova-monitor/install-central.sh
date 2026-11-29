#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
[[ -r /dev/tty ]] && exec </dev/tty
cd "$(dirname "$0")"
apt-get update
apt-get install -y python3 python3-venv curl nginx certbot python3-certbot-nginx
mkdir -p /opt/nova-monitor
install -m 0644 server.py /opt/nova-monitor/server.py
curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/update.sh -o /opt/nova-monitor/update.sh
chmod 0755 /opt/nova-monitor/update.sh
python3 -m venv /opt/nova-monitor/venv
/opt/nova-monitor/venv/bin/pip install --upgrade pip fastapi uvicorn
TOKEN=${NOVA_TOKEN:-$(python3 -c 'import secrets;print(secrets.token_urlsafe(32))')}
USER="nova$(python3 -c 'import secrets;print(secrets.token_hex(3))')"
PASS="$(python3 -c 'import secrets;print(secrets.token_urlsafe(18))')"
read -rsp 'Telegram bot token (optional): ' TG_TOKEN;echo
while true; do
 read -rp 'Dashboard domain (e.g. monitor.example.com): ' DOMAIN || exit 1
 DOMAIN="$(printf '%s' "$DOMAIN" | tr -d '[:space:]')"
 DOMAIN=${DOMAIN#https://}; DOMAIN=${DOMAIN#http://}
 DOMAIN=${DOMAIN%%/*}; DOMAIN=${DOMAIN%%\?*}; DOMAIN=${DOMAIN%%#*}
 DOMAIN=${DOMAIN%%:*}; DOMAIN=${DOMAIN%.}
 DOMAIN="$(printf '%s' "$DOMAIN" | tr '[:upper:]' '[:lower:]')"
 # Validate DNS name label-by-label; reject malformed or bare IP addresses.
 if [[ "$DOMAIN" =~ ^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$ ]]; then break; fi
 echo 'Invalid domain. Enter a real DNS hostname, e.g. monitor.example.com (not an IP).'
done
CENTRAL_URL="https://$DOMAIN:9444"
read -rp 'Telegram chat ID (optional): ' TG_CHAT
read -rp 'Email for Let’s Encrypt (optional, for certificate notices): ' EMAIL
printf '%s\n' "$TOKEN" >/opt/nova-monitor/token;chmod 600 /opt/nova-monitor/token
cat >/etc/nova-monitor.env <<EOF
NOVA_TOKEN=$TOKEN
NOVA_USER=$USER
NOVA_PASS=$PASS
NOVA_DB=/opt/nova-monitor/data.sqlite3
TG_TOKEN=$TG_TOKEN
TG_CHAT=$TG_CHAT
NOVA_CENTRAL_URL=$CENTRAL_URL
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
# Automatically create Nginx reverse proxy placeholder (HTTP first, Certbot upgrades to HTTPS)
cat >/etc/nginx/sites-available/nova-monitor <<EOF
server {
    listen 80;
    listen [::]:80;
    server_name $DOMAIN;
    location / {
        proxy_pass http://127.0.0.1:8787;
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
    }
}
EOF
ln -sf /etc/nginx/sites-available/nova-monitor /etc/nginx/sites-enabled/nova-monitor
rm -f /etc/nginx/sites-enabled/default
nginx -t
systemctl enable --now nginx
systemctl daemon-reload
systemctl enable --now nova-monitor
if [[ -n "$EMAIL" ]]; then
 certbot certonly --nginx -d "$DOMAIN" --non-interactive --agree-tos -m "$EMAIL" || echo 'Certificate setup failed.'
else
 certbot certonly --nginx -d "$DOMAIN" --non-interactive --agree-tos --register-unsafely-without-email || echo 'Certificate setup failed.'
fi
if [[ -f "/etc/letsencrypt/live/$DOMAIN/fullchain.pem" ]]; then
 cat >/etc/nginx/sites-available/nova-monitor <<EOF2
server {
    listen 9444 ssl;
    listen [::]:9444 ssl;
    server_name $DOMAIN;
    ssl_certificate /etc/letsencrypt/live/$DOMAIN/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/$DOMAIN/privkey.pem;
    location / {
        proxy_pass http://127.0.0.1:8787;
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto https;
    }
}
EOF2
 nginx -t && systemctl reload nginx
fi
echo
echo '========== NOVA MONITOR =========='
echo "Website: $CENTRAL_URL"
echo "Username: $USER"
echo "Password: $PASS"
echo '================================='
echo 'Save the credentials above.'
echo 'Agent token file: /opt/nova-monitor/token'

#!/bin/bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
[[ -r /dev/tty ]] && exec </dev/tty
cd "$(dirname "$0")"
apt-get update
apt-get install -y python3 python3-venv curl nginx certbot python3-certbot-nginx
mkdir -p /opt/nova-monitor
install -m 0644 server.py /opt/nova-monitor/server.py
curl -fsSL "https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/update.sh?nocache=$(date +%s)" -o /opt/nova-monitor/update.sh
chmod 0755 /opt/nova-monitor/update.sh
python3 -m venv /opt/nova-monitor/venv
/opt/nova-monitor/venv/bin/pip install --upgrade pip fastapi uvicorn
TOKEN=${NOVA_TOKEN:-$(python3 -c 'import secrets;print(secrets.token_urlsafe(32))')}
USER="nova$(python3 -c 'import secrets;print(secrets.token_hex(3))')"
PASS="$(python3 -c 'import secrets;print(secrets.token_urlsafe(18))')"
read -rsp 'Telegram bot token (optional): ' TG_TOKEN;echo
read -rp 'Telegram chat ID (optional): ' TG_CHAT
# Auto hostname based on public IPv4 using nip.io; no domain input required
PUBLIC_IP="$(curl -4fsS --max-time 10 https://api.ipify.org || curl -4fsS --max-time 10 https://ifconfig.me/ip || true)"
if [[ ! "$PUBLIC_IP" =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]]; then echo 'Unable to detect public IPv4.'; exit 1; fi
DOMAIN="$PUBLIC_IP.nip.io"
CENTRAL_URL="https://$DOMAIN:9444"
EMAIL=""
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
# HTTP listener for certificate issuance; final dashboard is HTTPS on 9444
cat >/etc/nginx/sites-available/nova-monitor <<EOF
server {
 listen 80;
 listen [::]:80;
 server_name $DOMAIN;
 location / { return 404; }
}
EOF
ln -sf /etc/nginx/sites-available/nova-monitor /etc/nginx/sites-enabled/nova-monitor
rm -f /etc/nginx/sites-enabled/default
nginx -t
systemctl enable --now nginx
systemctl daemon-reload
systemctl enable --now nova-monitor
certbot certonly --nginx -d "$DOMAIN" --non-interactive --agree-tos --register-unsafely-without-email || {
 echo 'Lets Encrypt failed; creating fallback certificate.'
 mkdir -p /etc/letsencrypt/live/$DOMAIN
 openssl req -x509 -nodes -days 365 -newkey rsa:2048 -keyout /etc/letsencrypt/live/$DOMAIN/privkey.pem -out /etc/letsencrypt/live/$DOMAIN/fullchain.pem -subj "/CN=$DOMAIN"
}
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
echo '========== NOVA MONITOR =========='
echo "Website: $CENTRAL_URL"
echo "Username: $USER"
echo "Password: $PASS"
echo '================================='
echo 'Save the credentials above.'
echo 'Agent token file: /opt/nova-monitor/token'

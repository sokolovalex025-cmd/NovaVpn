# NOVA Monitor v1.1

Ubuntu 24.04 lightweight VPS monitor with a map, charts, protected dashboard and optional Telegram alerts.

## Central server
Download and run the installer from the repository directory. Dashboard is bound to localhost (127.0.0.1:8787), so configure an HTTPS reverse proxy (Nginx/Caddy) first. Basic authentication is required by the dashboard/API; agent reports use a separate bearer token.

Telegram alert threshold is 90% CPU/RAM/Disk and alerts are throttled per server/metric to 15 minutes.

## Agent
Install on monitored VPS. Enter central HTTPS URL, token from /opt/nova-monitor/token, unique ID, display name, country and coordinates.

Agents collect system CPU/RAM/disk and aggregate network throughput, uptime and selected systemd service status. Default service list: xray, openvpn, amneziawg, sing-box, docker. Edit NOVA_SERVICES in /etc/nova-agent.env if needed.

## Install central
Download server.py and install-central.sh into the same directory, then run:
```bash
chmod +x install-central.sh && ./install-central.sh
```

## Install agent
Download agent.py and install-agent.sh into the same directory:
```bash
chmod +x install-agent.sh && ./install-agent.sh
```

Dashboard must be exposed only via a properly configured HTTPS reverse proxy. Do not expose 8787 directly.
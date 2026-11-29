# NOVA Monitor v1.0

Python-based VPS monitoring dashboard with interactive Leaflet map and a lightweight agent. Ubuntu 24.04.

## Central VPS
```bash
mkdir -p /opt/nova-monitor-src && cd /opt/nova-monitor-src
curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/server.py -o server.py
curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/install-central.sh -o install-central.sh
chmod +x install-central.sh
./install-central.sh
```

## Agent VPS
Download `agent.py` and `install-agent.sh` from this folder, then run `sudo ./install-agent.sh`.

Dashboard listens on port 8787. Protect it with a firewall and HTTPS reverse proxy; dashboard viewing currently has no login. Agent report API requires bearer token. Coordinates are entered manually.

Checks default systemd services: xray, openvpn, amneziawg, sing-box, docker. Adjust NOVA_SERVICES in `/etc/nova-agent.env` as needed.
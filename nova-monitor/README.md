# NOVA Monitor v1.2

Ubuntu 24.04 VPS monitor dashboard with map, metrics/history charts, optional Telegram alerts and remote service restart commands.

## Central
Dashboard/API bound to 127.0.0.1:8787. Put it behind an HTTPS reverse proxy. Dashboard routes require HTTP Basic Auth. Agents use bearer token. Restart actions are limited to xray, openvpn, amneziawg, sing-box and docker.

Telegram notifications for CPU/RAM/Disk >=90%, throttled per metric/server to 15 minutes. Agent tries IP and geolocation auto-detection using ip-api.com (HTTP; treat geo as approximate); coordinates/country can be manually supplied. Network counters represent whole VPS.

## Install
Download server.py and install-central.sh to a folder and run:
```bash
chmod +x install-central.sh && ./install-central.sh
```
Download agent.py and install-agent.sh on each monitored VPS:
```bash
chmod +x install-agent.sh && ./install-agent.sh
```
Use HTTPS URL for central. Never expose port 8787 directly; use reverse proxy/firewall. Remote service restart is powerful and should only be used on trusted admin networks.
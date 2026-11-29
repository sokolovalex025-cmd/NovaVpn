# NOVA Monitor v1.3

Ubuntu 24.04 VPS monitoring dashboard with map, server metrics/history, Telegram alerts and restricted remote service restart actions.

## What's new in v1.3
- Dashboard **Add server** flow: enter display name, country and optional ID; it generates an agent install command.
- Central URL is configured during fresh central installation and saved to `/etc/nova-monitor.env`.
- Agent installer accepts command-line arguments for dashboard-driven setup, while retaining interactive installation.
- Existing v1.2 database/history format remains unchanged.

## Central install
Download `server.py` and `install-central.sh` to the same directory and run:
```bash
chmod +x install-central.sh && ./install-central.sh
```
Enter the public HTTPS dashboard URL during installation. Reverse proxy and HTTPS are required for safe remote access. Dashboard is bound to localhost:8787.

## Add monitored servers
Use the dashboard's **Добавить сервер** button and copy the generated command to the new VPS. The command downloads the installer from this repository. Review commands before running them.

## Manual agent install
Download `agent.py` and `install-agent.sh` to the same directory:
```bash
chmod +x install-agent.sh && ./install-agent.sh
```

## Security / limitations
- Dashboard API requires HTTP Basic Auth. Agent reports and command polling currently use a shared bearer token (v1.3 onboarding convenience); this is not per-agent credential isolation.
- HTTPS reverse proxy, firewall restrictions and strong dashboard credentials are essential.
- Remote restart is limited to the listed services; Docker restart is broad and may disrupt workloads.
- Agent traffic metrics are whole-system counters, not per VPN client.
- Geo/IP data may be approximate.
- OTA update management, per-agent credentials, backup/restore UI, command audit hardening and signed releases are planned improvements; they are not yet implemented.

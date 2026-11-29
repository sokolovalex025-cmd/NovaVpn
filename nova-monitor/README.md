# NOVA Monitor v1.5

Monitoring dashboard for Ubuntu 24.04 VPS: mobile/PWA interface, server search and Online/Offline filters, metrics/history, map, Telegram alerts, service restart actions and OTA updater.

## Quick central installation
Run as root on the central VPS:
```bash
curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/install.sh | bash
```
Installer downloads the dashboard and installer files, then prompts for credentials, Telegram settings and public HTTPS URL. Dashboard remains bound to localhost:8787; configure HTTPS reverse proxy.

## OTA update
After installing v1.5, use **⬆ Обновить NOVA** in the dashboard. Updater downloads current server.py from the repository, syntax-checks it, backs up server.py and database, applies it and restarts the service. If the service is not active after restart, it rolls server.py back and restarts again.

## Android
Use Chrome on Android over HTTPS and menu → Install app/Add to Home screen.

## Add agent
Dashboard → **Добавить сервер**, then copy and execute the displayed command on target VPS.

## Security
Basic Auth protects dashboard. Agent uses a shared bearer token in this version. HTTPS, firewall protection and strong credentials are required. OTA applies the repository's current main branch source; review code and keep backups.
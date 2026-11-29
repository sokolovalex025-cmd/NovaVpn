# NOVA Monitor v1.4

Ubuntu 24.04 VPS monitoring dashboard with mobile-first Android PWA UI, map, server metrics/history, Telegram alerts and restricted remote service restart actions.

## v1.4 Mobile improvements
- Responsive mobile layout and compact dashboard cards.
- Server search (name, ID, country, IP) and All/Online/Offline filters.
- PWA manifest, standalone install mode and app icon endpoints.
- Mobile-friendly service restart controls.

## v1.3 onboarding
- Dashboard **Add server** flow generates agent install command.
- Existing database/history schema retained.

## Install / update notes
These commits update source files only; they do not automatically deploy to an existing VPS. For an existing installation, back up `/opt/nova-monitor` and the database first, then manually replace `server.py` and restart the service. Automatic OTA/rollback is not yet implemented.

## Android install
Open dashboard URL in Chrome on Android, menu → Install app / Add to Home screen. HTTPS is required for PWA install and Service Worker support.

## Central install
Download `server.py` and `install-central.sh` to same directory and run:
```bash
chmod +x install-central.sh && ./install-central.sh
```

## Add servers
Use the dashboard **Добавить сервер** action and copy generated command to the target VPS.

## Security
- Basic Auth for dashboard/API; shared agent bearer token remains in this version.
- HTTPS reverse proxy and strong credentials are essential.
- Remote restart controls are limited; restarting Docker may disrupt workloads.
- Metrics are whole-system and geolocation may be approximate.
- OTA, per-agent tokens, backup UI, audit hardening and signed releases remain planned.
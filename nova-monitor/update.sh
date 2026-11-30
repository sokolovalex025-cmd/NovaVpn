#!/usr/bin/env bash
set -Eeuo pipefail
BASE="https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor"
DIR=/opt/nova-monitor
LOCK=/run/lock/nova-monitor-update.lock
exec 9>"$LOCK"
flock -n 9 || { echo "Another update is running"; exit 1; }
[[ $EUID -eq 0 ]] || { echo "Run as root"; exit 1; }
[[ -d "$DIR" && -f "$DIR/server.py" ]] || { echo "NOVA Monitor installation not found"; exit 1; }
TMP=$(mktemp -d)
BACKUP="/opt/nova-monitor-backups/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$BACKUP" "$TMP"
trap 'rm -rf "$TMP"' EXIT
cp -a "$DIR/server.py" "$BACKUP/server.py"
[[ -f /opt/nova-monitor/data.sqlite3 ]] && cp -a /opt/nova-monitor/data.sqlite3 "$BACKUP/data.sqlite3" || true
[[ -f /etc/nova-monitor.env ]] && cp -a /etc/nova-monitor.env "$BACKUP/nova-monitor.env" || true
curl -fsSL "$BASE/server.py?nocache=$(date +%s)" -o "$TMP/server.py"
python3 -m py_compile "$TMP/server.py"
install -m 0644 "$TMP/server.py" "$DIR/server.py.new"
mv -f "$DIR/server.py.new" "$DIR/server.py"
systemctl restart nova-monitor
sleep 3
HTTP_CODE=$(curl -sS --max-time 5 -o /dev/null -w '%{http_code}' http://127.0.0.1:8787/api/report || true)
if systemctl is-active --quiet nova-monitor && [[ "$HTTP_CODE" == "405" || "$HTTP_CODE" == "422" ]]; then
 echo "NOVA Monitor updated successfully. Backup: $BACKUP"
else
 echo "Update validation failed; rolling back"
 cp -a "$BACKUP/server.py" "$DIR/server.py"
 systemctl restart nova-monitor || true
 exit 1
fi

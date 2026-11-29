#!/usr/bin/env bash
set -Eeuo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run as root';exit 1; }
BASE=https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor
DIR=/opt/nova-monitor
[[ -d "$DIR" && -f /etc/nova-monitor.env ]] || { echo 'Existing NOVA Monitor central installation not detected';exit 1; }
TMP=$(mktemp -d); BACKUP="/opt/nova-monitor-backups/pre-ota-$(date +%Y%m%d-%H%M%S)"
mkdir -p "$BACKUP"
trap 'rm -rf "$TMP"' EXIT
cp -a "$DIR/server.py" "$BACKUP/server.py"
[[ -f "$DIR/data.sqlite3" ]] && cp -a "$DIR/data.sqlite3" "$BACKUP/data.sqlite3" || true
cp -a /etc/nova-monitor.env "$BACKUP/nova-monitor.env"
curl -fsSL "$BASE/server.py" -o "$TMP/server.py"
curl -fsSL "$BASE/update.sh" -o "$TMP/update.sh"
python3 -m py_compile "$TMP/server.py"
install -m 0644 "$TMP/server.py" "$DIR/server.py"
install -m 0755 "$TMP/update.sh" "$DIR/update.sh"
systemctl restart nova-monitor
sleep 3
if systemctl is-active --quiet nova-monitor;then
 echo "NOVA upgraded. Backup: $BACKUP"
else
 echo 'Validation failed. Restoring previous code.'
 cp -a "$BACKUP/server.py" "$DIR/server.py"
 systemctl restart nova-monitor
 exit 1
fi

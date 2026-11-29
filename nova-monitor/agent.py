#!/usr/bin/env python3
"""NOVA Monitor agent. Reports metrics and executes a limited restart command set."""
import os, time, json, socket, urllib.request, urllib.parse, subprocess
import psutil

CENTRAL = os.environ.get('NOVA_URL', '').rstrip('/')
TOKEN = os.environ.get('NOVA_TOKEN', '')
SERVER_ID = os.environ.get('NOVA_ID', socket.gethostname())
NAME = os.environ.get('NOVA_NAME', socket.gethostname())
COUNTRY = os.environ.get('NOVA_COUNTRY', '')
LAT = float(os.environ.get('NOVA_LAT', '0'))
LON = float(os.environ.get('NOVA_LON', '0'))
SERVICES = [s.strip() for s in os.environ.get('NOVA_SERVICES', 'xray,openvpn,amneziawg,sing-box,docker').split(',') if s.strip()]
ALLOWED = {'xray', 'openvpn', 'amneziawg', 'sing-box', 'docker'}
COMMANDS = {f'restart-{s}' for s in ALLOWED}

if not CENTRAL or not TOKEN:
    raise SystemExit('NOVA_URL and NOVA_TOKEN required')
if not (-90 <= LAT <= 90 and -180 <= LON <= 180):
    raise SystemExit('Invalid coordinates')
if not SERVER_ID or any(c in SERVER_ID for c in '\r\n'):
    raise SystemExit('Invalid server ID')

def getgeo():
    try:
        req = urllib.request.Request('http://ip-api.com/json/?fields=status,country,lat,lon,query', headers={'User-Agent': 'NOVA-Monitor'})
        with urllib.request.urlopen(req, timeout=5) as r:
            return json.loads(r.read())
    except Exception:
        return {}

geo = getgeo()
if not COUNTRY:
    COUNTRY = geo.get('country', '')
if LAT == 0 and LON == 0 and geo.get('status') == 'success':
    LAT, LON = float(geo.get('lat', 0)), float(geo.get('lon', 0))
IP = geo.get('query', '')
prev = psutil.net_io_counters()
prev_time = time.time()

def service(name):
    if name not in ALLOWED:
        return False
    try:
        return subprocess.run(['systemctl', 'is-active', '--quiet', name], timeout=3).returncode == 0
    except Exception:
        return False

def send(path, payload=None):
    data = json.dumps(payload).encode() if payload is not None else None
    method = 'POST' if payload is not None else 'GET'
    req = urllib.request.Request(CENTRAL + path, data=data, headers={'Authorization': 'Bearer ' + TOKEN, 'Content-Type': 'application/json'}, method=method)
    with urllib.request.urlopen(req, timeout=10) as r:
        return r.read()

def commands():
    try:
        path = '/api/agent/commands?server_id=' + urllib.parse.quote(SERVER_ID, safe='')
        queued = json.loads(send(path))
        for c in queued:
            action = c.get('action', '')
            ok, msg = False, 'unsupported action'
            if action in COMMANDS:
                unit = action[len('restart-'):]
                try:
                    p = subprocess.run(['systemctl', 'restart', unit], capture_output=True, text=True, timeout=30)
                    ok = p.returncode == 0
                    msg = 'restarted' if ok else (p.stderr.strip() or 'systemctl failed')
                except Exception as e:
                    msg = str(e)[:500]
            try:
                send('/api/agent/result', {'cmd_id': c.get('cmd_id'), 'server_id': SERVER_ID, 'ok': ok, 'result': msg})
            except Exception as e:
                print('command result error:', e, flush=True)
    except Exception as e:
        print('command poll error:', e, flush=True)

while True:
    try:
        cpu = psutil.cpu_percent(interval=1)
        mem = psutil.virtual_memory().percent
        disk = psutil.disk_usage('/').percent
        current = psutil.net_io_counters()
        now = time.time()
        dt = max(now - prev_time, 0.1)
        rx = max(0, current.bytes_recv - prev.bytes_recv) * 8 / dt / 1e6
        tx = max(0, current.bytes_sent - prev.bytes_sent) * 8 / dt / 1e6
        prev, prev_time = current, now
        services = {s: service(s) for s in SERVICES if s in ALLOWED}
        payload = {'id': SERVER_ID, 'name': NAME, 'country': COUNTRY, 'lat': LAT, 'lon': LON, 'ip': IP, 'cpu': cpu, 'ram': mem, 'disk': disk, 'rx_mbps': rx, 'tx_mbps': tx, 'uptime': time.time() - psutil.boot_time(), 'services': services, 'ping_ms': None}
        send('/api/report', payload)
        commands()
    except Exception as e:
        print('report error:', e, flush=True)
    time.sleep(14)

#!/usr/bin/env python3
import os,time,json,socket,urllib.request,subprocess
import psutil
CENTRAL=os.environ.get('NOVA_URL','').rstrip('/');TOKEN=os.environ.get('NOVA_TOKEN','');SERVER_ID=os.environ.get('NOVA_ID',socket.gethostname());NAME=os.environ.get('NOVA_NAME',socket.gethostname());COUNTRY=os.environ.get('NOVA_COUNTRY','');LAT=float(os.environ.get('NOVA_LAT','0'));LON=float(os.environ.get('NOVA_LON','0'));SERVICES=os.environ.get('NOVA_SERVICES','xray,openvpn,amneziawg,sing-box,docker').split(',')
ALLOWED={'xray','openvpn','amneziawg','sing-box','docker'}
if not CENTRAL or not TOKEN:raise SystemExit('NOVA_URL and NOVA_TOKEN required')
if not(-90<=LAT<=90 and -180<=LON<=180):raise SystemExit('Invalid coordinates')
def getgeo():
 try:
  req=urllib.request.Request('http://ip-api.com/json/?fields=status,country,lat,lon,query',headers={'User-Agent':'NOVA-Monitor'})
  with urllib.request.urlopen(req,timeout=5) as r:return json.loads(r.read())
 except Exception:return {}
geo=getgeo()
if not COUNTRY:COUNTRY=geo.get('country','')
if LAT==0 and LON==0 and geo.get('status')=='success':LAT=float(geo.get('lat',0));LON=float(geo.get('lon',0))
IP=geo.get('query','')
prev=psutil.net_io_counters();prev_time=time.time()
def service(name):
 try:return subprocess.run(['systemctl','is-active','--quiet',name],timeout=3).returncode==0
 except Exception:return False
def send(path,payload=None):
 req=urllib.request.Request(CENTRAL+path,data=(json.dumps(payload).encode() if payload is not None else None),headers={'Authorization':'Bearer '+TOKEN,'Content-Type':'application/json'},method='POST' if payload is not None else 'GET')
 with urllib.request.urlopen(req,timeout=10) as r:return r.read()
def commands():
 try:
  for c in json.loads(send('/api/agent/commands?server_id='+urllib.parse.quote(SERVER_ID))):
   action=c['action'];ok=False;msg='unsupported'
   service_name=action.replace('restart-','')
   if service_name in ALLOWED:
    try:
     p=subprocess.run(['systemctl','restart',service_name],capture_output=True,text=True,timeout=30);ok=p.returncode==0;msg='restarted' if ok else (p.stderr.strip() or 'systemctl failed')
    except Exception as e:msg=str(e)
   send('/api/agent/result',{'cmd_id':c['cmd_id'],'ok':ok,'result':msg})
 except Exception as e:print('command poll error',e,flush=True)
while True:
 try:
  cpu=psutil.cpu_percent(interval=1);mem=psutil.virtual_memory().percent;disk=psutil.disk_usage('/').percent;current=psutil.net_io_counters();now=time.time();dt=max(now-prev_time,.1);rx=max(0,current.bytes_recv-prev.bytes_recv)*8/dt/1e6;tx=max(0,current.bytes_sent-prev.bytes_sent)*8/dt/1e6;prev=current;prev_time=now
  services={s.strip():service(s.strip()) for s in SERVICES if s.strip()}
  payload={'id':SERVER_ID,'name':NAME,'country':COUNTRY,'lat':LAT,'lon':LON,'ip':IP,'cpu':cpu,'ram':mem,'disk':disk,'rx_mbps':rx,'tx_mbps':tx,'uptime':time.time()-psutil.boot_time(),'services':services,'ping_ms':None}
  send('/api/report',payload);commands()
 except Exception as e:print('report error:',e,flush=True)
 time.sleep(14)

#!/usr/bin/env python3
import os,time,json,socket,urllib.request,subprocess
import psutil
CENTRAL=os.environ.get('NOVA_URL','').rstrip('/');TOKEN=os.environ.get('NOVA_TOKEN','');SERVER_ID=os.environ.get('NOVA_ID',socket.gethostname());NAME=os.environ.get('NOVA_NAME',socket.gethostname());COUNTRY=os.environ.get('NOVA_COUNTRY','')
LAT=float(os.environ.get('NOVA_LAT','0'));LON=float(os.environ.get('NOVA_LON','0'));SERVICES=os.environ.get('NOVA_SERVICES','xray,openvpn,amneziawg,sing-box,docker').split(',')
if not CENTRAL or not TOKEN:raise SystemExit('NOVA_URL and NOVA_TOKEN required')
if not(-90<=LAT<=90 and -180<=LON<=180):raise SystemExit('Invalid latitude/longitude')
prev=psutil.net_io_counters();prev_time=time.time()
def service(name):
 try:return subprocess.run(['systemctl','is-active','--quiet',name],timeout=3).returncode==0
 except Exception:return False
while True:
 try:
  cpu=psutil.cpu_percent(interval=1);mem=psutil.virtual_memory().percent;disk=psutil.disk_usage('/').percent;current=psutil.net_io_counters();now=time.time();dt=max(now-prev_time,.1);rx=max(0,current.bytes_recv-prev.bytes_recv)*8/dt/1e6;tx=max(0,current.bytes_sent-prev.bytes_sent)*8/dt/1e6;prev=current;prev_time=now
  services={s.strip():service(s.strip()) for s in SERVICES if s.strip()}
  payload={'id':SERVER_ID,'name':NAME,'country':COUNTRY,'lat':LAT,'lon':LON,'ip':'','cpu':cpu,'ram':mem,'disk':disk,'rx_mbps':rx,'tx_mbps':tx,'uptime':time.time()-psutil.boot_time(),'services':services,'ping_ms':None}
  req=urllib.request.Request(CENTRAL+'/api/report',data=json.dumps(payload).encode(),headers={'Content-Type':'application/json','Authorization':'Bearer '+TOKEN},method='POST')
  with urllib.request.urlopen(req,timeout=10) as response:response.read()
 except Exception as e:print('report error:',e,flush=True)
 time.sleep(14)

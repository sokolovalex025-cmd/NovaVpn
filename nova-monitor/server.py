import os,time,sqlite3,secrets,base64,shlex
from fastapi import FastAPI,HTTPException,Header,Request
from fastapi.responses import HTMLResponse,Response,JSONResponse
from pydantic import BaseModel
DB=os.environ.get('NOVA_DB','/opt/nova-monitor/data.sqlite3');TOKEN=os.environ.get('NOVA_TOKEN','');USER=os.environ.get('NOVA_USER','admin');PASS=os.environ.get('NOVA_PASS','')
if not TOKEN or not PASS:raise RuntimeError('NOVA_TOKEN and NOVA_PASS required')
app=FastAPI(title='NOVA Monitor v1.5 OTA')
def db():
 c=sqlite3.connect(DB);c.row_factory=sqlite3.Row
 c.execute('CREATE TABLE IF NOT EXISTS servers (id TEXT PRIMARY KEY,name TEXT,country TEXT,lat REAL,lon REAL,ip TEXT,seen REAL,payload TEXT)')
 c.execute('CREATE TABLE IF NOT EXISTS history (id TEXT,ts REAL,cpu REAL,ram REAL,disk REAL,rx REAL,tx REAL)')
 c.execute('CREATE TABLE IF NOT EXISTS alerts (id TEXT,kind TEXT,ts REAL,PRIMARY KEY(id,kind))')
 c.execute('CREATE TABLE IF NOT EXISTS commands (cmd_id INTEGER PRIMARY KEY AUTOINCREMENT,server_id TEXT,action TEXT,status TEXT,result TEXT,created REAL)')
 c.execute('CREATE TABLE IF NOT EXISTS agent_tokens (server_id TEXT PRIMARY KEY,token TEXT NOT NULL,created REAL)')
 c.commit();return c
@app.middleware('http')
async def auth(request:Request,call_next):
 if request.url.path in ['/api/report','/api/agent/commands','/api/agent/result']:return await call_next(request)
 hdr=request.headers.get('authorization','');expected='Basic '+base64.b64encode((USER+':'+PASS).encode()).decode()
 if not secrets.compare_digest(hdr,expected):
  from starlette.responses import Response
  return Response('Authentication required',401,headers={'WWW-Authenticate':'Basic'})
 return await call_next(request)
class Report(BaseModel):
 id:str;name:str;country:str='';lat:float=0;lon:float=0;ip:str='';cpu:float=0;ram:float=0;disk:float=0;rx_mbps:float=0;tx_mbps:float=0;uptime:float=0;services:dict={};ping_ms:float|None=None
class CommandResult(BaseModel):
 cmd_id:int;server_id:str;result:str;ok:bool

def verify_agent(server_id, authorization):
 c=db();row=c.execute('SELECT token FROM agent_tokens WHERE server_id=?',(server_id,)).fetchone();c.close()
 expected='Bearer '+(row['token'] if row else TOKEN)
 if not secrets.compare_digest(authorization or '', expected): raise HTTPException(401,'Invalid agent credentials')
def telegram(msg):
 token=os.getenv('TG_TOKEN','');chat=os.getenv('TG_CHAT','')
 if not token or not chat:return
 try:
  import urllib.request,urllib.parse
  urllib.request.urlopen('https://api.telegram.org/bot'+token+'/sendMessage',urllib.parse.urlencode({'chat_id':chat,'text':msg}).encode(),timeout=5).read()
 except Exception as e:print('Telegram error',e)
@app.post('/api/report')
def report(r:Report,authorization:str|None=Header(None)):
 verify_agent(r.id,authorization)
 now=time.time();c=db();payload=r.model_dump_json()
 c.execute('INSERT INTO servers VALUES(?,?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,country=excluded.country,lat=excluded.lat,lon=excluded.lon,ip=excluded.ip,seen=excluded.seen,payload=excluded.payload',(r.id,r.name,r.country,r.lat,r.lon,r.ip,now,payload))
 c.execute('INSERT INTO history VALUES(?,?,?,?,?,?,?)',(r.id,now,r.cpu,r.ram,r.disk,r.rx_mbps,r.tx_mbps));c.execute('DELETE FROM history WHERE ts < ?',(now-7*86400,))
 for kind,val in [('CPU',r.cpu),('RAM',r.ram),('DISK',r.disk)]:
  if val>=90:
   last=c.execute('SELECT ts FROM alerts WHERE id=? AND kind=?',(r.id,kind)).fetchone()
   if not last or now-last['ts']>900:c.execute('INSERT OR REPLACE INTO alerts VALUES(?,?,?)',(r.id,kind,now));telegram(f'NOVA ALERT: {r.name} {kind} {val:.1f}%')
 c.commit();c.close();return {'ok':True}
@app.get('/api/agent/commands')
def agent_commands(server_id:str,authorization:str|None=Header(None)):
 verify_agent(server_id,authorization)
 c=db();rows=c.execute("SELECT cmd_id,action FROM commands WHERE server_id=? AND status='queued' ORDER BY cmd_id",(server_id,)).fetchall()
 for x in rows:c.execute("UPDATE commands SET status='sent' WHERE cmd_id=?",(x['cmd_id'],))
 c.commit();c.close();return [dict(x) for x in rows]
@app.post('/api/agent/result')
def agent_result(r:CommandResult,authorization:str|None=Header(None)):
 verify_agent(r.server_id,authorization)
 c=db();row=c.execute('SELECT server_id,status FROM commands WHERE cmd_id=?',(r.cmd_id,)).fetchone();
 if not row or row['server_id']!=r.server_id or row['status']!='sent':c.close();raise HTTPException(404,'Command not found or invalid result')
 c.execute('UPDATE commands SET status=?,result=? WHERE cmd_id=?',( 'done' if r.ok else 'failed',r.result[:500],r.cmd_id));c.commit();c.close();return {'ok':True}
@app.post('/api/command/{server_id}/{action}')
def command(server_id:str,action:str):
 if action not in ['restart-xray','restart-openvpn','restart-amneziawg','restart-sing-box','restart-docker']:raise HTTPException(400,'Unsupported action')
 c=db();row=c.execute('SELECT seen FROM servers WHERE id=?',(server_id,)).fetchone()
 if not row or time.time()-row['seen']>90:c.close();raise HTTPException(409,'Server offline')
 c.execute("INSERT INTO commands(server_id,action,status,created) VALUES(?,?,?,?)",(server_id,action,'queued',time.time()));cid=c.execute('SELECT last_insert_rowid()').fetchone()[0];c.commit();c.close();return {'queued':True,'command_id':cid}
class NewServer(BaseModel):
 name:str;country:str='';id:str=''
@app.post('/api/server/create')
def create_server(r:NewServer):
 ident=(r.id or r.name.lower()).strip().replace(' ','-')
 ident=''.join(ch for ch in ident if ch.isalnum() or ch in '-_').strip('-_')[:40]
 if not ident: ident='nova-'+secrets.token_hex(4)
 c=db();exists=c.execute('SELECT 1 FROM servers WHERE id=?',(ident,)).fetchone() or c.execute('SELECT 1 FROM agent_tokens WHERE server_id=?',(ident,)).fetchone()
 if exists: c.close();raise HTTPException(409,'Server ID already exists')
 base=os.getenv('NOVA_CENTRAL_URL','').rstrip('/')
 if not base or not base.startswith('https://'): raise HTTPException(400,'NOVA_CENTRAL_URL must be a public HTTPS URL')
 token=secrets.token_urlsafe(32)
 c.execute('INSERT INTO agent_tokens(server_id,token,created) VALUES(?,?,?)',(ident,token,time.time()));c.commit();c.close()
 country=r.country.replace("'","")
 name=r.name.replace("'","")
 args=[base,token,ident,name,country]
 cmd='curl -fsSL https://raw.githubusercontent.com/sokolovalex025-cmd/NovaVpn/main/nova-monitor/install-agent.sh -o /tmp/nova-agent-install.sh && bash /tmp/nova-agent-install.sh '+ ' '.join(shlex.quote(a) for a in args)
 return {'id':ident,'command':cmd}
@app.get('/api/servers')
def servers():
 c=db();rows=c.execute('SELECT payload,seen FROM servers').fetchall();c.close();out=[]
 for row in rows:d=Report.model_validate_json(row['payload']).model_dump();d['seen']=row['seen'];d['online']=time.time()-row['seen']<90;out.append(d)
 return out
@app.get('/api/history/{server_id}')
def history(server_id:str):
 c=db();rows=c.execute('SELECT ts,cpu,ram,disk,rx,tx FROM history WHERE id=? ORDER BY ts DESC LIMIT 300',(server_id,)).fetchall();c.close();return [dict(x) for x in rows]
@app.get('/api/commands')
def commands():
 c=db();rows=c.execute('SELECT cmd_id,server_id,action,status,result,created FROM commands ORDER BY cmd_id DESC LIMIT 50').fetchall();c.close();return [dict(x) for x in rows]
HTML='''<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>NOVA Monitor</title><meta name="theme-color" content="#0b1220"><link rel="manifest" href="/manifest.json"><link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css"><style>body{margin:0;background:#0b1220;color:#e5edf7;font:15px system-ui}header{padding:18px;background:#111c2e}main{padding:16px;max-width:1400px;margin:auto}.cards,.list{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px}.card,.server{background:#142137;border:1px solid #25344a;border-radius:12px;padding:15px;margin-bottom:12px}.muted{color:#93a4ba;font-size:12px}.num{font-size:24px;font-weight:bold}#map{height:55vh;min-height:340px;border-radius:14px}.green{color:#67e8a5}.red{color:#ff7373}canvas{width:100%;height:180px}button{background:#263954;color:white;border:0;border-radius:8px;padding:8px;margin:3px;cursor:pointer}button:hover{background:#385577}@media(max-width:600px){#map{height:35vh;min-height:230px}header{position:sticky;top:0;z-index:100;padding:14px}main{padding:10px}.cards{grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}.card,.server{padding:12px;border-radius:10px}.num{font-size:20px}.server button{padding:9px 7px;font-size:12px;width:calc(50% - 8px)}canvas{height:130px}.list{grid-template-columns:1fr}body{padding-bottom:20px}#serverFilter{width:100%;box-sizing:border-box;padding:12px;border-radius:10px;background:#142137;border:1px solid #25344a;color:#fff;margin:8px 0}#filterButtons button{padding:10px 14px}}</style></head><body><header><b>✦ NOVA MONITOR v1.5</b><span id="status" style="float:right">Connecting</span></header><main><button onclick="addServer()">＋ Добавить сервер</button><button onclick="updateMonitor()">⬆ Обновить NOVA</button><section class="cards"><div class="card">ONLINE<div class="num" id="online">—</div></div><div class="card">AVG CPU<div class="num" id="cpu">—</div></div><div class="card">AVG RAM<div class="num" id="ram">—</div></div><div class="card">ALERTS<div class="num" id="alerts">—</div></div></section><div id="filterButtons"><button onclick="setFilter('all')">Все</button><button onclick="setFilter('online')">Online</button><button onclick="setFilter('offline')">Offline</button></div><input id="serverFilter" placeholder="Поиск серверов..." oninput="load()"><div id="map"></div><div class="list" id="list"></div><h3>Command history</h3><div id="commands"></div></main><script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script><script>
let map=null,markers=[],filterMode='all';try{if(window.L){map=L.map('map').setView([25,10],2);L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}',{maxZoom:18,attribution:'© OpenStreetMap'}).addTo(map);}else{document.getElementById('map').textContent='Карта недоступна; список серверов работает.';}}catch(mapErr){document.getElementById('map').textContent='Карта недоступна; список серверов работает.';}function setFilter(f){filterMode=f;load()}const fmt=v=>Number(v||0).toFixed(1);function el(tag,txt,cls){let n=document.createElement(tag);n.textContent=txt;if(cls)n.className=cls;return n}
async function updateMonitor(){if(!confirm('Создать резервную копию и обновить NOVA Monitor?'))return;try{let r=await fetch('/api/update',{method:'POST'});let j=await r.json();alert(r.ok?(j.message||'Обновление запущено'):('Ошибка: '+(j.detail||r.status)))}catch(e){alert('Запрос обновления не удался')}}
async function addServer(){let name=prompt('Имя сервера (например Sweden VPS)');if(!name)return;let country=prompt('Страна (например Sweden)','');if(country===null)return;let id=prompt('ID (латиница, пусто = из имени)','');if(id===null)return;try{let r=await fetch('/api/server/create',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name,country,id})});let j=await r.json();if(!r.ok){alert(j.detail||'Ошибка');return}prompt('Скопируйте команду и выполните на новом VPS:',j.command)}catch(e){alert('Ошибка подключения')}}
async function action(id,a){if(!confirm('Send '+a+' command to '+id+'?'))return;try{let r=await fetch('/api/command/'+encodeURIComponent(id)+'/'+a,{method:'POST'});let j=await r.json();alert(r.ok?'Command queued #'+j.command_id:'Error: '+(j.detail||r.status));load()}catch(e){alert('Request failed')}}
async function draw(canvas,id){try{let r=await fetch('/api/history/'+encodeURIComponent(id));let data=(await r.json()).reverse();let ctx=canvas.getContext('2d'),w=canvas.width=canvas.clientWidth||300,h=canvas.height=180;ctx.clearRect(0,0,w,h);for(let [key,color] of [['cpu','#60a5fa'],['ram','#34d399'],['disk','#fbbf24']]){ctx.strokeStyle=color;ctx.beginPath();data.forEach((v,i)=>{let x=i/(Math.max(1,data.length-1))*w,y=h-(Number(v[key])/100*h);i?ctx.lineTo(x,y):ctx.moveTo(x,y)});ctx.stroke()}}catch(e){}}
async function load(){try{let r=await fetch('/api/servers');if(!r.ok)throw Error();let s=await r.json();let q=(document.getElementById('serverFilter')?.value||'').toLowerCase();s=s.filter(x=>(filterMode==='all'||(filterMode==='online'?x.online:!x.online))&&(!q||[x.name,x.id,x.country,x.ip].join(' ').toLowerCase().includes(q)));if(map){markers.forEach(m=>map.removeLayer(m));}markers=[];let on=s.filter(x=>x.online);document.getElementById('online').textContent=on.length+' / '+s.length;document.getElementById('cpu').textContent=s.length?fmt(s.reduce((a,x)=>a+x.cpu,0)/s.length)+'%':'—';document.getElementById('ram').textContent=s.length?fmt(s.reduce((a,x)=>a+x.ram,0)/s.length)+'%':'—';document.getElementById('alerts').textContent=s.filter(x=>!x.online||x.cpu>=90||x.ram>=90||x.disk>=90).length;document.getElementById('status').textContent='LIVE';let list=document.getElementById('list');list.replaceChildren();for(let x of s){if(map&&Number.isFinite(x.lat)&&Number.isFinite(x.lon)&&!(x.lat===0&&x.lon===0)){let color=x.online?(x.cpu>=90||x.ram>=90||x.disk>=90?'#fbbf24':'#67e8a5'):'#ff7373';let m=L.circleMarker([x.lat,x.lon],{radius:9,color,fillColor:color,fillOpacity:.9}).addTo(map);let pop=el('div',x.name+' | '+x.country+' | '+(x.online?'Online':'Offline'));m.bindPopup(pop);markers.push(m)}let d=document.createElement('div');d.className='server';d.append(el('b',x.name));d.append(el('span',' ● '+(x.online?'ONLINE':'OFFLINE'),x.online?'green':'red'));d.append(el('div',x.country+' · '+x.ip,'muted'));d.append(el('p','CPU '+fmt(x.cpu)+'% · RAM '+fmt(x.ram)+'% · Disk '+fmt(x.disk)+'%'));d.append(el('p','RX '+fmt(x.rx_mbps)+' Mbps · TX '+fmt(x.tx_mbps)+' Mbps','muted'));d.append(el('p',Object.entries(x.services||{}).map(([k,v])=>k+': '+(v?'OK':'DOWN')).join(' · '),'muted'));for(let a of ['restart-xray','restart-openvpn','restart-amneziawg','restart-sing-box','restart-docker']){let b=el('button',a.replace('restart-','Restart '));b.onclick=()=>action(x.id,a);d.append(b)}let c=document.createElement('canvas');c.height=180;d.append(c);list.append(d);draw(c,x.id)}let cr=await fetch('/api/commands');if(cr.ok){let cmds=await cr.json(),box=document.getElementById('commands');box.replaceChildren();cmds.forEach(x=>box.append(el('div', '#'+x.cmd_id+' · '+x.server_id+' · '+x.action+' · '+x.status+(x.result?' · '+x.result:''),'muted')))}}catch(e){document.getElementById('status').textContent='Connection error'}}
if('serviceWorker' in navigator)navigator.serviceWorker.register('/sw.js').catch(()=>{});load();setInterval(load,15000)</script></body></html>'''

@app.get('/',response_class=HTMLResponse)
def dashboard():
 return HTML

@app.get('/manifest.json')
def manifest():
 return JSONResponse({'name':'NOVA Monitor','short_name':'NOVA','start_url':'/','display':'standalone','background_color':'#0b1220','theme_color':'#0b1220','icons':[{'src':'/icon.svg','sizes':'any','type':'image/svg+xml'}]})
@app.get('/sw.js')
def service_worker():
 return Response('self.addEventListener(\"install\",e=>self.skipWaiting());self.addEventListener(\"activate\",e=>e.waitUntil(self.clients.claim()));',media_type='application/javascript')
@app.get('/icon.svg')
def icon():
 return Response('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" rx="100" fill="#0b1220"/><path d="M256 70 420 160v192L256 442 92 352V160Z" fill="#263954"/><path d="M170 335V177h42l88 106V177h42v158h-42l-88-106v106Z" fill="#67e8a5"/></svg>',media_type='image/svg+xml')

@app.get('/api/version')
def version(): return {'version':'1.5.0'}
@app.post('/api/update')
def update():
 import subprocess
 script='/opt/nova-monitor/update.sh'
 if not os.path.isfile(script): raise HTTPException(503,'Updater script missing; install update.sh first')
 try:
  subprocess.run(['systemd-run','--unit=nova-monitor-update','--no-block',script],check=True,capture_output=True,text=True,timeout=8)
  return {'ok':True,'message':'OTA обновление запущено. Панель может временно перезапуститься.'}
 except Exception as e: raise HTTPException(500,'Unable to start updater: '+str(e))

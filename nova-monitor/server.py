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
# Security middleware: Basic-auth brute-force throttling + response headers
_AUTH_FAILS={}; _AUTH_LOCKS={}; _AUTH_WINDOW=600; _AUTH_LIMIT=8; _AUTH_LOCK=900
_AGENT_PATHS={'/api/report','/api/agent/commands','/api/agent/result'}
@app.middleware('http')
async def auth(request:Request,call_next):
 path=request.url.path
 if path in _AGENT_PATHS:
  response=await call_next(request)
 else:
  # App is only bound to loopback behind nginx; nginx overwrites X-Real-IP.
  ip=request.headers.get('x-real-ip') or (request.client.host if request.client else 'unknown')
  now=time.time()
  if _AUTH_LOCKS.get(ip,0)>now:
   response=Response('Too many failed login attempts. Try again later.',429,headers={'Retry-After':str(int(_AUTH_LOCKS[ip]-now))})
  else:
   hdr=request.headers.get('authorization','');expected='Basic '+base64.b64encode((USER+':'+PASS).encode()).decode()
   if not secrets.compare_digest(hdr,expected):
    failures=[t for t in _AUTH_FAILS.get(ip,[]) if now-t<_AUTH_WINDOW];failures.append(now);_AUTH_FAILS[ip]=failures
    if len(failures)>=_AUTH_LIMIT:
     _AUTH_LOCKS[ip]=now+_AUTH_LOCK;_AUTH_FAILS[ip]=[]
     response=Response('Temporarily blocked after repeated failed logins.',429,headers={'Retry-After':str(_AUTH_LOCK)})
    else:
     response=Response('Authentication required',401,headers={'WWW-Authenticate':'Basic','Cache-Control':'no-store'})
   else:
    _AUTH_FAILS.pop(ip,None);_AUTH_LOCKS.pop(ip,None);response=await call_next(request)
 # Security headers on all responses
 response.headers.setdefault('X-Content-Type-Options','nosniff')
 response.headers.setdefault('X-Frame-Options','DENY')
 response.headers.setdefault('Referrer-Policy','same-origin')
 response.headers.setdefault('Cache-Control','no-store')
 response.headers.setdefault('Permissions-Policy','camera=(), microphone=(), geolocation=()')
 return response
class Report(BaseModel):
 id:str;name:str;country:str='';lat:float=0;lon:float=0;ip:str='';cpu:float=0;ram:float=0;disk:float=0;rx_mbps:float=0;tx_mbps:float=0;uptime:float=0;services:dict={};ping_ms:float|None=None
class CommandResult(BaseModel):
 cmd_id:int;server_id:str;result:str;ok:bool

def verify_agent(server_id, authorization):
 c=db();row=c.execute('SELECT token FROM agent_tokens WHERE server_id=?',(server_id,)).fetchone();c.close()
 if not row: raise HTTPException(401,'Agent not registered')
 expected='Bearer '+row['token']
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
@app.get('/api/alerts')
def get_alerts():
 c=db();rows=c.execute('SELECT id,kind,ts FROM alerts ORDER BY ts DESC LIMIT 100').fetchall();c.close();return [dict(x) for x in rows]
@app.get('/api/commands')
def commands():
 c=db();rows=c.execute('SELECT cmd_id,server_id,action,status,result,created FROM commands ORDER BY cmd_id DESC LIMIT 50').fetchall();c.close();return [dict(x) for x in rows]
HTML='''<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>NOVA Monitor</title><meta name="theme-color" content="#0b1220"><link rel="manifest" href="/manifest.json"><link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css"><style>
:root{--bg:#090f1c;--panel:#111b2c;--panel2:#16243a;--line:#25354c;--txt:#e7eef9;--muted:#8ea1bb;--accent:#65e6a7;--blue:#76a9ff;--danger:#ff727a}*{box-sizing:border-box}body{margin:0;background:radial-gradient(ellipse at 12% 8%,rgba(42,104,156,.30),transparent 42%),radial-gradient(ellipse at 88% 16%,rgba(38,160,125,.18),transparent 38%),radial-gradient(ellipse at 70% 92%,rgba(86,65,165,.20),transparent 45%),linear-gradient(145deg,#070b15,#0b1424 55%,#08101d);background-attachment:fixed;color:var(--txt);font:14px system-ui,-apple-system,Segoe UI,sans-serif}body:before{content:'';position:fixed;inset:0;pointer-events:none;z-index:-1;background-image:linear-gradient(rgba(255,255,255,.025) 1px,transparent 1px),linear-gradient(90deg,rgba(255,255,255,.025) 1px,transparent 1px);background-size:38px 38px}.tile,.panel,.server{background:rgba(17,27,44,.82);backdrop-filter:blur(12px);-webkit-backdrop-filter:blur(12px)}.side{background:rgba(13,22,38,.86);backdrop-filter:blur(16px);-webkit-backdrop-filter:blur(16px)}button,input{font:inherit}button{cursor:pointer;border:1px solid var(--line);background:var(--panel2);color:var(--txt);padding:10px 12px;border-radius:10px;transition:.15s}button:hover{border-color:#6585ae;background:#213651}.shell{min-height:100vh;display:flex}.side{width:238px;flex-shrink:0;background:#0d1626;border-right:1px solid var(--line);padding:20px 14px;position:sticky;top:0;height:100vh}.brand{display:flex;align-items:center;gap:10px;font-weight:800;font-size:19px;padding:8px 10px 24px}.logo{width:35px;height:35px;border-radius:11px;background:linear-gradient(135deg,#65e6a7,#4788ff);display:grid;place-items:center;color:#081322;font-weight:900}.nav{display:grid;gap:6px}.nav button{background:transparent;border-color:transparent;text-align:left;color:#9eb0c9;padding:12px 14px}.nav button.active,.nav button:hover{background:#1a2a41;border-color:#253b57;color:white}.nav button span{margin-right:10px}.sidefoot{position:absolute;bottom:18px;left:18px;color:var(--muted);font-size:12px}.content{min-width:0;flex:1;padding:25px clamp(14px,3vw,36px);max-width:1600px}.top{display:flex;align-items:center;justify-content:space-between;gap:15px;margin-bottom:24px}.top h1{font-size:25px;margin:0}.topright{display:flex;gap:8px;flex-wrap:wrap}.muted{color:var(--muted);font-size:12px}.grid{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:13px}.tile,.panel,.server{background:var(--panel);border:1px solid var(--line);border-radius:16px;padding:17px}.tile .label{color:var(--muted);font-size:12px}.tile .value{font-size:27px;font-weight:750;margin-top:8px}.tile .sub{font-size:12px;color:var(--muted);margin-top:5px}.panel{margin-top:16px}.panelhead{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:13px}.panelhead h2{font-size:16px;margin:0}.list{display:grid;grid-template-columns:repeat(auto-fit,minmax(290px,1fr));gap:14px;margin-top:15px}.server h3{margin:0;font-size:17px}.serverhead{display:flex;justify-content:space-between;align-items:center}.badge{border-radius:30px;padding:5px 9px;font-size:11px;background:#203148;color:var(--muted)}.badge.on{background:#12352a;color:var(--accent)}.badge.off{background:#3a2029;color:var(--danger)}.stats{display:grid;grid-template-columns:repeat(3,1fr);gap:8px;margin:15px 0}.stat{background:#0d1728;border-radius:10px;padding:10px}.stat b{display:block;font-size:16px;margin-top:4px}.actions{display:flex;flex-wrap:wrap;gap:5px}.actions button{font-size:11px;padding:7px 9px}.canvas{width:100%;height:150px;display:block;margin-top:14px}.filters{display:flex;gap:8px;flex-wrap:wrap}.filters input{min-width:220px;flex:1;background:#0d1728;border:1px solid var(--line);border-radius:10px;padding:11px;color:white}.filters button.active{border-color:var(--accent);color:var(--accent)}#map{height:55vh;min-height:340px;border-radius:13px;overflow:hidden}.table{width:100%;border-collapse:collapse}.table td{padding:10px 8px;border-bottom:1px solid var(--line);vertical-align:top}.empty{padding:25px;text-align:center;color:var(--muted)}.view{display:none}.view.active{display:block}.mobilebar{display:none}.rowtools{display:flex;gap:8px;flex-wrap:wrap}
@media(max-width:1050px){.grid{grid-template-columns:repeat(2,minmax(0,1fr))}.side{width:205px}}
@media(max-width:700px){.shell{display:block}.side{display:none}.content{padding:16px 12px 90px}.top{align-items:flex-start;flex-direction:column}.top h1{font-size:22px}.topright{width:100%}.topright button{flex:1}.grid{grid-template-columns:repeat(2,minmax(0,1fr));gap:9px}.tile{padding:13px}.tile .value{font-size:22px}.list{grid-template-columns:1fr}.mobilebar{display:flex;position:fixed;bottom:0;left:0;right:0;z-index:999;background:#0d1626;border-top:1px solid var(--line);overflow-x:auto;padding:7px 5px calc(7px + env(safe-area-inset-bottom));gap:3px}.mobilebar button{flex:1;min-width:60px;border:0;background:transparent;padding:8px 5px;font-size:10px;color:var(--muted)}.mobilebar button.active{color:var(--accent);background:#17263b}.mobilebar button span{display:block;font-size:18px;margin-bottom:3px}.panel{padding:13px}#map{height:40vh;min-height:240px}.actions button{flex:1;min-width:95px}.filters input{min-width:100%}}
</style></head><body><div class="shell"><aside class="side"><div class="brand"><div class="logo">N</div>NOVA MONITOR</div><nav class="nav" id="nav"><button data-view="overview" class="active"><span>⌂</span>Обзор</button><button data-view="servers"><span>▤</span>Серверы</button><button data-view="mapview"><span>⌖</span>Карта</button><button data-view="monitoring"><span>⌁</span>Мониторинг</button><button data-view="commands"><span>⚡</span>Команды</button><button data-view="history"><span>◷</span>История</button><button data-view="alerts"><span>♧</span>Уведомления</button><button data-view="settings"><span>⚙</span>Настройки</button></nav><div class="sidefoot">NOVA Monitor · live telemetry</div></aside><main class="content"><div class="top"><div><div class="muted">SYSTEM CONTROL</div><h1 id="heading">Обзор</h1></div><div class="topright"><button onclick="addServer()">＋ Добавить сервер</button><button onclick="updateMonitor()">↻ Обновить</button></div></div>
<section class="view active" id="view-overview"><div class="grid"><div class="tile"><div class="label">ONLINE</div><div class="value" id="online">—</div><div class="sub">активные узлы</div></div><div class="tile"><div class="label">CPU AVG</div><div class="value" id="cpu">—</div><div class="sub">средняя нагрузка</div></div><div class="tile"><div class="label">RAM AVG</div><div class="value" id="ram">—</div><div class="sub">использование памяти</div></div><div class="tile"><div class="label">Проблемы</div><div class="value" id="alerts">—</div><div class="sub">offline / высокий ресурс</div></div></div><div class="panel"><div class="panelhead"><h2>Состояние серверов</h2><span class="badge on" id="live">LIVE</span></div><div id="overviewlist" class="list"></div></div></section>
<section class="view" id="view-servers"><div class="panel"><div class="panelhead"><h2>Управление серверами</h2></div><div class="filters"><input id="serverFilter" placeholder="Поиск по имени, стране, IP…" oninput="renderServers()"><button class="active" onclick="setFilter('all',this)">Все</button><button onclick="setFilter('online',this)">Online</button><button onclick="setFilter('offline',this)">Offline</button></div><div id="serverlist" class="list"></div></div></section>
<section class="view" id="view-mapview"><div class="panel"><div class="panelhead"><h2>Географическая карта</h2></div><div id="map"></div><p class="muted">Маркеры показывают состояние узлов.</p></div></section>
<section class="view" id="view-monitoring"><div class="panel"><div class="panelhead"><h2>Мониторинг ресурсов</h2></div><div id="monitorlist" class="list"></div></div></section>
<section class="view" id="view-commands"><div class="panel"><div class="panelhead"><h2>Доступные команды</h2></div><p class="muted">Команды отправляются агенту сервера и выполняются удалённо.</p><div id="commandservers" class="list"></div></div></section>
<section class="view" id="view-history"><div class="panel"><div class="panelhead"><h2>История выполнения</h2></div><div id="historybox"></div></div></section>
<section class="view" id="view-alerts"><div class="panel"><div class="panelhead"><h2>События и уведомления</h2></div><div id="alertbox"></div><p class="muted">Уведомления о критической нагрузке отправляются в Telegram при настройке TG_TOKEN и TG_CHAT на центральном сервере.</p></div></section>
<section class="view" id="view-settings"><div class="panel"><div class="panelhead"><h2>Настройки приложения</h2></div><div class="rowtools"><button onclick="addServer()">＋ Добавить сервер</button><button onclick="updateMonitor()">↻ Проверить / обновить версию</button></div><p class="muted">Версия приложения: <span id="version">проверка…</span></p><p>Данные, авторизация и агентская система сохранены. Интерфейс работает поверх существующего API.</p><p class="muted">Для установки на телефон: меню браузера → «Установить приложение» / «Добавить на главный экран».</p></div></section>
<div id="detailModal" style="display:none;position:fixed;inset:0;background:#0009;z-index:1200;padding:16px;overflow:auto" onclick="if(event.target===this)closeDetail()"><div style="max-width:900px;margin:5vh auto;background:var(--panel);border:1px solid var(--line);border-radius:18px;padding:20px"><div class="panelhead"><h2 id="detailTitle">Server</h2><button onclick="closeDetail()">✕</button></div><div id="detailContent"></div></div></div></main></div><nav class="mobilebar" id="mobilebar"><button data-view="overview" class="active"><span>⌂</span>Обзор</button><button data-view="servers"><span>▤</span>Сервера</button><button data-view="mapview"><span>⌖</span>Карта</button><button data-view="monitoring"><span>⌁</span>Монитор</button><button data-view="history"><span>◷</span>История</button><button data-view="settings"><span>⚙</span>Настройки</button></nav>
<script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script><script>
let map=null,markers=[],filterMode='all',serversCache=[],commandsCache=[];const titles={overview:'Обзор',servers:'Серверы',mapview:'Карта',monitoring:'Мониторинг',commands:'Команды',history:'История',alerts:'Уведомления',settings:'Настройки'};document.querySelectorAll('[data-view]').forEach(b=>b.addEventListener('click',()=>navigate(b.dataset.view)));function navigate(v){document.querySelectorAll('.view').forEach(x=>x.classList.remove('active'));document.getElementById('view-'+v)?.classList.add('active');document.querySelectorAll('[data-view]').forEach(x=>x.classList.toggle('active',x.dataset.view===v));document.getElementById('heading').textContent=titles[v]||'NOVA';if(v==='mapview'&&map)setTimeout(()=>map.invalidateSize(),150)}function setFilter(f,b){filterMode=f;document.querySelectorAll('#view-servers .filters button').forEach(x=>x.classList.remove('active'));b?.classList.add('active');renderServers()}const fmt=v=>Number(v||0).toFixed(1);function el(tag,txt,cls){let n=document.createElement(tag);n.textContent=txt;if(cls)n.className=cls;return n}function statusBadge(x){return el('span',x.online?'ONLINE':'OFFLINE','badge '+(x.online?'on':'off'))}
async function updateMonitor(){if(!confirm('Создать резервную копию и обновить NOVA Monitor?'))return;try{let r=await fetch('/api/update',{method:'POST'});let j=await r.json();alert(r.ok?(j.message||'Обновление запущено'):('Ошибка: '+(j.detail||r.status)))}catch(e){alert('Запрос обновления не удался')}}
async function addServer(){let name=prompt('Имя сервера (например Sweden VPS)');if(!name)return;let country=prompt('Страна (например Sweden)','');if(country===null)return;let id=prompt('ID (латиница, пусто = из имени)','');if(id===null)return;try{let r=await fetch('/api/server/create',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name,country,id})});let j=await r.json();if(!r.ok){alert(j.detail||'Ошибка');return}prompt('Скопируйте команду и выполните на новом VPS:',j.command)}catch(e){alert('Ошибка подключения')}}
async function action(id,a){if(!confirm('Отправить команду '+a+' на '+id+'?'))return;try{let r=await fetch('/api/command/'+encodeURIComponent(id)+'/'+a,{method:'POST'});let j=await r.json();alert(r.ok?'Команда отправлена #'+j.command_id:'Ошибка: '+(j.detail||r.status));load()}catch(e){alert('Ошибка запроса')}}
async function draw(canvas,id){try{let r=await fetch('/api/history/'+encodeURIComponent(id));let data=(await r.json()).reverse(),ctx=canvas.getContext('2d'),w=canvas.width=canvas.clientWidth||300,h=canvas.height=150;ctx.clearRect(0,0,w,h);for(let [key,color] of [['cpu','#76a9ff'],['ram','#65e6a7'],['disk','#fbbf24']]){ctx.strokeStyle=color;ctx.lineWidth=2;ctx.beginPath();data.forEach((v,i)=>{let x=i/(Math.max(1,data.length-1))*w,y=h-(Number(v[key])/100*h);i?ctx.lineTo(x,y):ctx.moveTo(x,y)});ctx.stroke()}}catch(e){}}
function serverCard(x,container,mode){let d=document.createElement('article');d.className='server';let head=document.createElement('div');head.className='serverhead';head.append(el('h3',x.name),statusBadge(x));d.append(head,el('div',x.country+' · '+x.ip,'muted'));let details=el('button','ℹ Подробно');details.style.marginTop='10px';details.style.width='100%';details.onclick=()=>showDetail(x.id);d.append(details);let stats=document.createElement('div');stats.className='stats';for(let [k,v] of [['CPU',fmt(x.cpu)+'%'],['RAM',fmt(x.ram)+'%'],['Disk',fmt(x.disk)+'%']]){let s=document.createElement('div');s.className='stat';s.append(el('span',k,'muted'),el('b',v));stats.append(s)}d.append(stats,el('div','RX '+fmt(x.rx_mbps)+' Mbps · TX '+fmt(x.tx_mbps)+' Mbps','muted'),el('p',Object.entries(x.services||{}).map(([k,v])=>k+': '+(v?'OK':'DOWN')).join(' · '),'muted'));if(mode==='commands'||mode==='servers'){let a=document.createElement('div');a.className='actions';for(let cmd of ['restart-xray','restart-openvpn','restart-amneziawg','restart-sing-box','restart-docker']){let b=el('button','↻ '+cmd.replace('restart-',''));b.onclick=()=>action(x.id,cmd);a.append(b)}d.append(a)}if(mode==='monitoring'){let c=document.createElement('canvas');c.className='canvas';d.append(c);draw(c,x.id)}container.append(d)}
function renderServers(){let q=(document.getElementById('serverFilter')?.value||'').toLowerCase(),s=serversCache.filter(x=>(filterMode==='all'||(filterMode==='online'?x.online:!x.online))&&(!q||[x.name,x.id,x.country,x.ip].join(' ').toLowerCase().includes(q)));let box=document.getElementById('serverlist');box.replaceChildren();s.forEach(x=>serverCard(x,box,'servers'));if(!s.length)box.append(el('div','Серверов не найдено','empty'))}
function render(){let s=serversCache,on=s.filter(x=>x.online);document.getElementById('online').textContent=on.length+' / '+s.length;document.getElementById('cpu').textContent=s.length?fmt(s.reduce((a,x)=>a+x.cpu,0)/s.length)+'%':'—';document.getElementById('ram').textContent=s.length?fmt(s.reduce((a,x)=>a+x.ram,0)/s.length)+'%':'—';document.getElementById('alerts').textContent=s.filter(x=>!x.online||x.cpu>=90||x.ram>=90||x.disk>=90).length;document.getElementById('live').textContent='LIVE · '+new Date().toLocaleTimeString();let o=document.getElementById('overviewlist');o.replaceChildren();on.slice(0,6).forEach(x=>serverCard(x,o,'overview'));if(!on.length)o.append(el('div','Нет активных серверов','empty'));renderServers();let m=document.getElementById('monitorlist');m.replaceChildren();s.forEach(x=>serverCard(x,m,'monitoring'));let c=document.getElementById('commandservers');c.replaceChildren();s.forEach(x=>serverCard(x,c,'commands'));if(map){markers.forEach(z=>map.removeLayer(z));markers=[];s.forEach(x=>{if(Number.isFinite(x.lat)&&Number.isFinite(x.lon)&&!(x.lat===0&&x.lon===0)){let color=x.online?(x.cpu>=90||x.ram>=90||x.disk>=90?'#fbbf24':'#65e6a7'):'#ff727a';let marker=L.circleMarker([x.lat,x.lon],{radius:9,color,fillColor:color,fillOpacity:.9}).addTo(map);marker.bindPopup(x.name+' · '+x.country+' · '+(x.online?'Online':'Offline'));markers.push(marker)}})}}
async function showDetail(id){let x=serversCache.find(z=>z.id===id);if(!x)return;let box=document.getElementById('detailContent');box.replaceChildren();let info=document.createElement('div');info.className='grid';for(let [k,v] of [['ID',x.id],['IP',x.ip||'—'],['Страна',x.country||'—'],['Статус',x.online?'ONLINE':'OFFLINE'],['CPU',fmt(x.cpu)+'%'],['RAM',fmt(x.ram)+'%'],['Диск',fmt(x.disk)+'%'],['Ping',x.ping_ms==null?'—':fmt(x.ping_ms)+' ms'],['RX',fmt(x.rx_mbps)+' Mbps'],['TX',fmt(x.tx_mbps)+' Mbps'],['Uptime',fmt(x.uptime/3600)+' ч'],['Координаты',x.lat+', '+x.lon]]){let tile=document.createElement('div');tile.className='tile';tile.append(el('div',k,'label'),el('div',v,'value'));info.append(tile)}box.append(info);box.append(el('h3','Службы'));box.append(el('div',Object.entries(x.services||{}).map(([k,v])=>k+': '+(v?'RUNNING':'DOWN')).join(' · ')||'Нет данных'));let cv=document.createElement('canvas');cv.className='canvas';cv.style.height='220px';box.append(cv);await draw(cv,id);let actions=document.createElement('div');actions.className='actions';for(let cmd of ['restart-xray','restart-openvpn','restart-amneziawg','restart-sing-box','restart-docker']){let b=el('button','↻ '+cmd.replace('restart-',''));b.onclick=()=>action(id,cmd);actions.append(b)}box.append(actions);document.getElementById('detailTitle').textContent=x.name+' · '+id;document.getElementById('detailModal').style.display='block'}function closeDetail(){document.getElementById('detailModal').style.display='none'}function renderCommands(){let box=document.getElementById('historybox'),alertbox=document.getElementById('alertbox');box.replaceChildren();alertbox.replaceChildren();if(!commandsCache.length){box.append(el('div','История команд пока пустая','empty'));alertbox.append(el('div','Нет событий команд','empty'));return}commandsCache.forEach(x=>{let line=el('div','#'+x.cmd_id+' · '+x.server_id+' · '+x.action+' · '+x.status+(x.result?' · '+x.result:''));line.style.padding='11px 5px';line.style.borderBottom='1px solid var(--line)';box.append(line);let ev=el('div',(x.status==='failed'?'⚠ ':'✓ ')+'#'+x.cmd_id+' · '+x.server_id+' · '+x.action+' · '+x.status+(x.result?' · '+x.result:''));ev.style.padding='11px 5px';ev.style.borderBottom='1px solid var(--line)';alertbox.append(ev)})}
async function renderAlerts(){let box=document.getElementById('alertbox');box.replaceChildren();try{let r=await fetch('/api/alerts');if(!r.ok)throw Error();let a=await r.json();if(!a.length){box.append(el('div','Нет зарегистрированных предупреждений','empty'));return}a.forEach(x=>{let row=document.createElement('div');row.style.cssText='padding:12px 6px;border-bottom:1px solid var(--line)';row.append(el('strong',x.id+' · '+x.kind),el('div',new Date(x.ts*1000).toLocaleString(),'muted'));box.append(row)})}catch(e){box.append(el('div','Не удалось загрузить предупреждения','empty'))}}async function load(){try{let r=await fetch('/api/servers');if(!r.ok)throw Error();serversCache=await r.json();let cr=await fetch('/api/commands');commandsCache=cr.ok?await cr.json():[];document.getElementById('live').className='badge on';render();renderCommands();await renderAlerts()}catch(e){document.getElementById('live').textContent='CONNECTION ERROR';document.getElementById('live').className='badge off'}}
if(window.L){try{map=L.map('map').setView([25,10],2);L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png',{maxZoom:18,attribution:'© OpenStreetMap'}).addTo(map)}catch(e){document.getElementById('map').textContent='Карта временно недоступна'}}else document.getElementById('map').textContent='Карта недоступна (CDN), серверный список работает';if('serviceWorker' in navigator)navigator.serviceWorker.register('/sw.js').catch(()=>{});fetch('/api/version').then(r=>r.json()).then(v=>document.getElementById('version').textContent=v.version).catch(()=>{});load();setInterval(load,15000);
</script></body></html>'''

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

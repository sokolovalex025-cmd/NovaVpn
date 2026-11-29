from fastapi import FastAPI, HTTPException, Header
from fastapi.responses import HTMLResponse
from pydantic import BaseModel
from typing import Optional
import sqlite3, os, time
DB=os.environ.get('NOVA_DB','/opt/nova-monitor/data.sqlite3'); TOKEN=os.environ.get('NOVA_TOKEN','')
if not TOKEN: raise RuntimeError('NOVA_TOKEN is required')
app=FastAPI(title='NOVA Monitor')
def db():
 os.makedirs(os.path.dirname(DB),exist_ok=True); c=sqlite3.connect(DB); c.row_factory=sqlite3.Row
 c.execute('CREATE TABLE IF NOT EXISTS servers (id TEXT PRIMARY KEY,name TEXT,country TEXT,lat REAL,lon REAL,ip TEXT,seen REAL,payload TEXT)')
 c.execute('CREATE TABLE IF NOT EXISTS history (id TEXT,ts REAL,cpu REAL,ram REAL,disk REAL,rx REAL,tx REAL)'); c.commit(); return c
class Report(BaseModel):
 id:str; name:str; country:Optional[str]=''; lat:float; lon:float; ip:Optional[str]=''; cpu:float; ram:float; disk:float; rx_mbps:float=0; tx_mbps:float=0; uptime:float=0; services:dict={}; ping_ms:Optional[float]=None
@app.get('/',response_class=HTMLResponse)
def home(): return HTML
@app.post('/api/report')
def report(r:Report,authorization:Optional[str]=Header(None)):
 if authorization!='Bearer '+TOKEN: raise HTTPException(401,'Unauthorized')
 now=time.time(); payload=r.model_dump_json(); c=db()
 c.execute('INSERT INTO servers VALUES(?,?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,country=excluded.country,lat=excluded.lat,lon=excluded.lon,ip=excluded.ip,seen=excluded.seen,payload=excluded.payload',(r.id,r.name,r.country,r.lat,r.lon,r.ip,now,payload))
 c.execute('INSERT INTO history VALUES(?,?,?,?,?,?,?)',(r.id,now,r.cpu,r.ram,r.disk,r.rx_mbps,r.tx_mbps)); c.execute('DELETE FROM history WHERE ts < ?',(now-7*86400,)); c.commit(); c.close(); return {'ok':True}
@app.get('/api/servers')
def servers():
 c=db(); rows=c.execute('SELECT payload,seen FROM servers').fetchall(); c.close(); out=[]
 for row in rows:
  d=Report.model_validate_json(row['payload']).model_dump(); d['seen']=row['seen']; d['online']=time.time()-row['seen']<90; out.append(d)
 return out
@app.get('/api/history/{server_id}')
def history(server_id:str,authorization:Optional[str]=Header(None)):
 if authorization!='Bearer '+TOKEN: raise HTTPException(401,'Unauthorized')
 c=db(); rows=c.execute('SELECT ts,cpu,ram,disk,rx,tx FROM history WHERE id=? ORDER BY ts DESC LIMIT 300',(server_id,)).fetchall(); c.close(); return [dict(x) for x in rows]
HTML='''<!DOCTYPE html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>NOVA Monitor</title><link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css"><style>*{box-sizing:border-box}body{margin:0;background:#0b1220;color:#e5edf7;font:15px system-ui}header{padding:18px 22px;display:flex;justify-content:space-between;background:#111c2e;border-bottom:1px solid #25344a}h1{font-size:20px;margin:0}.status{color:#67e8a5}.wrap{padding:16px;max-width:1400px;margin:auto}.cards{display:grid;grid-template-columns:repeat(4,minmax(130px,1fr));gap:12px;margin-bottom:14px}.card,.server{background:#142137;border:1px solid #25344a;border-radius:12px;padding:15px}.muted{color:#93a4ba;font-size:12px}.num{font-size:24px;font-weight:700;margin-top:6px}#map{height:55vh;min-height:360px;border-radius:14px;border:1px solid #25344a}.list{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:12px;margin-top:14px}.green{color:#67e8a5}.red{color:#ff7373}@media(max-width:600px){.cards{grid-template-columns:repeat(2,1fr)}#map{height:48vh}}</style></head><body><header><h1>✦ NOVA MONITOR</h1><span class="status" id="status">Connecting…</span></header><div class="wrap"><div class="cards"><div class="card"><div class="muted">ONLINE</div><div class="num" id="online">—</div></div><div class="card"><div class="muted">AVG CPU</div><div class="num" id="cpu">—</div></div><div class="card"><div class="muted">AVG RAM</div><div class="num" id="ram">—</div></div><div class="card"><div class="muted">ALERTS</div><div class="num" id="alerts">—</div></div></div><div id="map"></div><div class="list" id="list"></div></div><script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script><script>const map=L.map('map').setView([25,10],2);L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png',{maxZoom:18,attribution:'© OpenStreetMap'}).addTo(map);let markers=[];function f(v){return Number(v||0).toFixed(1)}async function load(){try{let r=await fetch('/api/servers');if(!r.ok)throw Error();let s=await r.json();markers.forEach(m=>map.removeLayer(m));markers=[];let on=s.filter(x=>x.online);online.textContent=on.length+' / '+s.length;cpu.textContent=s.length?f(s.reduce((a,x)=>a+x.cpu,0)/s.length)+'%':'—';ram.textContent=s.length?f(s.reduce((a,x)=>a+x.ram,0)/s.length)+'%':'—';alerts.textContent=s.filter(x=>!x.online||x.cpu>90||x.ram>90||x.disk>90).length;status.textContent='● LIVE';list.innerHTML='';for(let x of s){let color=x.online?(x.cpu>90||x.ram>90||x.disk>90?'#fbbf24':'#67e8a5'):'#ff7373';let m=L.circleMarker([x.lat,x.lon],{radius:9,color,fillColor:color,fillOpacity:.9}).addTo(map).bindPopup('<b>'+x.name+'</b><br>'+x.country+'<br>Status: '+(x.online?'Online':'Offline')+'<br>CPU '+f(x.cpu)+'% · RAM '+f(x.ram)+'% · Disk '+f(x.disk)+'%<br>RX '+f(x.rx_mbps)+' Mbps · TX '+f(x.tx_mbps)+' Mbps');markers.push(m);let d=document.createElement('div');d.className='server';d.innerHTML='<b>'+x.name+'</b> <span class="'+(x.online?'green':'red')+'">● '+(x.online?'ONLINE':'OFFLINE')+'</span><div class="muted">'+(x.country||'—')+'</div><p>CPU '+f(x.cpu)+'% · RAM '+f(x.ram)+'% · Disk '+f(x.disk)+'%</p><p class="muted">RX '+f(x.rx_mbps)+' Mbps · TX '+f(x.tx_mbps)+' Mbps</p><p class="muted">'+Object.entries(x.services||{}).map(([k,v])=>k+': '+(v?'OK':'DOWN')).join(' · ')+'</p>';list.appendChild(d)}}catch(e){status.textContent='● Connection error'}}load();setInterval(load,15000)</script></body></html>'''
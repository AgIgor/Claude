// Pagina de configuracao servida pela central. Os dados vem de /api/state.
#pragma once
#include <pgmspace.h>

static const char kConfigPage[] PROGMEM = R"HTML(<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Configurar BCM</title>
<style>
body{font-family:sans-serif;margin:0 auto;max-width:560px;padding:16px;background:#f4f5f7;color:#1c1f24}
h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:24px 0 8px}
p{margin:4px 0;color:#59606b}
.card{background:#fff;border-radius:8px;padding:12px;margin-bottom:8px;box-shadow:0 1px 2px #0002}
.row{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.grow{flex:1;min-width:150px}.mac{font-family:monospace;font-size:13px;color:#59606b}
.num{font-size:22px;font-weight:700;width:32px;text-align:center}
.ok{color:#14803c}.off{color:#b3261e}
button,select{font-size:15px;padding:9px 12px;border-radius:6px;border:1px solid #b9bfc9;background:#fff}
button.main{background:#1858c4;border-color:#1858c4;color:#fff}
#msg{min-height:20px;margin:8px 0;color:#b3261e}
</style></head><body>
<h1>Configurar portas</h1>
<p>Fecha sozinha em <span id="left">-</span> s sem alteracoes.</p>
<div id="msg"></div>
<h2>Modulos disponiveis</h2>
<p>O numero e a quantidade de piscadas do LED de cada modulo.</p>
<div id="cands"></div>
<h2>Portas</h2>
<div id="doors"></div>
<p style="margin-top:20px"><button class="main" onclick="send('finish')">Concluir</button></p>
<script>
let state=null;
function api(path){return fetch('/api/'+path,{method:'POST'}).then(async r=>{
  document.getElementById('msg').textContent=r.ok?'':await r.text();refresh();});}
function send(path){api(path);}
function assign(n){const r=document.getElementById('sel'+n).value;
  if(r==='')return;api('assign?n='+n+'&role='+r);}
function esc(s){return String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));}
function render(){
  document.getElementById('left').textContent=state.left;
  const free=state.doors.filter(d=>d.installed&&!d.paired);
  const opts='<option value="">Posicao...</option>'+free.map(d=>`<option value="${d.role}">${esc(d.name)}</option>`).join('');
  const c=document.getElementById('cands');
  const open=document.activeElement&&document.activeElement.tagName==='SELECT';
  if(!open)c.innerHTML=state.cands.length?state.cands.map(m=>`<div class="card row">
    <span class="num">${m.n}</span><span class="grow mac">${esc(m.mac)}</span>
    <select id="sel${m.n}">${opts}</select>
    <button onclick="assign(${m.n})">Definir</button></div>`).join(''):'<div class="card">Nenhum modulo novo. Procurando...</div>';
  document.getElementById('doors').innerHTML=state.doors.filter(d=>d.installed).map(d=>{
    if(!d.paired)return `<div class="card"><b>${esc(d.name)}</b> <span class="mac">nao definida</span></div>`;
    return `<div class="card row"><span class="grow"><b>${esc(d.name)}</b>
      <span class="${d.online?'ok':'off'}">${d.online?'online':'offline'}</span><br>
      <span class="mac">${esc(d.mac)}</span></span>
      <button onclick="send('test?role=${d.role}')">Testar</button>
      <button onclick="send('remove?role=${d.role}')">Remover</button></div>`;}).join('');
}
function refresh(){return fetch('/api/state').then(r=>r.json()).then(j=>{state=j;render();})
  .catch(()=>{document.getElementById('msg').textContent='Sem conexao com a central';});}
refresh();setInterval(refresh,1000);
</script></body></html>)HTML";

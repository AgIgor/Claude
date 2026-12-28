// Gerado por tools/pagina.py. Edite web/index.html.
#pragma once
#include <Arduino.h>
static const char PAGINA[] PROGMEM = R"PAGINA(<!DOCTYPE html>
<html lang="pt-BR">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Módulo Conforto</title>
<style>
:root{color-scheme:light dark;--f:light-dark(#f3f4f6,#14171c);--c:light-dark(#fff,#1e2229);--t:light-dark(#1b1f26,#e7eaf0);--s:light-dark(#5b6472,#98a2b3);--l:light-dark(#d5d9e0,#343a45);--on:light-dark(#b45309,#fbbf24)}
*{box-sizing:border-box}
body{margin:0 auto;padding:16px;max-width:720px;background:var(--f);color:var(--t);font:16px/1.4 system-ui,sans-serif}
h1{font-size:1.3rem;margin:0}h2{font-size:1rem;margin:24px 0 8px}
#msg{color:var(--s);min-height:1.4em}
.g{display:grid;grid-template-columns:repeat(auto-fill,minmax(155px,1fr));gap:8px}
.g div{background:var(--c);border:1px solid var(--l);border-radius:8px;padding:8px 10px;color:var(--s);font-size:.9rem}
.g .on{border-color:var(--on);color:var(--on);font-weight:600}
label{display:flex;justify-content:space-between;align-items:center;gap:12px;padding:10px 0;border-bottom:1px solid var(--l)}
label span:last-child{white-space:nowrap;color:var(--s)}
input[type=number]{width:92px;padding:8px;font:inherit;text-align:right;background:var(--c);color:var(--t);border:1px solid var(--l);border-radius:6px}
input[type=checkbox]{width:24px;height:24px}
</style>
</head>
<body>
<h1>Módulo Conforto</h1>
<div id="msg" role="status">Conectando…</div>
<h2>Relés</h2><div class="g" id="reles"></div>
<h2>Entradas</h2><div class="g" id="entradas"></div>
<h2>Ajustes</h2><div id="ajustes"></div>
<script>
const $=id=>document.getElementById(id);
let avisoAte=0;
function aviso(t,ms=0){$('msg').textContent=t;avisoAte=Date.now()+ms}
function lista(id,itens){
  const g=$(id);
  while(g.children.length<itens.length)g.append(document.createElement('div'));
  itens.forEach(([n,v],i)=>{g.children[i].textContent=n+(v?' • ligado':'');g.children[i].className=v?'on':''});
}
function montar(aj){
  for(const a of aj){
    const l=document.createElement('label'),n=document.createElement('span'),d=document.createElement('span'),i=document.createElement('input');
    n.textContent=a.nome;i.id='a_'+a.k;
    if(a.un){i.type='number';i.min=a.min;i.max=a.max;d.append(i,' '+a.un)}else{i.type='checkbox';d.append(i)}
    i.onchange=()=>salvar(a,i);
    l.append(n,d);$('ajustes').append(l);
  }
}
function valores(aj){for(const a of aj){const i=$('a_'+a.k);if(i===document.activeElement&&a.un)continue;a.un?i.value=a.v:i.checked=!!a.v}}
async function salvar(a,i){
  if(a.un&&i.value===''){i.value=a.v;return}
  const v=a.un?Math.round(+i.value):+i.checked;
  try{
    const r=await fetch('/ajuste',{method:'POST',body:new URLSearchParams({k:a.k,v})});
    if(!r.ok)throw 0;
    const x=(await r.json()).ajustes.find(b=>b.k===a.k);
    a.v=x.v;a.un?i.value=x.v:i.checked=!!x.v;
    aviso(x.v===v?'Salvo':`Salvo como ${x.v} (faixa de ${a.min} a ${a.max})`,3000);
  }catch{aviso('Não foi possível salvar',4000)}
}
async function ler(){
  try{
    const e=await(await fetch('/estado',{signal:AbortSignal.timeout(3000)})).json();
    lista('reles',e.reles);lista('entradas',e.entradas);
    if(!$('ajustes').children.length){montar(e.ajustes);valores(e.ajustes)}
    if(Date.now()>avisoAte)aviso('Conectado');
  }catch{if(Date.now()>avisoAte)aviso('Sem conexão com o módulo')}
  setTimeout(ler,300);
}
ler();
</script>
</body>
</html>
)PAGINA";

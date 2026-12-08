#pragma once
// Página de controle do modo WEB: o celular ou PC conectado na rede do ESP32 escolhe os valores,
// e o ESP32 manda pelo USB como se viessem do carro.
static const char PAGINA[] PROGMEM = R"HTML(<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Simulador do carro</title>
<style>
:root{--bg:#0b0f15;--cx:#141b25;--ln:#243041;--tx:#e8eef6;--dim:#8796aa;--ac:#3d9bff;--vd:#2fe06a;--am:#ffb21f;--vm:#ff4b3e;--az:#3d8bff}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--tx);font:16px system-ui,sans-serif;padding:14px;max-width:760px;margin:auto}
h1{font-size:20px;margin:4px 0 2px}p{color:var(--dim);margin:0 0 12px;font-size:14px}
section{background:var(--cx);border:1px solid var(--ln);border-radius:14px;padding:12px 14px;margin-bottom:12px}
h2{font-size:13px;letter-spacing:2px;text-transform:uppercase;color:var(--dim);margin:0 0 10px;font-weight:600}
.l{display:grid;grid-template-columns:96px 1fr 70px;gap:10px;align-items:center;margin:8px 0}
.l b{text-align:right;font-variant-numeric:tabular-nums}input[type=range]{width:100%;accent-color:var(--ac);height:28px}
.g{display:flex;flex-wrap:wrap;gap:8px}
button{font:inherit;padding:11px 14px;border-radius:11px;border:1px solid var(--ln);background:#1a2330;color:var(--tx);cursor:pointer;min-width:64px}
button.on{color:#06090d;font-weight:600}
button.on.vd{background:var(--vd);border-color:var(--vd)}button.on.am{background:var(--am);border-color:var(--am)}
button.on.vm{background:var(--vm);border-color:var(--vm)}button.on.az{background:var(--az);border-color:var(--az)}
button.on.ac{background:var(--ac);border-color:var(--ac)}
#st{font-size:13px;color:var(--dim)}#st.ok{color:var(--vd)}#st.erro{color:var(--vm)}
</style></head><body>
<h1>Simulador do carro</h1>
<p>O que você mudar aqui sai pelo USB do ESP32 como se fosse o carro. <span id="st">conectando…</span></p>

<section><h2>Situação pronta</h2><div class="g" id="pre">
<button data-p="desl">Motor desligado</button><button data-p="parado">Parado ligado</button>
<button data-p="cidade">Cidade</button><button data-p="estrada">Estrada</button>
<button data-p="corte">Corte de giro</button><button data-p="quente">Superaquecendo</button>
<button data-p="reserva">Reserva</button><button id="auto" class="ac">Passeio automático</button>
</div></section>

<section><h2>Valores</h2>
<div class="l"><span>Velocidade</span><input type="range" id="vel" min="0" max="220"><b id="vel-v"></b></div>
<div class="l"><span>Rotação</span><input type="range" id="rpm" min="0" max="8000" step="50"><b id="rpm-v"></b></div>
<div class="l"><span>Combustível</span><input type="range" id="comb" min="0" max="100"><b id="comb-v"></b></div>
<div class="l"><span>Temp. motor</span><input type="range" id="temp" min="20" max="130"><b id="temp-v"></b></div>
<div class="l"><span>Bateria</span><input type="range" id="tensao" min="100" max="155"><b id="tensao-v"></b></div>
<div class="l"><span>Externa</span><input type="range" id="ext" min="-5" max="45"><b id="ext-v"></b></div>
</section>

<section><h2>Setas</h2><div class="g" id="setas">
<button data-s="e" class="vd">◀ Esquerda</button><button data-s="alerta" class="am">Pisca-alerta</button>
<button data-s="d" class="vd">Direita ▶</button><button data-s="nao">Desligar</button></div></section>

<section><h2>Luzes</h2><div class="g" id="luzes"></div></section>

<section><h2>Distância</h2><div class="g"><button id="zerar">Zerar parcial</button></div>
<p style="margin:10px 0 0">Odômetro <b id="odo">--</b> km · parcial <b id="trip">--</b> km (contam sozinhos com a velocidade)</p></section>

<script>
const LUZES=[['lanterna','Lanterna','vd'],['farol','Farol baixo','vd'],['alto','Farol alto','az'],['neblina','Neblina','vd'],
['freio','Freio de mão','vm'],['oleo','Óleo','vm'],['bateria','Carga','vm'],['motor','Injeção','am'],['abs','ABS','am'],
['cinto','Cinto','vm'],['porta','Porta','vm']];
const UN={vel:v=>v+' km/h',rpm:v=>v,comb:v=>v+'%',temp:v=>v+' °C',tensao:v=>(v/10).toFixed(1)+' V',ext:v=>v+' °C'};
const $=id=>document.getElementById(id);
let E={};
for(const[k,n,c]of LUZES){const b=document.createElement('button');b.textContent=n;b.dataset.k=k;b.className=c;$('luzes').appendChild(b);
 b.onclick=()=>mandar({[k]:E[k]?0:1});}
let fila={},tm=0;
function mandar(o,ja){Object.assign(fila,o);Object.assign(E,o);mostrar();clearTimeout(tm);tm=setTimeout(enviar,ja?0:70);}
function enviar(){const q=new URLSearchParams(fila);fila={};
 fetch('/s?'+q).then(r=>r.json()).then(ok).catch(()=>{$('st').textContent='sem ligação com o ESP32';$('st').className='erro';});}
function ok(e){E=Object.assign(E,e);$('st').textContent='ligado';$('st').className='ok';mostrar(true);}
function mostrar(tudo){
 for(const k in UN){const i=$(k);const v=k==='tensao'?Math.round(E[k]*10):Math.round(E[k]);
  if(tudo&&document.activeElement!==i)i.value=v;$(k+'-v').textContent=UN[k](+i.value);}
 document.querySelectorAll('#luzes button').forEach(b=>b.classList.toggle('on',!!E[b.dataset.k]));
 document.querySelectorAll('#setas button').forEach(b=>b.classList.toggle('on',b.dataset.s===E.seta&&E.seta!=='nao'));
 $('auto').classList.toggle('on',!!E.auto);
 if(E.odo!=null){$('odo').textContent=(+E.odo).toFixed(1);$('trip').textContent=(+E.trip).toFixed(1);}
}
for(const k in UN)$(k).oninput=e=>{const v=+e.target.value;mandar({[k]:k==='tensao'?v/10:v,auto:0});};
document.querySelectorAll('#setas button').forEach(b=>b.onclick=()=>mandar({seta:b.dataset.s},1));
$('auto').onclick=()=>mandar({auto:E.auto?0:1},1);
$('zerar').onclick=()=>mandar({zerar:1},1);
const PRE={desl:{vel:0,rpm:0,tensao:12.4,bateria:1,oleo:1},parado:{vel:0,rpm:850,tensao:14.1,bateria:0,oleo:0},
 cidade:{vel:45,rpm:2100,tensao:14.1,bateria:0,oleo:0},estrada:{vel:110,rpm:2900,tensao:14.1,bateria:0,oleo:0},
 corte:{vel:150,rpm:7200,tensao:14.1},quente:{temp:118,vel:60,rpm:2500},reserva:{comb:6}};
document.querySelectorAll('#pre button[data-p]').forEach(b=>b.onclick=()=>mandar(Object.assign({auto:0},PRE[b.dataset.p]),1));
fetch('/e').then(r=>r.json()).then(ok).catch(()=>{});
setInterval(()=>fetch('/e').then(r=>r.json()).then(e=>{E.odo=e.odo;E.trip=e.trip;if(E.auto){E.vel=e.vel;E.rpm=e.rpm;}mostrar(!!E.auto);}).catch(()=>{}),1500);
</script></body></html>)HTML";

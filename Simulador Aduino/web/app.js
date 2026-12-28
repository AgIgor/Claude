import '@wokwi/elements';
import { EditorView, basicSetup } from 'codemirror';
import { cpp } from '@codemirror/lang-cpp';
import { oneDark } from '@codemirror/theme-one-dark';
import { COMPONENTES } from '../motor/componentes.js';
import { VISUAL, vestir, animar, silenciar, prepararSom } from './visual.js';
import { EXEMPLOS } from './exemplos.js';

const $ = s => document.querySelector(s), NS = 'http://www.w3.org/2000/svg';
const CORES = ['#e01b24', '#3d3846', '#1c71d8', '#2ec27e', '#e5a50a', '#9141ac', '#c64600', '#77767b'];
const AO_VIVO = new Set(['ohms', 'volts', 'pos', 'temp', 'r25', 'beta', 'lux', 'umid', 'cm', 'bounce']);
const FAIXA = { temp: [-20, 100, 0.5], pos: [0, 100, 1], umid: [0, 100, 1], cm: [2, 400, 1], volts: [0, 24, 0.1] };
let doc, nome = '', hist = [], sel = null, liga = null, sonda = false, rodando = false, pausado = false, ocupado = false;
let vista = { x: 60, y: 60, z: 1 }, dom = new Map(), q = null, projetos = [], canais = [], worker;
const mesa = $('#mesa'), svg = $('#fios'), pecas = $('#pecas'), mundo = $('#mundo');
const api = async (u, corpo) => { const r = await fetch('/api/' + u, corpo && { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(corpo) }); const j = await r.json(); if (j.erro) throw new Error(j.erro); return j; };
const el = (t, p = {}, ...f) => { const e = Object.assign(document.createElement(t), p); e.append(...f); return e; };

// ---- documento -------------------------------------------------------------
const editor = new EditorView({ parent: $('#editor'), extensions: [basicSetup, cpp(), oneDark, EditorView.updateListener.of(u => { if (u.docChanged && doc) { doc.codigo = u.state.doc.toString(); guardar(); } })] });
const guardar = () => { try { localStorage.setItem('simArduino', JSON.stringify({ doc, nome })); } catch { /* sem espaço */ } };
const marcar = () => { hist.push(JSON.stringify([doc.comps, doc.fios])); if (hist.length > 80) hist.shift(); };
function carregar(d, n) {
  if (rodando) parar();
  doc = structuredClone(d); doc.libs ??= []; doc.placaPos ??= { x: 0, y: 0 }; nome = n; hist = []; sel = null; liga = null; canais = [];
  $('#placa').value = doc.placa; $('#libs').value = doc.libs.join(', ');
  editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: doc.codigo || '' } });
  origem(); montarPecas().then(ajustar); guardar(); document.title = n ? n + ' – Simulador Arduino' : 'Simulador Arduino';
}
const listar = async () => {
  const s = await api('circuitos').catch(() => []);
  const g = (t, l, p) => l.length ? el('optgroup', { label: t }, ...l.map(x => el('option', { value: p + x, textContent: x }))) : '';
  $('#abrir').replaceChildren(el('option', { value: '', textContent: 'Escolher…' }), el('option', { value: 'novo', textContent: 'Circuito novo' }), g('Meus circuitos', s, 'm:'), g('Exemplos', Object.keys(EXEMPLOS), 'e:'));
};
$('#abrir').onchange = async e => {
  const v = e.target.value; e.target.value = '';
  try {
    if (v === 'novo') carregar({ placa: 'uno', comps: [], fios: [], codigo: 'void setup() {\n  \n}\n\nvoid loop() {\n  \n}\n' }, '');
    else if (v) carregar(v[0] === 'e' ? EXEMPLOS[v.slice(2)] : await api('abrir?nome=' + encodeURIComponent(v.slice(2))), v.slice(2));
  } catch (x) { recado(x.message); }
};
$('#salvar').onclick = () => {
  const i = el('input', { value: nome || 'Meu circuito', maxLength: 60 }), b = el('button', { textContent: 'Salvar', className: 'pri' }), f = el('button', { textContent: 'Cancelar' });
  const ok = async () => { try { nome = i.value.trim(); await api('salvar', { nome, dados: doc }); recado('Salvo na pasta circuitos.'); listar(); guardar(); } catch (x) { recado(x.message); } };
  b.onclick = ok; f.onclick = () => recado(''); i.onkeydown = e => { if (e.key === 'Enter') ok(); e.stopPropagation(); };
  $('#modo').replaceChildren(i, ' ', b, ' ', f); $('#modo').hidden = false; i.select();
};
let tRec; const recado = (t, fixo) => { clearTimeout(tRec); $('#modo').textContent = t; $('#modo').hidden = !t; if (t && !fixo) tRec = setTimeout(() => { $('#modo').hidden = true; }, 3500); };

// ---- bancada ---------------------------------------------------------------
const tudo = () => [{ id: 'placa', tipo: doc.placa, ...doc.placaPos, props: {} }, ...doc.comps];
const props = c => ({ ...COMPONENTES[c.tipo]?.padrao, ...c.props });
async function montarPecas() {
  pecas.replaceChildren(); dom.clear();
  for (const c of tudo()) {
    const v = VISUAL[c.tipo]; if (!v) continue;
    const d = el('div', { className: 'peca ' + c.tipo + (['botao', 'chave', 'pot'].includes(c.tipo) ? ' vivo' : ''), innerHTML: v.html });
    d.dataset.id = c.id; pecas.append(d); dom.set(c.id, d);
    if (c.id !== 'placa') vestir(c.tipo, d, props(c));
  }
  await Promise.all([...dom.values()].map(d => d.firstElementChild.updateComplete));
  for (const c of tudo()) {
    const d = dom.get(c.id), v = VISUAL[c.tipo]; if (!d) continue;
    d._w = d.offsetWidth; d._h = d.offsetHeight;
    d._p = v.wokwi ? Object.fromEntries(d.firstElementChild.pinInfo.map(p => [p.name, [p.x, p.y]])) : { ...v.pinos };
    const def = COMPONENTES[c.tipo];
    if (def) { for (const p of def.pinos) if (!d._p[p]) console.error('pino sem posição', c.tipo, p, Object.keys(d._p)); for (const p of Object.keys(d._p)) if (!def.pinos.includes(p)) delete d._p[p]; }
  }
  posicionar();
}
function posicionar() {
  for (const c of tudo()) { const d = dom.get(c.id); if (d) { d.style.transform = `translate(${c.x}px,${c.y}px) rotate(${(c.rot || 0) * 90}deg)`; d.classList.toggle('sel', sel?.comp === c.id); } }
  desenharFios();
}
function ponto(term) {
  const k = term.indexOf(':'), id = term.slice(0, k), c = tudo().find(x => x.id === id), d = dom.get(id), p = d?._p?.[term.slice(k + 1)];
  if (!p) return null;
  let x = p[0] - d._w / 2, y = p[1] - d._h / 2;
  for (let r = 0; r < (c.rot || 0) % 4; r++) [x, y] = [-y, x];
  return [c.x + d._w / 2 + x, c.y + d._h / 2 + y];
}
const caminho = pts => {
  if (pts.length === 2) { const [[a, b], [c, d]] = pts, f = Math.min(60, 12 + Math.hypot(c - a, d - b) / 5); return `M${a} ${b}C${a} ${b + f} ${c} ${d + f} ${c} ${d}`; }
  return 'M' + pts.map(p => p.join(' ')).join('L');
};
const no = (t, a) => { const e = document.createElementNS(NS, t); for (const k in a) e.setAttribute(k, a[k]); return e; };
function desenharFios() {
  svg.replaceChildren();
  doc.fios.forEach((f, k) => {
    const a = ponto(f.de), b = ponto(f.para); if (!a || !b) return;
    const d = caminho([a, ...(f.pts || []), b]);
    svg.append(no('path', { d, class: 'fioH', 'data-fio': k }), no('path', { d, class: 'fio' + (sel?.fio === k ? ' sel' : ''), stroke: f.cor || CORES[2], 'data-fio': k }));
  });
  if (liga) svg.append(no('path', { class: 'fio', id: 'previa', stroke: liga.cor, d: '', style: 'pointer-events:none' }));
  for (const c of tudo()) for (const p of Object.keys(dom.get(c.id)?._p || {})) {
    const t = c.id + ':' + p, [x, y] = ponto(t);
    svg.append(no('circle', { cx: x, cy: y, r: 4.6, class: 'pino' + (liga?.de === t ? ' ini' : ''), 'data-pino': t }));
  }
}
const vista_ = () => { mundo.style.transform = `translate(${vista.x}px,${vista.y}px) scale(${vista.z})`; mesa.style.backgroundPosition = `${vista.x}px ${vista.y}px`; mesa.style.backgroundSize = `${20 * vista.z}px ${20 * vista.z}px`; };
function ajustar() {
  let a = 1e9, b = 1e9, c = -1e9, d = -1e9;
  for (const x of tudo()) { const e = dom.get(x.id); if (!e) continue; a = Math.min(a, x.x); b = Math.min(b, x.y); c = Math.max(c, x.x + e._w); d = Math.max(d, x.y + e._h); }
  const w = mesa.clientWidth, h = mesa.clientHeight - 40; vista.z = Math.min(1.7, Math.max(0.3, Math.min((w - 60) / (c - a), (h - 60) / (d - b))));
  vista.x = (w - (c - a) * vista.z) / 2 - a * vista.z; vista.y = (h - (d - b) * vista.z) / 2 - b * vista.z; vista_();
}
const noMundo = e => { const r = mesa.getBoundingClientRect(); return [(e.clientX - r.left - vista.x) / vista.z, (e.clientY - r.top - vista.y) / vista.z]; };
function zoom(f, cx, cy) { const z = Math.min(4, Math.max(0.2, vista.z * f)); vista.x = cx - ((cx - vista.x) * z) / vista.z; vista.y = cy - ((cy - vista.y) * z) / vista.z; vista.z = z; vista_(); }
mesa.addEventListener('wheel', e => { if (e.target.closest('#props')) return; e.preventDefault(); const r = mesa.getBoundingClientRect(); zoom(Math.exp(-e.deltaY * 0.0013), e.clientX - r.left, e.clientY - r.top); }, { passive: false });
$('#zoom').onclick = e => { const z = e.target.dataset.z; if (z === '0') ajustar(); else if (z) zoom(z === '+' ? 1.25 : 0.8, mesa.clientWidth / 2, mesa.clientHeight / 2); };

function cancelarLiga() { liga = null; sonda = false; mesa.classList.remove('liga'); recado(''); desenharFios(); }
function clicarPino(t) {
  if (sonda) { if (!canais.includes(t) && canais.length < 4) canais.push(t); cancelarLiga(); enviarOsc(); return; }
  if (rodando) return recado('Pare a simulação para mudar os fios.');
  if (!liga) {
    const p = t.split(':')[1];
    liga = { de: t, pts: [], cor: /^(GND|VSS|COM|-|C)/.test(p) ? CORES[1] : /^(5V|VCC|VDD|V\+|VIN|3\.3V|\+)/.test(p) ? CORES[0] : CORES[2 + (doc.fios.length % 6)] };
    sel = null; mostrarProps(); mesa.classList.add('liga'); recado('Clique no outro pino. Clique no vazio cria uma dobra; Esc cancela.', true); desenharFios(); return;
  }
  if (t !== liga.de) { marcar(); doc.fios.push({ de: liga.de, para: t, cor: liga.cor, ...(liga.pts.length && { pts: liga.pts }) }); guardar(); }
  cancelarLiga();
}
let arr = null;
mesa.addEventListener('pointerdown', e => {
  if (e.target.closest('#props,#zoom,#estado,#modo') || e.button > 1) return;
  mesa.focus({ preventScroll: true });
  const t = e.target.dataset ?? {};
  if (t.pino) return clicarPino(t.pino);
  if (liga) { liga.pts.push(noMundo(e).map(Math.round)); return; }
  if (t.fio !== undefined) { sel = { fio: +t.fio }; posicionar(); mostrarProps(); return; }
  const p = e.target.closest('.peca');
  if (p) {
    const id = p.dataset.id, c = doc.comps.find(x => x.id === id);
    sel = id === 'placa' ? null : { comp: id }; posicionar(); mostrarProps();
    if (rodando) {
      if (c?.tipo === 'botao') { p.firstElementChild.pressed = true; mesa.setPointerCapture(e.pointerId); worker.postMessage({ cmd: 'entrada', id, v: true }); arr = { botao: id }; }
      if (c?.tipo === 'chave') mudarProp(c, 'pos', +props(c).pos ? '0' : '1');
      return;
    }
    const alvo = id === 'placa' ? doc.placaPos : c; mesa.setPointerCapture(e.pointerId);
    arr = { alvo, x: alvo.x, y: alvo.y, m: noMundo(e), novo: true }; return;
  }
  if (sel) { sel = null; posicionar(); mostrarProps(); }
  arr = { pan: [e.clientX - vista.x, e.clientY - vista.y] }; mesa.setPointerCapture(e.pointerId);
});
mesa.addEventListener('pointermove', e => {
  if (arr?.pan) { vista.x = e.clientX - arr.pan[0]; vista.y = e.clientY - arr.pan[1]; vista_(); }
  else if (arr?.alvo) {
    const [x, y] = noMundo(e); if (arr.novo) { if (Math.hypot(x - arr.m[0], y - arr.m[1]) < 3) return; marcar(); arr.novo = false; }
    arr.alvo.x = Math.round((arr.x + x - arr.m[0]) / 5) * 5; arr.alvo.y = Math.round((arr.y + y - arr.m[1]) / 5) * 5; posicionar();
  }
  if (liga) { const a = ponto(liga.de); $('#previa')?.setAttribute('d', 'M' + [a, ...liga.pts, noMundo(e)].map(p => p.join(' ')).join('L')); }
  const t = e.target.dataset?.pino, d = $('#dica'); d.hidden = !t;
  if (t) { dicaPino = t; const r = mesa.getBoundingClientRect(); d.style.left = e.clientX - r.left + 14 + 'px'; d.style.top = e.clientY - r.top - 30 + 'px'; textoDica(); }
});
let dicaPino = '';
function textoDica() {
  const [c, p] = [dicaPino.slice(0, dicaPino.indexOf(':')), dicaPino.slice(dicaPino.indexOf(':') + 1)];
  let v = ''; if (rodando && q) v = `: ${tensao(dicaPino)?.toFixed(2) ?? '–'} V`;
  $('#dica').textContent = (c === 'placa' ? 'Pino ' : c + ' ') + p + v;
}
// O motor devolve a tensão por nó elétrico; aqui acha o nó do terminal seguindo os fios.
let grupos = null;
function tensao(t) {
  if (!grupos) {
    grupos = new Map(); const f = x => { while (grupos.has(x) && grupos.get(x) !== x) x = grupos.get(x); return x; }, u = (a, b) => { a = f(a); b = f(b); if (a !== b) grupos.set(a, b); };
    for (const x of doc.fios) u(x.de, x.para);
    for (const [a, b] of [['GND.2', 'GND.1'], ['GND.3', 'GND.1'], ['IOREF', '5V'], ['A4.2', 'A4'], ['A5.2', 'A5'], ['12.2', '12'], ['13.2', '13'], ['RESET.2', 'RESET'], ['RESET.3', 'RESET']]) u('placa:' + a, 'placa:' + b);
    grupos.f = f;
  }
  if (q.nos[t] !== undefined) return q.nos[t];
  const r = grupos.f(t); for (const k in q.nos) if (grupos.f(k) === r) return q.nos[k];
}
const soltar = () => { if (arr?.botao) { dom.get(arr.botao).firstElementChild.pressed = false; worker.postMessage({ cmd: 'entrada', id: arr.botao, v: false }); } if (arr?.alvo && !arr.novo) guardar(); arr = null; };
mesa.addEventListener('pointerup', soltar); mesa.addEventListener('pointercancel', soltar);
pecas.addEventListener('input', e => { const p = e.target.closest('.peca'), c = p && doc.comps.find(x => x.id === p.dataset.id); if (c?.tipo === 'pot') { mudarProp(c, 'pos', +p.firstElementChild.value, true); } });
for (const [ev, on] of [['button-press', true], ['button-release', false]]) pecas.addEventListener(ev, e => { if (rodando && e.target.closest('.peca')?.dataset.id === 'placa') worker.postMessage({ cmd: 'reset', preso: on }); });
function apagar() {
  if (!sel || rodando) return; marcar();
  if (sel.fio !== undefined) doc.fios.splice(sel.fio, 1);
  else { doc.comps = doc.comps.filter(c => c.id !== sel.comp); doc.fios = doc.fios.filter(f => ![f.de, f.para].some(t => t.startsWith(sel.comp + ':'))); canais = canais.filter(t => !t.startsWith(sel.comp + ':')); }
  sel = null; montarPecas(); mostrarProps(); guardar();
}
const girar = () => { const c = doc.comps.find(x => x.id === sel?.comp); if (c && !rodando) { marcar(); c.rot = ((c.rot || 0) + 1) % 4; posicionar(); guardar(); } };
mesa.addEventListener('keydown', e => {
  if (e.target !== mesa) return;
  if (e.key === 'Escape') { if (liga || sonda) cancelarLiga(); else { sel = null; posicionar(); mostrarProps(); } }
  else if (e.key === 'Delete' || e.key === 'Backspace') apagar(); else if (e.key.toLowerCase() === 'r' && !e.ctrlKey) girar();
  else if (e.ctrlKey && e.key === 'z' && hist.length && !rodando) { [doc.comps, doc.fios] = JSON.parse(hist.pop()); sel = null; montarPecas(); mostrarProps(); guardar(); }
});
function adicionar(tipo) {
  if (rodando) return recado('Pare a simulação para adicionar componentes.');
  marcar(); let n = 1; const b = { botao: 'bt', resistor: 'r', capacitor: 'c' }[tipo] || tipo.replace(/\d+$/, ''); while (doc.comps.some(c => c.id === b + n)) n++;
  const x = (mesa.clientWidth / 2 - vista.x) / vista.z, y = (mesa.clientHeight / 2 - vista.y) / vista.z, d = (doc.comps.length % 6) * 15;
  doc.comps.push({ id: b + n, tipo, x: Math.round(x / 5) * 5 + d, y: Math.round(y / 5) * 5 + d, props: {} });
  sel = { comp: b + n }; montarPecas(); mostrarProps(); guardar();
}
function mudarProp(c, k, v, doElemento) {
  c.props = { ...c.props, [k]: v }; if (!doElemento) vestir(c.tipo, dom.get(c.id), props(c));
  if (rodando) worker.postMessage({ cmd: 'mudar', id: c.id, props: { [k]: v } }); guardar();
  if (doElemento || c.tipo === 'chave') mostrarProps();
}
function mostrarProps() {
  const d = $('#props'); d.hidden = !sel; if (!sel) return; d.replaceChildren();
  if (sel.fio !== undefined) {
    const f = doc.fios[sel.fio]; d.append(el('h4', { textContent: 'Fio' }));
    const l = el('div', { className: 'linha' }); for (const c of CORES) { const b = el('button', { title: 'Mudar cor' }); b.style.cssText = `background:${c};width:22px;height:22px;padding:0`; b.onclick = () => { marcar(); f.cor = c; desenharFios(); guardar(); }; l.append(b); } d.append(l);
  } else {
    const c = doc.comps.find(x => x.id === sel.comp), def = COMPONENTES[c.tipo], p = props(c);
    d.append(el('h4', { textContent: `${def.nome} – ${c.id}` }));
    for (const [k, s] of Object.entries(def.props)) {
      let i; const trava = rodando && !AO_VIVO.has(k);
      if (s.tipo === 'op') { i = el('select', { disabled: trava }, ...Object.entries(s.opcoes).map(([v, t]) => el('option', { value: v, textContent: t }))); i.value = p[k]; i.onchange = () => mudarProp(c, k, i.value); d.append(el('label', {}, s.rotulo, i)); continue; }
      i = el('input', { type: 'number', min: s.min, max: s.max, step: s.passo, value: p[k], disabled: trava });
      const ok = v => { v = Math.min(s.max, Math.max(s.min, +v)); if (Number.isFinite(v)) { mudarProp(c, k, v); if (k === 'n') montarPecas(); } return v; };
      i.onchange = () => { if (i.value !== '') i.value = ok(i.value); }; const lb = el('label', {}, `${s.rotulo}${s.un ? ` (${s.un})` : ''}`, i); d.append(lb);
      const log = k === 'lux', fx = log ? [0, 5, 0.05] : FAIXA[k];
      if (fx) { const r = el('input', { type: 'range', min: fx[0], max: fx[1], step: fx[2], value: log ? Math.log10(p[k]) : p[k] }); r.setAttribute('aria-label', s.rotulo); r.oninput = () => { i.value = ok(log ? Math.round(10 ** r.value) : r.value); }; lb.append(r); }
    }
  }
  if (!rodando) { const l = el('div', { className: 'linha' }); if (sel.comp) { const g = el('button', { textContent: 'Girar (R)' }); g.onclick = girar; l.append(g); } const a = el('button', { textContent: 'Apagar (Del)' }); a.onclick = apagar; l.append(a); d.append(l); }
}
function paleta() {
  const b = $('#busca').value.toLowerCase(), g = {}; for (const [t, d] of Object.entries(COMPONENTES)) if (d.nome.toLowerCase().includes(b)) (g[d.grupo] ??= []).push([t, d]);
  $('#lista').replaceChildren(...Object.entries(g).flatMap(([n, l]) => [el('h3', { textContent: n }), ...l.map(([t, d]) => el('button', { textContent: d.nome, onclick: () => adicionar(t) }))]));
}
$('#busca').oninput = paleta;
$('#placa').onchange = e => {
  if (rodando) { e.target.value = doc.placa; return recado('Pare a simulação para trocar a placa.'); }
  doc.placa = e.target.value;
  montarPecas().then(() => { const n = doc.fios.length; doc.fios = doc.fios.filter(f => ponto(f.de) && ponto(f.para)); if (doc.fios.length < n) recado(`${n - doc.fios.length} fio(s) removido(s): esses pinos não existem nesta placa.`); desenharFios(); guardar(); });
};
$('#libs').onchange = e => { doc.libs = e.target.value.split(',').map(x => x.trim()).filter(Boolean); guardar(); };

// ---- origem do código --------------------------------------------------------
function origem() {
  const p = doc.projeto && projetos.find(x => x.dir === doc.projeto.dir); $('#origem').value = p ? p.dir : ''; $('#envs').replaceChildren();
  $('#editor').hidden = $('#libs').disabled = !!p; $('#projInfo').hidden = !p;
  if (!p) return;
  const s = el('select', {}, ...p.envs.map(e => el('option', { value: e.env, textContent: e.env }))); s.value = doc.projeto.env; s.onchange = () => { doc.projeto.env = s.value; guardar(); };
  $('#envs').append(el('label', {}, 'Ambiente ', s)); $('#projInfo').textContent = `O código é lido direto de ${p.dir}. Edite no VS Code e clique em Compilar e rodar; nada é gravado nessa pasta.`;
}
$('#origem').onchange = e => { const p = projetos.find(x => x.dir === e.target.value); doc.projeto = p ? { dir: p.dir, env: p.envs[0].env } : undefined; origem(); guardar(); };
api('projetos').then(l => { projetos = l; if (l.length) $('#origem').append(el('optgroup', { label: 'Projetos PlatformIO' }, ...l.map(p => el('option', { value: p.dir, textContent: p.nome })))); origem(); }).catch(() => {});

// ---- simulação ---------------------------------------------------------------
const aba = (at, v) => { document.querySelectorAll(`[data-${at}]`).forEach(b => { const x = b.getAttribute('data-' + at); b.classList.toggle('on', x === v); $('#' + x).hidden = x !== v; }); if (v === 'osc') desenharOsc(); };
document.addEventListener('click', e => { const b = e.target.closest('[data-aba],[data-aba2]'); if (b) b.dataset.aba ? aba('aba', b.dataset.aba) : aba('aba2', b.dataset.aba2); });
let termo = '', dec, traços = [], avSig = '';
$('#rodar').onclick = async () => {
  if (rodando) return parar(); if (ocupado) return; prepararSom();
  ocupado = true; const b = $('#rodar'); b.disabled = true; b.textContent = 'Compilando…'; $('#saida').textContent = 'Compilando… (a primeira vez de cada biblioteca demora mais)';
  try {
    const r = await api('compilar', doc.projeto ? { projeto: doc.projeto } : { codigo: doc.codigo, placa: doc.placa, libs: doc.libs });
    $('#saida').textContent = r.log;
    if (!r.ok) { aba('aba', 'saida'); const i = r.log.search(/error:/); if (i > 0) $('#saida').textContent = r.log.slice(r.log.lastIndexOf('\n', i) + 1); recado('A compilação falhou. Veja a aba Compilação.'); return; }
    iniciar(r);
  } catch (x) { $('#saida').textContent = x.message; aba('aba', 'saida'); recado('Não foi possível compilar: ' + x.message); } finally { ocupado = false; b.disabled = false; if (!rodando) b.textContent = 'Compilar e rodar'; }
};
function iniciar(r) {
  termo = ''; $('#term').textContent = ''; dec = new TextDecoder(); traços = []; avSig = ''; q = null; grupos = null; pausado = false; liga = null; mesa.classList.remove('liga'); avisos([]);
  worker = new Worker('dist/worker.js', { type: 'module' });
  worker.onmessage = ({ data }) => { if (data.tipo === 'quadro') quadro(data.q); else if (data.tipo === 'eeprom') { doc.eeprom = data.dados; guardar(); } else if (data.tipo === 'erro') { recado('Erro no simulador: ' + data.msg); parar(); } };
  worker.onerror = e => { recado('Erro no simulador: ' + e.message); parar(); };
  worker.postMessage({ cmd: 'velocidade', v: +$('#vel').value });
  worker.postMessage({ cmd: 'iniciar', hex: r.hex, ramEstatica: r.ram?.usado, placa: doc.placa, eeprom: doc.eeprom, desenho: { comps: doc.comps.map(c => ({ id: c.id, tipo: c.tipo, props: c.props })), fios: doc.fios }, baud: +$('#baud').value, osc: canais });
  estadoRodando(true); $('#stMem').textContent = r.flash ? `Flash ${Math.round((r.flash.usado / r.flash.total) * 100)}%` : ''; mostrarProps();
}
function estadoRodando(v) { rodando = v; mesa.classList.toggle('rodando', v); const b = $('#rodar'); b.textContent = v ? 'Parar' : 'Compilar e rodar'; b.classList.toggle('parar', v); $('#pausar').disabled = $('#reset').disabled = !v; $('#pausar').textContent = 'Pausar'; }
function parar() {
  const w = worker; w?.postMessage({ cmd: 'parar' }); setTimeout(() => w?.terminate(), 300);
  worker = null; estadoRodando(false); silenciar(); $('#stRel').textContent = 'Parado'; for (const i of ['#stVel', '#stI', '#stRam']) $(i).textContent = '';
  montarPecas(); mostrarProps();
}
let txN = 0, rxN = 0, tAnt = 0;
function quadro(n) {
  if (!rodando) return; q = n; const dt = Math.min(0.2, q.t - tAnt > 0 ? q.t - tAnt : 0); tAnt = q.t;
  const pl = dom.get('placa').firstElementChild; pl.ledPower = q.morta !== 'curto'; pl.led13 = q.L > 0.08; pl.ledTX = q.tx !== txN; pl.ledRX = q.rx !== rxN; txN = q.tx; rxN = q.rx;
  for (const id in q.comps) if (q.comps[id]) { const c = doc.comps.find(x => x.id === id); animar(id, c.tipo, dom.get(id), q.comps[id], dt); }
  $('#stRel').textContent = `${q.t.toFixed(2)} s`; $('#stVel').textContent = `${(q.vel * 100).toFixed(q.vel < 0.1 ? 1 : 0)}% do tempo real`; $('#stI').textContent = `5V: ${(q.i5 * 1000).toFixed(0)} mA`; $('#stRam').textContent = q.ramLivre === null ? '' : `RAM livre: ${Math.max(0, q.ramLivre)} B`;
  if (q.serial.length) { termo = (termo + dec.decode(new Uint8Array(q.serial), { stream: true })).slice(-60000); const t = $('#term'), fim = t.scrollHeight - t.scrollTop - t.clientHeight < 30; t.textContent = termo.replace(/\r/g, ''); if (fim) t.scrollTop = t.scrollHeight; }
  const bd = +$('#baud').value, ruim = q.baud && Math.abs(q.baud / bd - 1) > 0.045; $('#avBaud').hidden = !ruim; if (ruim) $('#avBaud').textContent = `A placa transmite a ~${q.baud} baud e o monitor está em ${bd}: vai aparecer lixo, como na vida real.`;
  avisos(q.avisos); for (let k = 0; k < q.osc.length; k += 3) (traços[q.osc[k]] ??= []).push([q.osc[k + 1], q.osc[k + 2]]);
  for (const t of traços) if (t) { let c = 0; while (c < t.length - 1 && (t[c + 1][0] < q.t - 5.2 || t.length - c > 80000)) c++; if (c > 500) t.splice(0, c); }
  desenharOsc(); if (!$('#dica').hidden) textoDica();
}
function avisos(l) {
  const s = l.map(a => a.k + a.msg).join('|'); if (s === avSig && l.length) return; avSig = s; const graves = l.filter(a => a.nivel !== 'info').length;
  $('#nAv').textContent = l.length || ''; $('#nAv').className = graves ? 'tem' : '';
  $('#avisos').replaceChildren(...(l.length ? l.map(a => el('div', { className: 'av ' + a.nivel }, el('b', { textContent: { erro: 'Danifica:', alerta: 'Atenção:', info: 'Nota:' }[a.nivel] }), a.msg)) : [el('p', { textContent: 'Nenhum problema elétrico encontrado. Curto, excesso de corrente e pino solto aparecem aqui.' })]));
}
$('#pausar').onclick = () => { pausado = !pausado; worker.postMessage({ cmd: 'pausar', on: pausado }); $('#pausar').textContent = pausado ? 'Continuar' : 'Pausar'; if (pausado) silenciar(); };
$('#reset').onclick = () => { worker.postMessage({ cmd: 'reset', preso: true }); worker.postMessage({ cmd: 'reset', preso: false }); };
$('#vel').onchange = e => worker?.postMessage({ cmd: 'velocidade', v: +e.target.value });
$('#baud').onchange = e => { doc.baud = +e.target.value; worker?.postMessage({ cmd: 'baud', v: doc.baud }); };
$('#limpar').onclick = () => { termo = ''; $('#term').textContent = ''; };
$('#tx').onkeydown = e => { if (e.key !== 'Enter') return; if (!rodando) return recado('Rode a simulação para enviar.'); worker.postMessage({ cmd: 'serial', bytes: [...new TextEncoder().encode(e.target.value + $('#fim').value)] }); e.target.value = ''; };

// ---- osciloscópio --------------------------------------------------------------
const CC = ['#4be3c1', '#ffcf5c', '#ff8a7a', '#8fb8ff'];
function enviarOsc() { traços = []; worker?.postMessage({ cmd: 'osc', canais }); desenharOsc(); }
$('#addCanal').onclick = () => { if (canais.length >= 4) return recado('O máximo são 4 canais.'); sonda = true; mesa.classList.add('liga'); recado('Clique no pino que quer medir.', true); };
$('#delCanais').onclick = () => { canais = []; enviarOsc(); }; $('#janela').onchange = () => desenharOsc();
const achar = (t, x) => { let a = 0, b = t.length; while (a < b) { const m = (a + b) >> 1; if (t[m][0] <= x) a = m + 1; else b = m; } return a - 1; };
function desenharOsc() {
  if ($('#osc').hidden) return; const cv = $('#tela'), r = devicePixelRatio, W = cv.clientWidth, H = cv.clientHeight; if (!W) return;
  if (cv.width !== Math.round(W * r) || cv.height !== Math.round(H * r)) { cv.width = Math.round(W * r); cv.height = Math.round(H * r); }
  const g = cv.getContext('2d'); g.setTransform(r, 0, 0, r, 0, 0); g.clearRect(0, 0, W, H); g.font = '11px Consolas'; const J = +$('#janela').value;
  g.strokeStyle = '#25312d'; g.beginPath(); for (let k = 1; k < 10; k++) { g.moveTo((k * W) / 10, 0); g.lineTo((k * W) / 10, H); } g.stroke();
  if (!canais.length) { g.fillStyle = '#9fb0a9'; g.fillText('Adicione um canal e clique em um pino da bancada.', 12, 22); $('#medidas').textContent = ''; return; }
  let fim = q?.t ?? J; const a = traços[0];
  if (a && J <= 0.1) for (let k = achar(a, fim - J); k > 0; k--) if (a[k][1] >= 2.5 && a[k - 1][1] < 2.5) { fim = a[k][0] + J * 0.9; break; }
  const ini = fim - J, h = H / canais.length;
  canais.forEach((c, n) => {
    const t = traços[n] || []; let mx = 5.5, mn = -0.5; const i0 = Math.max(0, achar(t, ini)); for (let k = i0; k < t.length && t[k][0] <= fim; k++) { mx = Math.max(mx, t[k][1] * 1.1); mn = Math.min(mn, t[k][1] * 1.1); }
    const Y = v => h * n + h - 5 - ((v - mn) / (mx - mn)) * (h - 20), X = s => ((s - ini) / J) * W;
    g.strokeStyle = '#25312d'; g.beginPath(); g.moveTo(0, Y(0)); g.lineTo(W, Y(0)); g.stroke();
    g.strokeStyle = CC[n]; g.lineWidth = 1.5; g.beginPath(); let u = t[i0]?.[1] ?? 0, m = 0, lo = u, hi = u, px = -1; g.moveTo(0, Y(u));
    for (let k = i0 + 1; k < t.length && t[k][0] <= fim; k++) { const x = X(t[k][0]), v = t[k][1]; if ((x | 0) === px && ++m > 6) { lo = Math.min(lo, v); hi = Math.max(hi, v); u = v; continue; } if (m > 6) { g.lineTo(px, Y(lo)); g.lineTo(px, Y(hi)); } if ((x | 0) !== px) { m = 0; lo = hi = u; } px = x | 0; g.lineTo(x, Y(u)); g.lineTo(x, Y(v)); u = v; }
    g.lineTo(Math.min(W, X(q?.t ?? fim)), Y(u)); g.stroke(); g.lineWidth = 1; g.fillStyle = CC[n]; g.fillText(`${c.replace('placa:', 'pino ')}  ${u.toFixed(2)} V`, 8, h * n + 13);
  });
  const s = []; let alto = 0; if (a) for (let k = Math.max(1, a.length - 4000); k < a.length; k++) if (a[k][1] >= 2.5 && a[k - 1][1] < 2.5) s.push(k);
  if (s.length > 2) { const p = s[0], z = s[s.length - 1], T = a[z][0] - a[p][0]; for (let k = p; k < z; k++) if (a[k][1] >= 2.5) alto += a[k + 1][0] - a[k][0]; const f = (s.length - 1) / T; $('#medidas').textContent = `Canal 1: ${f >= 1000 ? (f / 1000).toFixed(2) + ' kHz' : f.toFixed(1) + ' Hz'}, ${((alto / T) * 100).toFixed(1)}% em HIGH`; } else $('#medidas').textContent = '';
}
new ResizeObserver(desenharOsc).observe($('#tela'));

paleta(); listar(); avisos([]);
let ini; try { ini = JSON.parse(localStorage.getItem('simArduino')); } catch { /* vazio */ }
if (ini?.doc?.comps) carregar(ini.doc, ini.nome); else carregar(EXEMPLOS['Pisca LED'], 'Pisca LED');

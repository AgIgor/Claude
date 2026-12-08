'use strict';
/* global PlotCore */

const $ = (id) => document.getElementById(id);
const MAX_PIXELS = 12e6;
const SETTINGS = ['pen', 'overlap', 'press', 'lift', 'drawFeed', 'travelFeed'];
const CHECKS = ['mirror', 'invert', 'air'];

const state = {
  image: null,   // { img, name, aspect }
  plan: null,    // { groups, w, h, ppm, thinStrokes, coverage, mask }
  job: null,     // resultado de toGcode
  machine: null, // ultimo status da impressora
};

// ---------- preferencias ----------
function loadSettings() {
  try {
    const saved = JSON.parse(localStorage.getItem('pcb-caneta') || '{}');
    for (const id of SETTINGS) if (saved[id] != null) $(id).value = saved[id];
    for (const id of CHECKS) if (saved[id] != null) $(id).checked = saved[id];
  } catch (e) { /* sem armazenamento: usa os padroes */ }
}
function saveSettings() {
  const data = {};
  for (const id of SETTINGS) data[id] = $(id).value;
  for (const id of CHECKS) data[id] = $(id).checked;
  try { localStorage.setItem('pcb-caneta', JSON.stringify(data)); } catch (e) { /* ignora */ }
}
const value = (id) => parseFloat($(id).value);

// ---------- leitura do arquivo ----------
function lengthToMm(text) {
  const m = /^\s*([\d.]+)\s*(mm|cm|in|pt|pc|px)?\s*$/.exec(text || '');
  if (!m) return null;
  const n = parseFloat(m[1]);
  return { mm: n, cm: n * 10, in: n * 25.4, pt: n * 25.4 / 72, pc: n * 25.4 / 6 }[m[2]] ?? n * 25.4 / 96;
}

function svgWidthMm(text) {
  const svg = new DOMParser().parseFromString(text, 'image/svg+xml').documentElement;
  const box = (svg.getAttribute('viewBox') || '').split(/[\s,]+/).map(Number);
  const hasBox = box.length === 4 && box[2] > 0 && box[3] > 0;
  const width = lengthToMm(svg.getAttribute('width'));
  const height = lengthToMm(svg.getAttribute('height'));
  const aspect = width && height ? height / width : hasBox ? box[3] / box[2] : null;
  if (width) return { width, aspect, known: /mm|cm|in|pt|pc/.test(svg.getAttribute('width')) };
  return hasBox ? { width: box[2] * 25.4 / 96, aspect, known: false } : null;
}

function pngWidthMm(bytes, pixels) {
  // chunk pHYs: pixels por metro
  for (let i = 8; i + 8 < bytes.length;) {
    const len = (bytes[i] << 24 | bytes[i + 1] << 16 | bytes[i + 2] << 8 | bytes[i + 3]) >>> 0;
    const type = String.fromCharCode(...bytes.slice(i + 4, i + 8));
    if (type === 'pHYs' && bytes[i + 16] === 1) {
      const perMeter = (bytes[i + 8] << 24 | bytes[i + 9] << 16 | bytes[i + 10] << 8 | bytes[i + 11]) >>> 0;
      if (perMeter > 0) return { width: pixels / perMeter * 1000, known: true };
    }
    if (type === 'IDAT') break;
    i += 12 + len;
  }
  return null;
}

async function openFile(file) {
  const buffer = await file.arrayBuffer();
  const isSvg = /svg/i.test(file.type) || /\.svg$/i.test(file.name);
  const blob = new Blob([buffer], { type: isSvg ? 'image/svg+xml' : file.type });
  const img = new Image();
  img.src = URL.createObjectURL(blob);
  try {
    await img.decode();
  } catch (e) {
    log(`Não consegui abrir ${file.name}`, true);
    return;
  }
  const bytes = new Uint8Array(buffer);
  let size = isSvg ? svgWidthMm(new TextDecoder().decode(bytes)) : null;
  if (!size && /png/i.test(file.type)) size = pngWidthMm(bytes, img.naturalWidth);
  if (!size) size = { width: img.naturalWidth * 25.4 / 96, known: false };

  const aspect = size.aspect || img.naturalHeight / img.naturalWidth || 1;
  state.image = { img, name: file.name.replace(/\.[^.]+$/, ''), aspect, sizeKnown: size.known };
  $('width').value = size.width.toFixed(2);
  $('height').value = (size.width * aspect).toFixed(2);
  $('drop-text').textContent = file.name;
  schedulePlan();
}

// ---------- calculo ----------
let planTimer = null;
function schedulePlan() {
  clearTimeout(planTimer);
  planTimer = setTimeout(makePlan, 250);
}

function makePlan() {
  const image = state.image;
  if (!image) return;
  const widthMm = value('width');
  if (!(widthMm > 0)) return;
  $('height').value = (widthMm * image.aspect).toFixed(2);
  showSummary('<p>Calculando...</p>');
  setTimeout(() => {
    try {
      const heightMm = widthMm * image.aspect;
      const ppm = Math.min(20, Math.sqrt(MAX_PIXELS / (widthMm * heightMm)));
      const w = Math.max(1, Math.round(widthMm * ppm)), h = Math.max(1, Math.round(heightMm * ppm));
      const canvas = document.createElement('canvas');
      canvas.width = w;
      canvas.height = h;
      const ctx = canvas.getContext('2d', { willReadFrequently: true });
      ctx.drawImage(image.img, 0, 0, w, h);
      const rgba = ctx.getImageData(0, 0, w, h).data;
      const mask = PlotCore.buildMask(rgba, w, h, { invert: $('invert').checked });
      const opts = { ppm, pen: value('pen'), overlap: value('overlap') / 100 };
      const plan = PlotCore.planStrokes(mask, w, h, opts);
      const order = PlotCore.orderStrokes(plan.strokes, plan.dist, w, h, opts);
      let copper = 0;
      for (let i = 0; i < mask.length; i++) copper += mask[i];
      state.plan = { groups: order.groups, w, h, ppm, mask, thinStrokes: plan.thinStrokes,
        coverage: plan.coverage, copperShare: copper / mask.length };
      makeJob();
    } catch (e) {
      state.plan = state.job = null;
      showSummary(`<p class="err">${e.message}</p>`);
      drawPreview();
      updateControls();
    }
  }, 20);
}

function makeJob() {
  const plan = state.plan;
  if (!plan) return;
  const air = $('air').checked ? 5 : 0;
  state.job = PlotCore.toGcode(plan.groups, plan.w, plan.h, {
    ppm: plan.ppm,
    mirror: $('mirror').checked,
    penDown: -value('press') + air,
    penUp: value('lift') + air,
    drawFeed: value('drawFeed'),
    travelFeed: value('travelFeed'),
    zFeed: 600,
    name: state.image.name,
  });
  const j = state.job;
  const notes = [];
  if (!state.image.sizeKnown) notes.push('<p class="warn">O arquivo não informa o tamanho real: confira a largura.</p>');
  if (plan.thinStrokes) {
    notes.push(`<p class="warn">${plan.thinStrokes} trecho(s) mais finos que a ponta: desenhados pelo meio, a tinta passa um pouco da borda.</p>`);
  }
  if (plan.copperShare > 0.6) notes.push('<p class="warn">Mais da metade da imagem virou cobre. Se estiver errado, marque "Inverter cores".</p>');
  showSummary(`
    <p><b>${j.bounds.xmax.toFixed(1)} × ${j.bounds.ymax.toFixed(1)} mm</b> a partir do zero ·
      ${j.lifts} subidas da caneta · ${(j.drawn / 1000).toFixed(2)} m desenhando ·
      cerca de ${Math.ceil(j.minutes)} min</p>
    <p>Cobre coberto pela tinta: ${(plan.coverage * 100).toFixed(1)}%</p>
    ${notes.join('')}`);
  drawPreview();
  updateControls();
}

function showSummary(html) { $('summary').innerHTML = html; }

// ---------- previa ----------
function drawPreview() {
  const canvas = $('preview');
  const ctx = canvas.getContext('2d');
  const plan = state.plan;
  if (!plan) {
    canvas.width = 800;
    canvas.height = 500;
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    return;
  }
  const scale = Math.min(1200 / plan.w, 900 / plan.h);
  canvas.width = Math.round(plan.w * scale);
  canvas.height = Math.round(plan.h * scale);
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, canvas.width, canvas.height);

  ctx.save();
  if ($('mirror').checked) {
    ctx.translate(canvas.width, 0);
    ctx.scale(-1, 1);
  }
  const copper = document.createElement('canvas');
  copper.width = plan.w;
  copper.height = plan.h;
  const cctx = copper.getContext('2d');
  const img = cctx.createImageData(plan.w, plan.h);
  for (let i = 0; i < plan.mask.length; i++) {
    if (!plan.mask[i]) continue;
    img.data.set([208, 138, 74, 110], i * 4);
  }
  cctx.putImageData(img, 0, 0);
  ctx.drawImage(copper, 0, 0, canvas.width, canvas.height);

  const px = (p) => [(p[0] + 0.5) * scale, (p[1] + 0.5) * scale];
  ctx.lineCap = ctx.lineJoin = 'round';
  ctx.strokeStyle = 'rgba(31, 79, 216, 0.55)';
  ctx.lineWidth = Math.max(1, value('pen') * plan.ppm * scale);
  for (const group of plan.groups) {
    ctx.beginPath();
    group.forEach((p, i) => (i ? ctx.lineTo(...px(p)) : ctx.moveTo(...px(p))));
    ctx.stroke();
  }
  ctx.strokeStyle = 'rgba(224, 70, 74, 0.7)';
  ctx.lineWidth = 1;
  ctx.setLineDash([4, 4]);
  ctx.beginPath();
  let prev = [-0.5, plan.h - 0.5];
  for (const group of plan.groups) {
    ctx.moveTo(...px(prev));
    ctx.lineTo(...px(group[0]));
    prev = group[group.length - 1];
  }
  ctx.stroke();
  ctx.restore();

  ctx.fillStyle = '#16a34a';
  ctx.beginPath();
  ctx.arc(4, canvas.height - 4, 5, 0, Math.PI * 2);
  ctx.fill();
}

// ---------- impressora ----------
async function api(path, options = {}) {
  const response = await fetch('/api' + path, options);
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data?.error?.message || `erro ${response.status}`);
  return data.result;
}
const gcode = (script) => api('/printer/gcode/script?script=' + encodeURIComponent(script), { method: 'POST' });

function log(message, error = false) {
  const line = document.createElement('div');
  line.textContent = `${new Date().toLocaleTimeString()} ${message}`;
  if (error) line.className = 'err';
  $('log').prepend(line);
  while ($('log').children.length > 30) $('log').lastChild.remove();
}

async function action(label, fn, { quiet = false } = {}) {
  try {
    if (!quiet) log(label);
    await fn();
  } catch (e) {
    log(`${label}: ${e.message.replace(/^Error evaluating '[^']+': gcode\.CommandError: /, '')}`, true);
  }
  poll();
}

const STATUS_QUERY = '/printer/objects/query?webhooks=state,state_message&print_stats=state' +
  '&toolhead=homed_axes&gcode_move=position,gcode_position&virtual_sdcard=progress&' +
  encodeURIComponent('gcode_macro _CNC_STATE') + '=active,xy_valid,z_valid';

let lastConsole = Date.now() / 1000;
async function poll() {
  try {
    const result = await api(STATUS_QUERY);
    state.machine = result.status;
    const store = await api('/server/gcode_store?count=20');
    for (const item of store.gcode_store) {
      if (item.time <= lastConsole) continue;
      lastConsole = item.time;
      if (item.type === 'response' && item.message.startsWith('!!')) {
        log(item.message.replace(/^!! (Error evaluating '[^']+': gcode\.CommandError: )?/, ''), true);
      }
    }
  } catch (e) {
    state.machine = null;
  }
  updateControls();
}

function machineFacts() {
  const s = state.machine;
  if (!s || s.webhooks.state !== 'ready') return null;
  const cnc = s['gcode_macro _CNC_STATE'] || {};
  const pos = s.gcode_move.position, work = s.gcode_move.gcode_position;
  const job = s.print_stats.state;
  return {
    pen: !!cnc.active,
    homed: s.toolhead.homed_axes === 'xyz',
    zeroXY: !!cnc.xy_valid && (Math.abs(pos[0] - work[0]) > 1e-4 || Math.abs(pos[1] - work[1]) > 1e-4),
    zeroZ: !!cnc.z_valid && Math.abs(pos[2] - work[2]) > 1e-4,
    busy: job === 'printing' || job === 'paused',
    printing: job === 'printing',
    paused: job === 'paused',
    progress: s.virtual_sdcard.progress,
    work,
  };
}

function updateControls() {
  const f = machineFacts();
  const status = $('status');
  if (!f) {
    const s = state.machine;
    const detail = s ? (s.webhooks.state_message || s.webhooks.state).split('\n')[0] : '';
    status.textContent = s ? `Klipper parado: ${detail}` : 'impressora inacessível ou reiniciando';
    status.title = s ? s.webhooks.state_message : '';
    status.className = 'status off';
  } else {
    const parts = [f.pen ? 'Modo caneta' : 'Modo impressora', f.homed ? 'home ok' : 'sem home'];
    if (f.printing) parts.push(`desenhando ${Math.round(f.progress * 100)}%`);
    if (f.paused) parts.push('pausado');
    status.textContent = parts.join(' · ');
    status.className = 'status' + (f.pen ? ' pen' : '');
    $('position').textContent = f.pen && f.homed
      ? `Posição em relação ao zero: X ${f.work[0].toFixed(2)}  Y ${f.work[1].toFixed(2)}  Z ${f.work[2].toFixed(2)}`
      : '';
  }

  const ok = !!f;
  const checks = [
    ['Modo caneta ativo', ok && f.pen],
    ['Home feito', ok && f.homed],
    ['Zero XY no canto da placa', ok && f.zeroXY],
    ['Zero Z com a ponta encostando', ok && f.zeroZ],
    ['Desenho calculado', !!state.job],
    ['Máquina parada', ok && !f.busy],
  ];
  $('checklist').innerHTML = checks.map(([text, done]) => `<li class="${done ? 'ok' : ''}">${text}</li>`).join('');

  const idle = ok && !f.busy;
  $('btn-pen-mode').disabled = !idle || f.pen;
  $('btn-print-mode').disabled = !idle || !f.pen;
  $('btn-home').disabled = !idle;
  for (const b of document.querySelectorAll('[data-jog]')) b.disabled = !idle || !f.homed;
  $('btn-zero-xy').disabled = $('btn-zero-z').disabled = !idle || !f.pen || !f.homed;
  $('btn-goto-zero').disabled = !idle || !f.zeroXY || !f.zeroZ;
  $('btn-send').disabled = !checks.every(([, done]) => done);
  $('btn-download').disabled = !state.job;
  $('btn-pause').disabled = !(ok && f.printing);
  $('btn-resume').disabled = !(ok && f.paused);
  $('btn-cancel').disabled = !(ok && f.busy);
}

function jobName() {
  const base = (state.image?.name || 'pcb').normalize('NFD').replace(/[^\w-]+/g, '_').slice(0, 40);
  return `caneta_${base}${$('air').checked ? '_ensaio' : ''}.gcode`;
}

async function sendJob() {
  const name = jobName();
  const form = new FormData();
  form.append('root', 'gcodes');
  form.append('file', new Blob([state.job.text], { type: 'text/plain' }), name);
  const response = await fetch('/api/server/files/upload', { method: 'POST', body: form });
  if (!response.ok) throw new Error(`envio falhou (${response.status})`);
  await api('/printer/print/start?filename=' + encodeURIComponent(name), { method: 'POST' });
  log(`${name} enviado e iniciado`);
}

function download() {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([state.job.text], { type: 'text/plain' }));
  link.download = jobName();
  link.click();
}

// ---------- ligacoes ----------
function bind() {
  const drop = $('drop');
  $('file').addEventListener('change', (e) => e.target.files[0] && openFile(e.target.files[0]));
  drop.addEventListener('dragover', (e) => { e.preventDefault(); drop.classList.add('over'); });
  drop.addEventListener('dragleave', () => drop.classList.remove('over'));
  drop.addEventListener('drop', (e) => {
    e.preventDefault();
    drop.classList.remove('over');
    if (e.dataTransfer.files[0]) openFile(e.dataTransfer.files[0]);
  });

  for (const id of ['width', 'invert', 'pen', 'overlap']) {
    $(id).addEventListener('input', () => { saveSettings(); schedulePlan(); });
  }
  for (const id of ['mirror', 'press', 'lift', 'drawFeed', 'travelFeed', 'air']) {
    $(id).addEventListener('input', () => { saveSettings(); makeJob(); });
  }

  $('btn-pen-mode').onclick = () => action('Modo caneta', () => gcode('CNC_MODE'));
  $('btn-print-mode').onclick = () => {
    log('Voltando a impressora. Tire a caneta antes de imprimir e faça o home de novo.');
    action('Modo impressora', () => gcode('PRINT_MODE').catch(() => {}), { quiet: true });
  };
  $('btn-home').onclick = () => action('Home', () => gcode('G28'));
  for (const b of document.querySelectorAll('[data-jog]')) {
    b.onclick = () => {
      const step = parseFloat(document.querySelector('input[name=step]:checked').value);
      const axis = b.dataset.jog;
      const feed = axis === 'Z' ? 600 : 3000;
      action(`Mover ${axis}`, () => gcode(`G91\nG1 ${axis}${step * b.dataset.dir} F${feed}\nG90`), { quiet: true });
    };
  }
  $('btn-zero-xy').onclick = () => action('Zero XY', () => gcode('CNC_ZERO_XY'));
  $('btn-zero-z').onclick = () => action('Zero Z', () => gcode('CNC_ZERO_Z'));
  $('btn-goto-zero').onclick = () => action('Ir ao zero', () => gcode('G90\nG1 Z5 F600\nG1 X0 Y0 F3000'));
  $('btn-send').onclick = () => action('Enviar', sendJob);
  $('btn-download').onclick = download;
  $('btn-pause').onclick = () => action('Pausar', () => api('/printer/print/pause', { method: 'POST' }));
  $('btn-resume').onclick = () => action('Retomar', () => api('/printer/print/resume', { method: 'POST' }));
  $('btn-cancel').onclick = () => action('Cancelar', () => api('/printer/print/cancel', { method: 'POST' }));
}

loadSettings();
bind();
drawPreview();
updateControls();
poll();
setInterval(poll, 1500);

// Aparência de cada componente e posição dos pinos. Os prontos vêm de @wokwi/elements (MIT).
const W = (tag, attrs = '') => ({ html: `<wokwi-${tag} ${attrs}></wokwi-${tag}>`, wokwi: true });
const S = (w, h, corpo, pinos) => ({ html: `<svg width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${corpo}</svg>`, w, h, pinos });
const perna = 'stroke="#8b8f94" stroke-width="2.4" fill="none"';
const txt = (x, y, t, c = '#fff', s = 9, a = 'middle') => `<text x="${x}" y="${y}" fill="${c}" font-size="${s}" font-family="Consolas,monospace" text-anchor="${a}">${t}</text>`;
const to92 = (nomes, rot) => S(60, 62, `<path d="M20 34v24M30 34v24M40 34v24" ${perna}/><path d="M10 36V16a20 14 0 0 1 40 0v20z" fill="#23262a"/>${txt(30, 24, `<tspan class="rot">${rot}</tspan>`, '#c9ced4', 8)}${nomes.map((n, k) => txt(20 + k * 10, 45, n, '#4a5058', 7)).join('')}`, Object.fromEntries(nomes.map((n, k) => [n, [20 + k * 10, 58]])));
export const VISUAL = {
  led: W('led'), rgb: W('rgb-led'), resistor: W('resistor'), botao: W('pushbutton'), chave: W('slide-switch'), pot: W('potentiometer', 'min="0" max="100" step="1"'),
  buzzer: W('buzzer'), servo: W('servo', 'angle="90"'), dht22: W('dht22'), hcsr04: W('hc-sr04'), oled: W('ssd1306'), lcd1602: W('lcd1602', 'pins="i2c"'), lcd2004: W('lcd2004', 'pins="i2c"'),
  uno: W('arduino-uno'), nano: W('arduino-nano'), nano_old: W('arduino-nano'),
  capacitor: S(44, 62, `<path d="M16 38v20M28 38v20" ${perna}/><rect x="8" y="4" width="28" height="38" rx="5" fill="#27435f"/><rect x="28" y="4" width="8" height="38" fill="#c5d0da"/>${txt(18, 26, '<tspan class="rot"></tspan>', '#fff', 7)}`, { 1: [16, 58], 2: [28, 58] }),
  diodo: S(80, 18, `<path d="M4 9h72" ${perna}/><rect x="24" y="2" width="32" height="14" rx="2" fill="#23262a"/><rect x="47" y="2" width="5" height="14" fill="#d5d9dd"/>`, { A: [4, 9], K: [76, 9] }),
  ntc: S(44, 60, `<path d="M16 28v28M28 28v28" ${perna}/><circle cx="22" cy="19" r="15" fill="#2f6f57"/>${txt(22, 22, 'NTC', '#fff', 9)}`, { 1: [16, 56], 2: [28, 56] }),
  ldr: S(44, 60, `<path d="M16 28v28M28 28v28" ${perna}/><circle cx="22" cy="19" r="15" fill="#e8ddc4" stroke="#b8a77f"/><path d="M12 13h20v4H12v4h20v4H12" fill="none" stroke="#b5482f" stroke-width="1.8"/>`, { 1: [16, 56], 2: [28, 56] }),
  ds18b20: to92(['GND', 'DQ', 'VDD'], '18B20'), npn: to92(['C', 'B', 'E'], 'BC337'),
  mosfet: S(60, 86, `<path d="M18 56v26M30 56v26M42 56v26" ${perna}/><rect x="10" y="2" width="40" height="20" fill="#aab0b7"/><circle cx="30" cy="12" r="5" fill="#eef1f4"/><rect x="8" y="20" width="44" height="38" rx="2" fill="#23262a"/>${txt(30, 38, '<tspan class="rot"></tspan>', '#c9ced4', 8)}${['G', 'D', 'S'].map((n, k) => txt(18 + k * 12, 53, n, '#8f979f', 8)).join('')}`, { G: [18, 82], D: [30, 82], S: [42, 82] }),
  fonte: S(130, 74, `<rect x="2" y="2" width="126" height="56" rx="6" fill="#39424c"/><rect x="12" y="10" width="106" height="28" rx="3" fill="#10161b"/>${txt(20, 30, '<tspan class="rot"></tspan>', '#7ff0b2', 15, 'start')}${txt(112, 30, '<tspan class="amp"></tspan>', '#ffcf70', 11, 'end')}<circle cx="40" cy="58" r="8" fill="#c8372d"/><circle cx="90" cy="58" r="8" fill="#15181b"/>${txt(40, 50, '+')}${txt(90, 50, '−')}`, { '+': [40, 58], '-': [90, 58] }),
  motor: S(104, 118, `<path d="M42 96v16M62 96v16" ${perna}/><rect x="4" y="2" width="96" height="96" rx="9" fill="#2a2f35"/><circle cx="52" cy="50" r="43" fill="#14171a"/><g class="helice" style="transform-origin:52px 50px">${[0, 51.4, 102.8, 154.2, 205.7, 257, 308.5].map(a => `<path d="M52 50C60 30 74 24 82 26C88 40 76 52 52 50" transform="rotate(${a} 52 50)" fill="#7d8894"/>`).join('')}<circle cx="52" cy="50" r="13" fill="#5a646e"/></g>${txt(34, 111, '+', '#c8372d', 12)}${txt(72, 111, '−', '#15181b', 12)}`, { '+': [42, 112], '-': [62, 112] }),
  rele: S(150, 92, `<rect x="2" y="2" width="146" height="88" rx="4" fill="#1d5c8a"/><rect x="38" y="14" width="66" height="62" rx="3" fill="#2f86c4"/>${txt(71, 42, 'RELÉ 5V')}${txt(71, 58, '<tspan class="rot"></tspan>', '#cfe6f7', 8)}<circle class="led" cx="28" cy="80" r="4" fill="#3b1512"/>${['VCC', 'GND', 'IN'].map((n, k) => txt(14, 18 + k * 24, n, '#fff', 7, 'start')).join('')}${['NO', 'COM', 'NC'].map((n, k) => txt(136, 18 + k * 24, n, '#fff', 7, 'end')).join('')}`, { VCC: [6, 16], GND: [6, 40], IN: [6, 64], NO: [144, 16], COM: [144, 40], NC: [144, 64] }),
  ws2812: S(240, 44, '', { VDD: [6, 10], DIN: [6, 22], VSS: [6, 34] }),
};
const ohm = v => (v >= 1e6 ? v / 1e6 + 'M' : v >= 1e3 ? v / 1e3 + 'k' : v) + 'Ω';
const fita = n => { const w = 24 + n * 26; return `<svg width="${w}" height="44" viewBox="0 0 ${w} 44"><rect width="${w}" height="44" rx="3" fill="#f3f1ea" stroke="#c9c5b8"/>${Array.from({ length: n }, (_, k) => `<rect x="${20 + k * 26}" y="12" width="20" height="20" rx="2" fill="#fff" stroke="#bbb"/><circle class="px" cx="${30 + k * 26}" cy="22" r="8" fill="#ddd"/>`).join('')}${txt(9, 41, 'GND', '#555', 6, 'start')}${txt(9, 8, '5V', '#555', 6, 'start')}</svg>`; };

// Aplica propriedades ao desenho (parado ou rodando).
export function vestir(tipo, dom, p) {
  const el = dom.firstElementChild, rot = dom.querySelector('.rot');
  if (tipo === 'led') { el.color = p.cor; el.label = ''; }
  else if (tipo === 'resistor') { el.value = String(p.ohms); dom.title = ohm(p.ohms); }
  else if (tipo === 'botao') el.color = p.cor; else if (tipo === 'chave') el.value = +p.pos; else if (tipo === 'pot') el.value = +p.pos;
  else if (tipo === 'ws2812') dom.innerHTML = fita(Math.round(p.n));
  else if (tipo === 'capacitor') rot.textContent = p.uF + 'µ'; else if (tipo === 'mosfet' || tipo === 'npn') rot.textContent = p.modelo;
  else if (tipo === 'fonte') rot.textContent = (+p.volts).toFixed(1) + 'V'; else if (tipo === 'rele') rot.textContent = 'ativo ' + p.ativo;
}
let audio, notas = new Map();
export function silenciar() { for (const n of notas.values()) n.o.stop(); notas.clear(); }
export function prepararSom() { audio ??= new AudioContext(); audio.resume(); }
function som(id, hz) {
  let n = notas.get(id);
  if (!hz || hz > 18000) { if (n) { n.o.stop(); notas.delete(id); } return; }
  if (!n) { const o = audio.createOscillator(), g = audio.createGain(); o.type = 'square'; g.gain.value = 0.04; o.connect(g).connect(audio.destination); o.start(); notas.set(id, n = { o }); }
  n.o.frequency.setTargetAtTime(hz, audio.currentTime, 0.004);
}
let fonteLcd = null;
export function animar(id, tipo, dom, q, dt) {
  const el = dom.firstElementChild;
  if (tipo === 'led') { el.value = q.b > 0.02; el.brightness = q.b; }
  else if (tipo === 'rgb') { el.ledRed = q.r; el.ledGreen = q.g; el.ledBlue = q.b; }
  else if (tipo === 'servo') el.angle = q.ang;
  else if (tipo === 'buzzer') { el.hasSignal = q.hz > 0; som(id, q.hz); }
  else if (tipo === 'motor') { dom._a = ((dom._a || 0) + q.rot * 1400 * dt) % 360; dom.querySelector('.helice').style.transform = `rotate(${dom._a}deg)`; }
  else if (tipo === 'rele') dom.querySelector('.led').setAttribute('fill', q.on ? '#ff4a3d' : '#3b1512');
  else if (tipo === 'fonte') dom.querySelector('.amp').textContent = Math.abs(q.i) >= 1 ? q.i.toFixed(2) + 'A' : (q.i * 1000).toFixed(0) + 'mA';
  else if (tipo === 'ws2812') dom.querySelectorAll('.px').forEach((c, k) => { const [g, r, b] = q.cores.slice(k * 3, k * 3 + 3), f = v => Math.round(255 * ((v || 0) / 255) ** 0.45); c.setAttribute('fill', r || g || b ? `rgb(${f(r)},${f(g)},${f(b)})` : '#ddd'); });
  else if (tipo.startsWith('lcd')) {
    fonteLcd ??= el.font.slice();
    const f = fonteLcd.slice(); f.set(q.cg, 0); f.set(q.cg, 64);
    el.font = f; el.backlight = q.luz; el.characters = q.on ? q.ch : new Uint8Array(q.ch.length).fill(32);
    el.cursor = q.on && q.cursor; el.blink = q.on && q.pisca; el.cursorX = q.cx; el.cursorY = q.cy;
  } else if (tipo === 'oled') {
    const im = el.imageData, d = im.data, br = 90 + q.contr * 0.65;
    for (let y = 0; y < 64; y++) for (let x = 0; x < 128; x++) {
      const c = q.seg ? x : 127 - x, l = ((q.com ? y : 63 - y) + q.linha) & 63;
      const on = q.on && (q.tudo || (((q.ram[(l >> 3) * 128 + c] >> (l & 7)) & 1) === 1) !== q.inv), k = (y * 128 + x) * 4;
      d[k] = on ? br * 0.75 : 0; d[k + 1] = on ? br * 0.95 : 0; d[k + 2] = on ? br : 0; d[k + 3] = 255;
    }
    el.redraw();
  }
}

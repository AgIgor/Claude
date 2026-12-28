// Modelos elétricos e lógicos dos componentes. Sem DOM: roda no worker e no Node.
import { ABERTO, mosfetN, npn } from './circuito.js';

const num = (rotulo, padrao, min, max, passo = 'any', un = '') => ({ rotulo, tipo: 'num', padrao, min, max, passo, un });
const op = (rotulo, padrao, opcoes) => ({ rotulo, tipo: 'op', padrao, opcoes });
const VF = { red: 1.8, orange: 1.95, yellow: 2.0, green: 2.1, blue: 3.0, white: 3.0 };
const lim = (x, a, b) => Math.min(b, Math.max(a, x));
const MOS = { IRLZ44N: { vth: 1.8, k: 12, ron: 0.025 }, IRFZ44N: { vth: 3.5, k: 2, ron: 0.02 }, '2N7000': { vth: 2.1, k: 0.17, ron: 2 } };
const NPN = { BC337: 250, '2N2222': 180, TIP31: 40 };

const led = (ctx, a, c, cor) => ctx.diodo(a, c, VF[cor] ?? 2, 12);
const vigiarLed = (ctx, d, nome = '') => () => {
  const i = d.pico; d.pico = d.ic;
  if (i > 0.03) ctx.aviso('i' + nome, 'erro', `${(i * 1000).toFixed(0)} mA no LED ${nome}: queima (máximo 20–30 mA). Falta resistor em série?`);
};
const brilho = (d, dt) => (dt > 0 ? Math.min(1, Math.max(0, d.q / dt / 0.015) ** 0.45) : 0);
const energia = (ctx, vcc, gnd, min) => () => ctx.no(vcc).v - ctx.no(gnd).v >= min && !ctx.no(gnd).flutua;
const crc8 = b => { let c = 0; for (let x of b) for (let k = 0; k < 8; k++) { const m = (c ^ x) & 1; c >>= 1; if (m) c ^= 0x8c; x >>= 1; } return c; };
const resistivo = calcular => (ctx, p) => {
  const r = ctx.r(ctx.no('1'), ctx.no('2'), calcular(p));
  return { mudar(n) { Object.assign(p, n); ctx.definir(r, 1 / Math.max(calcular(p), 1e-3)); }, quadro: () => ({ ohms: calcular(p) }) };
};

export const COMPONENTES = {
  led: {
    nome: 'LED', grupo: 'Saídas', pinos: ['A', 'C'],
    props: { cor: op('Cor', 'red', { red: 'Vermelho', green: 'Verde', yellow: 'Amarelo', blue: 'Azul', white: 'Branco', orange: 'Laranja' }) },
    criar(ctx, p) { const d = led(ctx, ctx.no('A'), ctx.no('C'), p.cor); return { quadro: dt => ({ b: brilho(d, dt) }), verificar: vigiarLed(ctx, d) }; },
  },
  rgb: {
    nome: 'LED RGB (cátodo comum)', grupo: 'Saídas', pinos: ['R', 'COM', 'G', 'B'], props: {},
    criar(ctx) {
      const d = [['R', 'red'], ['G', 'green'], ['B', 'blue']].map(([n, c]) => [n, led(ctx, ctx.no(n), ctx.no('COM'), c)]);
      const v = d.map(([n, x]) => vigiarLed(ctx, x, n));
      return { quadro: dt => ({ r: brilho(d[0][1], dt), g: brilho(d[1][1], dt), b: brilho(d[2][1], dt) }), verificar: () => v.forEach(f => f()) };
    },
  },
  resistor: { nome: 'Resistor', grupo: 'Passivos', pinos: ['1', '2'], props: { ohms: num('Resistência', 220, 0.1, 1e8, 'any', 'Ω') }, criar: resistivo(p => p.ohms) },
  capacitor: {
    nome: 'Capacitor', grupo: 'Passivos', pinos: ['1', '2'], props: { uF: num('Capacitância', 10, 0.0001, 1e5, 'any', 'µF') },
    criar(ctx, p) { ctx.cap(ctx.no('1'), ctx.no('2'), p.uF * 1e-6); },
  },
  diodo: { nome: 'Diodo 1N4007', grupo: 'Passivos', pinos: ['A', 'K'], props: {}, criar(ctx) { ctx.diodo(ctx.no('A'), ctx.no('K'), 0.7, 0.1); } },
  mosfet: {
    nome: 'MOSFET N', grupo: 'Potência', pinos: ['G', 'D', 'S'], props: { modelo: op('Modelo', 'IRLZ44N', { IRLZ44N: 'IRLZ44N (nível lógico)', IRFZ44N: 'IRFZ44N', '2N7000': '2N7000' }) },
    criar(ctx, p) {
      const [g, d, s] = ['G', 'D', 'S'].map(ctx.no), m = ctx.el(mosfetN(g, d, s, MOS[p.modelo]));
      ctx.diodo(s, d, 0.8, 0.05);
      return { verificar() {
        const w = m.ic * (d.v - s.v);
        if (w > 1.5) ctx.aviso('w', 'alerta', `dissipa ${w.toFixed(1)} W, esquenta demais sem dissipador${p.modelo === 'IRFZ44N' ? ' (com 5 V no gate ele não abre por completo; use IRLZ44N)' : ''}.`);
        if (g.flutua) ctx.aviso('g', 'alerta', 'gate solto: ponha 10 kΩ para GND, senão pode ligar sozinho.');
      } };
    },
  },
  npn: {
    nome: 'Transistor NPN', grupo: 'Potência', pinos: ['B', 'C', 'E'], props: { modelo: op('Modelo', 'BC337', { BC337: 'BC337', '2N2222': '2N2222', TIP31: 'TIP31' }) },
    criar(ctx, p) {
      const be = ctx.diodo(ctx.no('B'), ctx.no('E'), 0.65, 5);
      ctx.el(npn(be, ctx.no('C'), ctx.no('E'), NPN[p.modelo]));
      return { verificar() { const i = be.pico; be.pico = be.ic; if (i > 0.05) ctx.aviso('b', 'erro', `${(i * 1000).toFixed(0)} mA na base: falta o resistor de base.`); } };
    },
  },
  fonte: {
    nome: 'Fonte externa', grupo: 'Potência', pinos: ['+', '-'], props: { volts: num('Tensão', 12, 0, 30, 0.1, 'V') },
    criar(ctx, p) {
      const e = ctx.fonte(ctx.no('+'), ctx.no('-'), p.volts, 0.05);
      return {
        mudar(n) { Object.assign(p, n); ctx.definir(e, 20, -p.volts * 20); }, quadro: dt => ({ i: dt > 0 ? -e.q / dt : 0 }),
        verificar() {
          if (-e.ic > 10) ctx.aviso('c', 'erro', `${(-e.ic).toFixed(0)} A: fonte em curto.`);
          if (ctx.no('-').flutua) ctx.aviso('g', 'alerta', 'o negativo não está ligado ao GND da placa: sem GND comum os sinais não têm referência.');
        },
      };
    },
  },
  motor: {
    nome: 'Motor / ventoinha DC', grupo: 'Potência', pinos: ['+', '-'], props: { volts: num('Tensão nominal', 12, 1, 48, 0.1, 'V'), mA: num('Corrente nominal', 200, 1, 10000, 1, 'mA') },
    criar(ctx, p) {
      const a = ctx.no('+'), b = ctx.no('-'), r = ctx.r(a, b, p.volts / (p.mA / 1000));
      let rot = 0, ant = 0; const prot = ctx.temDiodo;
      return {
        quadro(dt) { const alvo = dt > 0 ? lim((r.q / dt) / (p.mA / 1000), -1.3, 1.3) : 0; rot += (alvo - rot) * Math.min(1, dt * 3); return { rot }; },
        verificar() {
          if (ant > 0.02 && Math.abs(r.ic) < ant / 10 && !prot(b, a)) ctx.aviso('d', 'alerta', 'desligado sem diodo de roda livre: o pico de tensão queima o transistor. Ponha um diodo em paralelo, com o cátodo (faixa) no +.');
          ant = Math.abs(r.ic);
          if (a.v - b.v > p.volts * 1.3) ctx.aviso('v', 'alerta', `recebe ${(a.v - b.v).toFixed(1)} V, acima da tensão nominal.`);
        },
      };
    },
  },
  rele: {
    nome: 'Módulo relé 5 V', grupo: 'Potência', pinos: ['VCC', 'GND', 'IN', 'NO', 'COM', 'NC'], props: { ativo: op('Aciona com', 'LOW', { LOW: 'LOW', HIGH: 'HIGH' }) },
    criar(ctx, p) {
      const [vcc, gnd, inp, no, com, nc] = ['VCC', 'GND', 'IN', 'NO', 'COM', 'NC'].map(ctx.no);
      const bob = ctx.r(vcc, gnd, 1e7), ab = ctx.r(com, no, 1e9), fe = ctx.r(com, nc, 0.05);
      const opto = p.ativo === 'LOW' ? ctx.diodo(vcc, inp, 2.9, 1000) : ctx.diodo(inp, gnd, 1.9, 1000);
      let quer = false, on = false;
      const ver = () => {
        const liga = opto.ic > 0.0007 && vcc.v - gnd.v > 3.8;
        if (liga === quer) return;
        quer = liga;
        ctx.definir(bob, liga ? 1 / 70 : 1e-7);
        ctx.em(liga ? 8000 : 4000, () => {
          if (quer !== liga || on === liga) return;
          on = liga;
          ctx.definir(ab, on ? 20 : 1e-9); ctx.definir(fe, on ? 1e-9 : 20);
        });
      };
      const laco = () => { ver(); ctx.em(500, laco); };
      ctx.em(500, laco);
      return { quadro: () => ({ on }) };
    },
  },
  botao: {
    nome: 'Botão', grupo: 'Entradas', pinos: ['1.l', '2.l', '1.r', '2.r'],
    props: { cor: op('Cor', 'red', { red: 'Vermelho', green: 'Verde', blue: 'Azul', yellow: 'Amarelo', black: 'Preto' }), bounce: op('Repique (bounce)', 'sim', { sim: 'Sim, como na vida real', nao: 'Não' }) },
    unir: [['1.l', '1.r'], ['2.l', '2.r']],
    criar(ctx, p) {
      ctx.r(ctx.no('1.l'), ctx.no('1.r'), 0.01); ctx.r(ctx.no('2.l'), ctx.no('2.r'), 0.01);
      const k = ctx.r(ctx.no('1.l'), ctx.no('2.l'), 1e10); let seq = 0;
      const por = on => ctx.definir(k, on ? 10 : ABERTO);
      return { mudar: n => Object.assign(p, n), entrada(on) {
        const s = ++seq; por(on);
        if (p.bounce !== 'sim') return;
        let t = 0; const n = 2 + ((Math.random() * 5) | 0);
        for (let j = 0; j < n; j++) {
          t += 30 + Math.random() * 500; ctx.em(t, () => s === seq && por(!on));
          t += 30 + Math.random() * 400; ctx.em(t, () => s === seq && por(on));
        }
      } };
    },
  },
  chave: {
    nome: 'Chave deslizante', grupo: 'Entradas', pinos: ['1', '2', '3'], props: { pos: op('Posição', '0', { 0: 'Esquerda', 1: 'Direita' }) },
    criar(ctx, p) {
      const a = ctx.r(ctx.no('1'), ctx.no('2'), 1e10), b = ctx.r(ctx.no('2'), ctx.no('3'), 1e10);
      const f = () => { ctx.definir(a, +p.pos ? ABERTO : 20); ctx.definir(b, +p.pos ? 20 : ABERTO); };
      f(); return { mudar(n) { Object.assign(p, n); f(); } };
    },
  },
  pot: {
    nome: 'Potenciômetro', grupo: 'Entradas', pinos: ['GND', 'SIG', 'VCC'], props: { ohms: num('Resistência', 10000, 100, 1e7, 'any', 'Ω'), pos: num('Posição', 50, 0, 100, 1, '%') },
    criar(ctx, p) {
      const a = ctx.r(ctx.no('GND'), ctx.no('SIG'), 1), b = ctx.r(ctx.no('SIG'), ctx.no('VCC'), 1);
      const f = () => { const x = lim(p.pos / 100, 0, 1); ctx.definir(a, 1 / (p.ohms * x + 2)); ctx.definir(b, 1 / (p.ohms * (1 - x) + 2)); };
      f(); return { mudar(n) { Object.assign(p, n); f(); } };
    },
  },
  ntc: {
    nome: 'Termistor NTC', grupo: 'Sensores', pinos: ['1', '2'], props: { temp: num('Temperatura', 25, -40, 125, 0.1, '°C'), r25: num('R a 25 °C', 10000, 100, 1e6, 'any', 'Ω'), beta: num('Beta', 3950, 1000, 6000, 1) },
    criar: resistivo(p => p.r25 * Math.exp(p.beta * (1 / (p.temp + 273.15) - 1 / 298.15))),
  },
  ldr: {
    nome: 'LDR (luz)', grupo: 'Sensores', pinos: ['1', '2'], props: { lux: num('Luz', 200, 0.1, 100000, 'any', 'lux') },
    criar: resistivo(p => 50000 * Math.pow(Math.max(p.lux, 0.1) / 10, -0.7)),
  },
  buzzer: {
    nome: 'Buzzer', grupo: 'Saídas', pinos: ['1', '2'], props: { tipo: op('Tipo', 'passivo', { passivo: 'Passivo (tone)', ativo: 'Ativo (toca sozinho)' }) },
    criar(ctx, p) {
      const a = ctx.no('2'), b = ctx.no('1'), r = ctx.r(a, b, p.tipo === 'ativo' ? 200 : 1000);
      let sub = [], n = false;
      const o = ctx.ouvir(a, x => { if (x && !n) { sub.push(ctx.t()); if (sub.length > 40) sub.shift(); } n = x; }, 2.5, 1.5); void o;
      return { quadro(dt) {
        if (p.tipo === 'ativo') return { hz: dt > 0 && (r.q / dt) * 200 > 2.5 ? 2300 : 0 };
        const t = ctx.t(); sub = sub.filter(x => t - x < 0.1);
        const k = sub.length; return { hz: k > 2 ? (k - 1) / (sub[k - 1] - sub[0]) : 0 };
      } };
    },
  },
  servo: {
    nome: 'Servo SG90', grupo: 'Saídas', pinos: ['GND', 'V+', 'PWM'], props: {},
    criar(ctx) {
      const vivo = energia(ctx, 'V+', 'GND', 3.8), carga = ctx.r(ctx.no('V+'), ctx.no('GND'), 800);
      let sobe = 0, alvo = 90, ang = 90, tUlt = -1;
      ctx.ouvir(ctx.no('PWM'), (n, fl) => {
        if (fl) return;
        if (n) sobe = ctx.t();
        else { const w = (ctx.t() - sobe) * 1e6; if (w > 400 && w < 2700 && vivo()) { alvo = lim(((w - 544) / 1856) * 180, 0, 180); tUlt = ctx.t(); } }
      }, 2, 1);
      const passo = () => {
        const ativo = vivo() && ctx.t() - tUlt < 0.1 && tUlt >= 0, d = alvo - ang;
        const move = ativo && Math.abs(d) > 0.5;
        if (move) ang += Math.sign(d) * Math.min(Math.abs(d), 3);      // 60° em 0,1 s
        ctx.definir(carga, move ? 0.045 : 1 / 800);
        ctx.em(5000, passo);
      };
      ctx.em(5000, passo);
      return { quadro: () => ({ ang }) };
    },
  },
  dht22: {
    nome: 'DHT22', grupo: 'Sensores', pinos: ['VCC', 'SDA', 'NC', 'GND'], props: { temp: num('Temperatura', 25, -40, 80, 0.1, '°C'), umid: num('Umidade', 50, 0, 100, 0.1, '%') },
    criar(ctx, p) {
      const vivo = energia(ctx, 'VCC', 'GND', 3), od = ctx.r(ctx.no('SDA'), ctx.no('GND'), 1e10);
      ctx.r(ctx.no('VCC'), ctx.no('GND'), 4000);
      let cai = 0, ocupado = false, ult = -10, ant = false;
      const baixo = x => ctx.definir(od, x ? 1 / 40 : ABERTO);
      ctx.ouvir(ctx.no('SDA'), n => {
        const igual = n === ant; ant = n;          // fio solto por um instante não conta como borda
        if (ocupado || igual) return;
        if (!n) { cai = ctx.t(); return; }
        if (ctx.t() - cai < 0.0008 || !vivo() || cai === 0) return;
        if (ctx.t() < 1) { ctx.aviso('s', 'info', 'não responde no primeiro segundo após ligar.'); return; }
        if (ctx.t() - ult < 1.9 && ult > 0) ctx.aviso('r', 'info', 'lido antes de 2 s: devolve a medida anterior.');
        ult = ctx.t(); ocupado = true;
        const h = Math.round(p.umid * 10), T = Math.round(Math.abs(p.temp) * 10) | (p.temp < 0 ? 0x8000 : 0);
        const b = [h >> 8, h & 255, T >> 8, T & 255]; b.push((b[0] + b[1] + b[2] + b[3]) & 255);
        let t = 30;
        const em = (x, d) => { ctx.em(t, () => baixo(x)); t += d; };
        em(true, 80); em(false, 80);
        for (const v of b) for (let k = 7; k >= 0; k--) { em(true, 50); em(false, (v >> k) & 1 ? 70 : 26); }
        em(true, 50); em(false, 1); ctx.em(t, () => { ocupado = false; });
      }, 2.6, 1.5);
      return { mudar: n => Object.assign(p, n) };
    },
  },
  ds18b20: {
    nome: 'DS18B20', grupo: 'Sensores', pinos: ['GND', 'DQ', 'VDD'], props: { temp: num('Temperatura', 25, -55, 125, 0.0625, '°C') },
    criar(ctx, p) {
      const vivo = energia(ctx, 'VDD', 'GND', 2.9), dq = ctx.no('DQ'), od = ctx.r(dq, ctx.no('GND'), 1e10);
      let hash = 7; for (const c of ctx.id) hash = (hash * 31 + c.charCodeAt(0)) & 0xffffff;
      const rom = [0x28, hash & 255, (hash >> 8) & 255, (hash >> 16) & 255, 0x5a, 0x01, 0]; rom.push(crc8(rom));
      let raw = 0x550, th = 0x4b, tl = 0x46, cfg = 0x7f, conv = 0;
      let cai = -1, meu = false, modo = 'morto', buf = [], tx = null, busca = 0, fase = 0;
      const puxa = us => { meu = true; ctx.definir(od, 1 / 30); ctx.em(us, () => { ctx.definir(od, ABERTO); meu = false; }); };
      const bitRom = k => (rom[k >> 3] >> (k & 7)) & 1;
      const rasc = () => { const s = [raw & 255, (raw >> 8) & 255, th, tl, cfg, 0xff, 0x0c, 0x10]; return [...s, crc8(s)]; };
      const bits = b => b.flatMap(x => Array.from({ length: 8 }, (_, k) => (x >> k) & 1));
      const byte = b => {
        if (modo === 'rom') {
          if (b === 0xcc) modo = 'func';
          else if (b === 0x55) { modo = 'match'; }
          else if (b === 0xf0) { modo = 'busca'; busca = 0; fase = 0; }
          else if (b === 0x33) { tx = bits(rom); modo = 'func'; }
          else modo = 'morto';
        } else if (modo === 'func') {
          if (b === 0x44) {
            const res = 9 + ((cfg >> 5) & 3), dur = 0.75 / (1 << (12 - res)); conv = ctx.t() + dur; tx = 'conv';
            ctx.em(dur * 1e6, () => { if (vivo()) raw = (Math.round(p.temp * 16) & ~((1 << (12 - res)) - 1)) & 0xffff; });
          } else if (b === 0xbe) tx = bits(rasc());
          else if (b === 0xb4) tx = [];
          else if (b === 0x4e) modo = 'grava';
          else if (b === 0x48 || b === 0xb8) tx = [];
        }
      };
      const recebe = x => {
        if (modo === 'busca') { if (fase === 2) { fase = 0; if (x !== bitRom(busca)) modo = 'morto'; else if (++busca === 64) modo = 'func'; } return; }
        buf.push(x);
        if (modo === 'match') { if (buf.length === 64) { modo = buf.every((v, k) => v === bitRom(k)) ? 'func' : 'morto'; buf = []; } return; }
        if (buf.length < 8) return;
        const b = buf.reduce((s, v, k) => s | (v << k), 0);
        if (modo === 'grava') { th = b; modo = 'grava2'; } else if (modo === 'grava2') { tl = b; modo = 'grava3'; }
        else if (modo === 'grava3') { cfg = (b & 0x60) | 0x1f; modo = 'morto'; } else byte(b);
        buf = [];
      };
      const envia = () => {
        if (modo === 'busca' && fase < 2) { const b = bitRom(busca) ^ fase; fase++; return b; }
        if (tx === 'conv') return ctx.t() >= conv ? 1 : 0;
        if (tx) return tx.length ? tx.shift() : 1;
        return -1;
      };
      let enviou = false, ant = false;
      ctx.ouvir(dq, (n, fl) => {
        const igual = n === ant; ant = n;
        if (!vivo()) { modo = 'morto'; return; }
        if (igual) return;
        if (!n) {
          if (meu) return;
          cai = ctx.t(); enviou = false;
          if (modo === 'morto') return;
          const b = envia();
          if (b >= 0) { enviou = true; if (b === 0) puxa(30); }
        } else if (cai >= 0 && !fl) {
          const w = (ctx.t() - cai) * 1e6; cai = -1;
          if (w > 400) { modo = 'rom'; buf = []; tx = null; ctx.em(30, () => puxa(110)); }
          else if (!enviou && modo !== 'morto' && !meu) recebe(w < 15 ? 1 : 0);
        }
      }, 2.2, 0.8);
      return { mudar: n => Object.assign(p, n), verificar() { if (dq.flutua) ctx.aviso('p', 'alerta', 'DQ sem pull-up: ponha 4,7 kΩ entre DQ e VDD (sem ele a leitura dá -127).'); } };
    },
  },
  hcsr04: {
    nome: 'HC-SR04', grupo: 'Sensores', pinos: ['VCC', 'TRIG', 'ECHO', 'GND'], props: { cm: num('Distância', 50, 1, 500, 0.5, 'cm') },
    criar(ctx, p) {
      const vivo = energia(ctx, 'VCC', 'GND', 4.5), e = ctx.fonte(ctx.no('ECHO'), ctx.no('GND'), 0, 100);
      ctx.r(ctx.no('VCC'), ctx.no('GND'), 330);
      let sobe = 0, ocupado = false;
      ctx.ouvir(ctx.no('TRIG'), (n, fl) => {
        if (fl) return;
        if (n) { sobe = ctx.t(); return; }
        if ((ctx.t() - sobe) * 1e6 < 9 || ocupado || !vivo()) return;
        ocupado = true;
        const us = p.cm > 400 || p.cm < 2 ? 38000 : p.cm * 58.3 * (1 + (Math.random() - 0.5) * 0.006);
        ctx.em(460, () => ctx.definir(e, 0.01, -ctx.no('VCC').v * 0.01));
        ctx.em(460 + us, () => { ctx.definir(e, 0.01, 0); ocupado = false; });
      });
      return { mudar: n => Object.assign(p, n) };
    },
  },
  ws2812: {
    nome: 'Fita WS2812', grupo: 'Saídas', pinos: ['VDD', 'DIN', 'VSS'], props: { n: num('LEDs', 8, 1, 60, 1) },
    criar(ctx, p) {
      const vivo = energia(ctx, 'VDD', 'VSS', 3.7), n = Math.round(p.n), carga = ctx.r(ctx.no('VDD'), ctx.no('VSS'), 5000 / n);
      let sobe = 0, ult = 0, bits = [], cores = new Uint8Array(n * 3), fim = null;
      ctx.ouvir(ctx.no('DIN'), (x, fl) => {
        if (fl || !vivo()) return;
        const t = ctx.t();
        if (x) { if (t - ult > 50e-6) bits = []; sobe = t; return; }
        ult = t;
        if (bits.length < n * 24) bits.push(t - sobe > 0.55e-6 ? 1 : 0);
        if (bits.length % 24 === 0 || !fim) {
          if (fim) ctx.cancelar(fim);
          fim = ctx.em(60, function trava() {
            if (ctx.t() - ult < 50e-6) { fim = ctx.em(60, trava); return; }
            fim = null;
            let s = 0;
            for (let k = 0; k + 7 < bits.length; k += 8) { let v = 0; for (let j = 0; j < 8; j++) v = v * 2 + bits[k + j]; cores[k / 8] = v; }
            for (const v of cores) s += v;
            ctx.definir(carga, (n * 0.001 + (s / 255) * 0.012) / 5);
          });
        }
      }, 3.4, 1.5);
      return { quadro: () => ({ cores: vivo() ? Array.from(cores) : [] }) };
    },
  },
  lcd1602: { nome: 'LCD 16x2 I2C', grupo: 'Telas', pinos: ['GND', 'VCC', 'SDA', 'SCL'], props: { end: op('Endereço', '39', { 39: '0x27', 63: '0x3F' }) }, criar: (c, p) => lcd(c, p, 16, 2) },
  lcd2004: { nome: 'LCD 20x4 I2C', grupo: 'Telas', pinos: ['GND', 'VCC', 'SDA', 'SCL'], props: { end: op('Endereço', '39', { 39: '0x27', 63: '0x3F' }) }, criar: (c, p) => lcd(c, p, 20, 4) },
  oled: {
    nome: 'OLED SSD1306 128x64', grupo: 'Telas', pinos: ['DATA', 'CLK', 'VIN', 'GND'], props: { end: op('Endereço', '60', { 60: '0x3C', 61: '0x3D' }) },
    criar(ctx, p) {
      const vivo = energia(ctx, 'VIN', 'GND', 3), v = ctx.no('VIN');
      ctx.r(v, ctx.no('GND'), 300); ctx.r(v, ctx.no('DATA'), 4700); ctx.r(v, ctx.no('CLK'), 4700);
      const ram = new Uint8Array(1024).map(() => Math.random() * 256);
      const e = { modo: 2, c0: 0, c1: 127, p0: 0, p1: 7, col: 0, pag: 0, on: false, inv: false, tudo: false, seg: 0, com: 0, linha: 0, contr: 127 };
      const args = { 0x20: 1, 0x21: 2, 0x22: 2, 0x81: 1, 0x8d: 1, 0xa8: 1, 0xd3: 1, 0xd5: 1, 0xd9: 1, 0xda: 1, 0xdb: 1, 0x26: 6, 0x27: 6, 0x29: 5, 0x2a: 5, 0xa3: 2 };
      let cmd = [], ctrl = null, versao = 0, bomba = false;
      const comando = b => {
        cmd.push(b); const c = cmd[0];
        if (cmd.length <= (args[c] ?? 0)) return;
        const [, x, y] = cmd; cmd = []; versao++;
        if (c === 0x20) e.modo = x & 3; else if (c === 0x21) { e.c0 = x & 127; e.c1 = y & 127; e.col = e.c0; }
        else if (c === 0x22) { e.p0 = x & 7; e.p1 = y & 7; e.pag = e.p0; } else if (c === 0x81) e.contr = x; else if (c === 0x8d) bomba = !!(x & 4);
        else if (c <= 0x0f) e.col = (e.col & 0x70) | c; else if (c <= 0x1f) e.col = (e.col & 15) | ((c & 7) << 4);
        else if (c >= 0xb0 && c <= 0xb7) e.pag = c & 7; else if (c >= 0x40 && c <= 0x7f) e.linha = c & 63;
        else if (c === 0xae || c === 0xaf) e.on = c === 0xaf; else if (c === 0xa6 || c === 0xa7) e.inv = c === 0xa7;
        else if (c === 0xa4 || c === 0xa5) e.tudo = c === 0xa5; else if (c === 0xa0 || c === 0xa1) e.seg = c & 1; else if (c === 0xc0 || c === 0xc8) e.com = c === 0xc8 ? 1 : 0;
      };
      const dado = b => {
        ram[e.pag * 128 + e.col] = b; versao++;
        if (e.modo === 0) { if (e.col++ === e.c1) { e.col = e.c0; e.pag = e.pag === e.p1 ? e.p0 : (e.pag + 1) & 7; } }
        else if (e.modo === 1) { if (e.pag++ === e.p1) { e.pag = e.p0; e.col = e.col === e.c1 ? e.c0 : (e.col + 1) & 127; } }
        else e.col = (e.col + 1) & 127;
        e.col &= 127; e.pag &= 7;
      };
      ctx.i2c({ sda: ctx.no('DATA'), scl: ctx.no('CLK'), endereco: () => +p.end, vivo, inicio() { ctrl = null; },
        escrever(b) { if (ctrl === null) { ctrl = b; return; } (ctrl & 0x40 ? dado : comando)(b); if (ctrl & 0x80) ctrl = null; }, ler: () => 0 });
      let enviada = -1;
      return { quadro() {
        const on = e.on && bomba && vivo(), k = versao * 2 + (on ? 1 : 0);
        if (k === enviada) return null;
        enviada = k;
        return { on, ram: ram.slice(), inv: e.inv, tudo: e.tudo, seg: e.seg, com: e.com, linha: e.linha, contr: e.contr };
      } };
    },
  },
};

// HD44780 em 4 bits atrás de um PCF8574 (P0=RS P1=RW P2=E P3=luz P4..P7=dados).
function lcd(ctx, p, cols, lins) {
  const vivo = energia(ctx, 'VCC', 'GND', 4.3), v = ctx.no('VCC');
  const carga = ctx.r(v, ctx.no('GND'), 200); ctx.r(v, ctx.no('SDA'), 4700); ctx.r(v, ctx.no('SCL'), 4700);
  const dd = new Uint8Array(128).fill(32), cg = new Uint8Array(64).map(() => Math.random() * 32);
  let porta = 0xff, bits8 = true, alto = null, end = 0, naCg = false, inc = 1, rola = false, desl = 0;
  let on = false, cursor = false, pisca = false, livre = 0, duas = false;
  const anda = d => { if (naCg) { end = (end + d) & 63; return; } end += d; if (end === 0x28) end = 0x40; else if (end === 0x68) end = 0; else if (end === 0x3f) end = 0x27; else if (end < 0) end = 0x67; };
  const byte = (rs, b) => {
    if (ctx.t() < livre) { ctx.aviso('b', 'alerta', 'recebeu comando enquanto ainda estava ocupado (falta delay): no LCD real o caractere se perde.'); return; }
    livre = ctx.t() + 37e-6;
    if (rs) { if (naCg) cg[end] = b & 31; else { dd[end] = b; if (rola) desl += inc; } anda(inc); return; }
    if (b & 0x80) { naCg = false; end = b & 0x7f; } else if (b & 0x40) { naCg = true; end = b & 63; }
    else if (b & 0x20) { bits8 = !!(b & 0x10); duas = !!(b & 8); } else if (b & 0x10) { const d = b & 4 ? 1 : -1; if (b & 8) desl -= d; else anda(d); }
    else if (b & 8) { on = !!(b & 4); cursor = !!(b & 2); pisca = !!(b & 1); } else if (b & 4) { inc = b & 2 ? 1 : -1; rola = !!(b & 1); }
    else if (b & 2) { end = 0; naCg = false; desl = 0; livre = ctx.t() + 1.52e-3; } else if (b & 1) { dd.fill(32); end = 0; naCg = false; desl = 0; inc = 1; livre = ctx.t() + 1.52e-3; }
  };
  ctx.i2c({ sda: ctx.no('SDA'), scl: ctx.no('SCL'), endereco: () => +p.end, vivo, ler: () => porta,
    escrever(b) {
      const desce = porta & 4 && !(b & 4), a = porta;
      if ((porta ^ b) & 8) ctx.definir(carga, b & 8 ? 1 / 200 : 1 / 3000);
      porta = b;
      if (!desce || a & 2) return;
      const nib = a >> 4;
      if (bits8) { byte(a & 1, nib << 4); alto = null; } else if (alto === null) alto = nib; else { const x = (alto << 4) | nib; alto = null; byte(a & 1, x); }
    } });
  return { quadro() {
    const base = [0, 0x40, cols, 0x40 + cols], ch = new Uint8Array(cols * lins);
    const pos = (l, c) => { const b = base[l], ini = b & 0x40, o = (((b & 0x3f) + c + desl) % 40 + 40) % 40; return ini + o; };
    let cx = -1, cy = -1;
    for (let l = 0; l < lins; l++) for (let c = 0; c < cols; c++) { const a = pos(l, c); ch[l * cols + c] = dd[a]; if (a === end) { cx = c; cy = l; } }
    const lig = vivo();
    return { ch, cg: cg.slice(), luz: lig && !!(porta & 8), on: lig && on, cursor: cursor && cx >= 0, pisca: pisca && cx >= 0, cx, cy, init: duas };
  } };
}
for (const d of Object.values(COMPONENTES)) d.padrao = Object.fromEntries(Object.entries(d.props).map(([k, v]) => [k, v.padrao]));

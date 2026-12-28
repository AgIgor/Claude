// Uno/Nano: ATmega328P emulado instrução a instrução (avr8js) + a eletrônica da placa.
import {
  CPU, avrInstruction, AVRIOPort, portBConfig, portCConfig, portDConfig, PinState,
  AVRTimer, timer0Config, timer1Config, timer2Config, AVRUSART, usart0Config, AVRTWI, twiConfig,
  AVRADC, adcConfig, ADCMuxInputType, ADCReference, AVREEPROM, EEPROMMemoryBackend, AVRSPI, spiConfig,
  AVRWatchdog, watchdogConfig, AVRClock, clockConfig,
} from 'avr8js';
import { Circuito, diodo, ABERTO } from './circuito.js';
import { decodificar, passo } from './nucleo.js';
import { COMPONENTES } from './componentes.js';

export const F = 16e6;
const SMCR = 0x53, MCUSR = 0x54, UCSR0B = 0xc1;
const R_SAIDA = 25, R_PULLUP = 35e3;        // típicos do datasheet do ATmega328P
export const PLACAS = {
  uno: { nome: 'Arduino Uno R3', flash: 32256 },
  nano: { nome: 'Arduino Nano', flash: 30720 },
  nano_old: { nome: 'Arduino Nano (bootloader antigo)', flash: 30720 },
};
export const pinosPlaca = placa => {
  const p = [];
  for (let k = 0; k < 14; k++) p.push(String(k));
  for (let k = 0; k < (placa === 'uno' ? 6 : 8); k++) p.push('A' + k);
  p.push('5V', '3.3V', 'VIN', 'AREF', 'RESET', 'GND.1', 'GND.2');
  if (placa === 'uno') p.push('GND.3', 'IOREF', 'A4.2', 'A5.2');
  else p.push('RESET.2', 'RESET.3', '12.2', '13.2');
  return p;
};

export function lerHex(texto) {
  const mem = new Uint8Array(0x8000).fill(0xff);
  let base = 0, fim = 0;
  for (const l of texto.split(/\r?\n/)) {
    if (l[0] !== ':') continue;
    const b = l.slice(1).match(/../g).map(x => parseInt(x, 16));
    if (b.reduce((s, x) => s + x, 0) & 0xff) throw new Error('Arquivo .hex corrompido (checksum)');
    const [n, h, lo, tipo] = b, end = base + ((h << 8) | lo);
    if (tipo === 0) { mem.set(b.slice(4, 4 + n), end); fim = Math.max(fim, end + n); }
    else if (tipo === 2) base = ((b[4] << 8) | b[5]) << 4;
    else if (tipo === 4) base = ((b[4] << 8) | b[5]) * 65536;
  }
  return { mem, tamanho: fim };
}
const ruido = () => Math.random() + Math.random() + Math.random() - 1.5;   // ~gaussiano, σ = 0,5

export class Simulacao {
  // desenho: { comps: [{id, tipo, props}], fios: [{de, para}] }; a placa tem id "placa".
  constructor({ hex, desenho, placa = 'uno', eeprom, ramEstatica = 0, vcc = 5 }) {
    this.tipo = placa; this.vcc = vcc;
    const { mem, tamanho } = lerHex(hex);
    if (tamanho > PLACAS[placa].flash) throw new Error(`Programa de ${tamanho} bytes não cabe na flash da placa (${PLACAS[placa].flash}).`);
    this.prog = new Uint16Array(mem.buffer); this.dec = decodificar(this.prog);
    this.offset = 0;              // ciclos passados em sono profundo (clock da CPU parado)
    this.eventos = []; this.lim = Infinity; this.alvo = 0;
    this.avisos = new Map();
    this.serialTx = []; this.rx = []; this.baud = 115200; this.txN = 0; this.rxN = 0;
    this.i2c = [];
    this.fimBss = 0x100 + ramEstatica; this.temRam = ramEstatica > 0; this.spMin = 0x8ff;
    this.ee = new EEPROMMemoryBackend(1024);
    if (eeprom) this.ee.memory.set(eeprom);
    this.osc = []; this.amostras = [];
    this.morta = null; this.dormindo = 0;
    this.cpu = null;
    this.montarCircuito(desenho);
    this.ligar(true);
    const caps = () => { this.circ.passoCaps(); this.agendarS(100e-6, caps); };
    if (this.circ.comCap.length) caps();
    const verificar = () => { this.verificar(); this.agendarS(0.005, verificar); };
    this.agendarS(0.02, verificar);
    const hum = () => { this.zumbido(); this.agendarS(1 / 120 + ruido() * 0.002, hum); };
    hum();
  }
  // ---- tempo -------------------------------------------------------------
  ciclos() { return this.cpu ? this.cpu.cycles + this.offset : 0; }
  t() { return this.ciclos() / F; }
  agendarS(s, fn) {
    const c = this.ciclos() + Math.max(1, Math.round(s * F)), ev = { c, fn };
    let k = this.eventos.length;
    while (k > 0 && this.eventos[k - 1].c > c) k--;
    this.eventos.splice(k, 0, ev);
    if (c < this.lim) this.lim = c;
    return ev;
  }
  cancelar(ev) { const k = this.eventos.indexOf(ev); if (k >= 0) this.eventos.splice(k, 1); }

  executar(ciclos) {
    const fim = this.ciclos() + ciclos;
    while (this.ciclos() < fim) {
      this.lim = Math.min(this.eventos.length ? this.eventos[0].c : Infinity, fim);
      if (this.resetPendente) this.ligar(false, this.resetPendente);
      if (this.morta || this.resetPreso) this.offset += Math.max(0, this.lim - this.ciclos());
      else if (this.dormindo === 2) this.sonoProfundo();
      else if (this.dormindo === 1) this.sonoLeve();
      else this.rodar();
      while (this.eventos.length && this.eventos[0].c <= this.ciclos()) {
        this.eventos.shift().fn();
        this.circ.resolver();
      }
    }
  }
  rodar() {
    const { cpu, prog, dec } = this;
    let n = 0;
    while (cpu.cycles + this.offset < this.lim) {
      if (prog[cpu.pc] === 0x9588 && cpu.data[SMCR] & 1) {
        avrInstruction(cpu);
        const sm = (cpu.data[SMCR] >> 1) & 7;
        this.dormindo = sm === 2 || sm === 3 || sm === 6 || sm === 7 ? 2 : 1;
        return;
      }
      passo(cpu, dec);
      const ev = cpu.nextClockEvent;
      if ((ev !== null && ev.cycles <= cpu.cycles) || (cpu.nextInterrupt >= 0 && cpu.data[95] & 0x80)) cpu.tick();
      if ((++n & 63) === 0) { const sp = cpu.SP; if (sp < this.spMin && sp >= 0x100) this.spMin = sp; }
      if (this.resetPendente) return;
    }
  }
  sonoLeve() {
    const { cpu } = this;
    while (this.dormindo && this.ciclos() < this.lim && !this.resetPendente) {
      if (!(cpu.nextInterrupt >= 0 && cpu.interruptsEnabled)) {
        const p = Math.min(cpu.nextClockEvent ? cpu.nextClockEvent.cycles : Infinity, this.lim - this.offset);
        if (p > cpu.cycles) cpu.cycles = p;
      }
      const pc = cpu.pc;
      cpu.tick();
      if (cpu.pc !== pc) this.dormindo = 0;
    }
  }
  // Power-down: osciladores parados; millis() congela. Só WDT e interrupções externas acordam.
  sonoProfundo() {
    const { cpu, wdt } = this;
    if (cpu.nextInterrupt >= 0 && cpu.interruptsEnabled) { this.dormindo = 0; cpu.tick(); return; }
    let ate = this.lim, cao = false;
    if (wdt.enabled && this.wdtSono === undefined) this.wdtSono = this.ciclos() + (wdt.watchdogTimeout - cpu.cycles);
    if (this.wdtSono !== undefined && this.wdtSono <= ate) { ate = this.wdtSono; cao = true; }
    this.offset += Math.max(0, ate - this.ciclos());
    if (cao) {
      this.wdtSono = undefined;
      cpu.clearClockEvent(wdt.checkWatchdog);
      wdt.watchdogTimeout = cpu.cycles;
      wdt.checkWatchdog();
    }
    if (cpu.nextInterrupt >= 0) this.wdtSono = undefined;
  }

  // ---- chip --------------------------------------------------------------
  ligar(frio, causa) {
    const antiga = this.cpu;
    const cpu = new CPU(this.prog, 2048);
    if (frio) for (let k = 0x100; k < cpu.data.length; k++) cpu.data[k] = Math.random() * 256;  // SRAM real liga com lixo
    else { this.offset += antiga.cycles; cpu.data.set(antiga.data.subarray(0x100), 0x100); }
    this.cpu = cpu; this.resetPendente = null; this.dormindo = 0; this.wdtSono = undefined; this.spMin = 0x8ff;
    cpu.data[MCUSR] = frio ? 1 : causa === 'wdt' ? 8 : 2;
    this.clock = new AVRClock(cpu, F, clockConfig);
    this.portas = [new AVRIOPort(cpu, portDConfig), new AVRIOPort(cpu, portBConfig), new AVRIOPort(cpu, portCConfig)];
    this.timers = [timer0Config, timer1Config, timer2Config].map(c => new AVRTimer(cpu, c));
    this.usart = new AVRUSART(cpu, usart0Config, F);
    this.adc = new AVRADC(cpu, adcConfig);
    this.twi = new AVRTWI(cpu, twiConfig, F);
    this.spi = new AVRSPI(cpu, spiConfig, F);
    this.eep = new AVREEPROM(cpu, this.ee);
    this.wdt = new AVRWatchdog(cpu, watchdogConfig, this.clock);
    // A avr8js não reagenda o watchdog quando o prazo novo é mais curto que o antigo.
    const hw = cpu.writeHooks[0x60], wdt = this.wdt;
    cpu.writeHooks[0x60] = (...a) => {
      const r = hw(...a);
      cpu.clearClockEvent(wdt.checkWatchdog); wdt.scheduled = wdt.enabled;
      if (wdt.enabled) cpu.addClockEvent(wdt.checkWatchdog, wdt.watchdogTimeout - cpu.cycles);
      return r;
    };
    cpu.reset = () => { this.resetPendente = 'wdt'; };
    this.adc.onADCRead = e => this.lerAdc(e);
    this.usart.onByteTransmit = b => this.transmitir(b);
    this.twi.eventHandler = this.barramentoI2C();
    this.portas.forEach((p, n) => p.addListener(() => this.portaMudou(n)));
    // Ligar TXEN toma o pino D1 (idle em HIGH).
    const h = cpu.writeHooks[UCSR0B];
    cpu.writeHooks[UCSR0B] = (...a) => { const r = h(...a); this.portaMudou(0); return r; };
    this.capAdc = 0;
    for (let n = 0; n < 3; n++) this.portaMudou(n);
    for (const p of this.pinos) if (p.ouv) this.portas[p.porta].setPin(p.bit, p.ouv.nivel);
    if (causa === 'wdt') {
      this.avisar('wdt', 'info', 'A placa reiniciou pelo watchdog.');
      if (this.tipo === 'nano_old') {
        this.morta = 'wdt';
        this.avisar('wdtold', 'erro', 'O bootloader antigo do Nano não desliga o watchdog: a placa real trava aqui, com o LED L piscando, até ser desenergizada. Grave o Optiboot (bootloader novo) para usar watchdog.');
      }
    }
  }
  reset(preso) {
    if (preso) this.resetPreso = true;
    else { this.resetPreso = false; if (!this.morta) this.resetPendente = 'ext'; }
    if (preso) for (const p of this.pinos) if (p.drv) this.circ.definir(p.drv, ABERTO);
    this.circ.resolver();
  }
  portaMudou(n) {
    const porta = this.portas[n];
    for (const p of this.pinos) {
      if (p.porta !== n) continue;
      let e = porta.pinState(p.bit);
      if (p.nome === '1' && this.usart.txEnable) e = PinState.High;
      if (e === p.estado) continue;
      p.estado = e;
      if (e === PinState.High) this.circ.definir(p.drv, 1 / R_SAIDA, -this.vcc / R_SAIDA);
      else if (e === PinState.Low) this.circ.definir(p.drv, 1 / R_SAIDA, 0);
      else if (e === PinState.InputPullUp) this.circ.definir(p.drv, 1 / R_PULLUP, -this.vcc / R_PULLUP);
      else this.circ.definir(p.drv, ABERTO, 0);
    }
    this.circ.resolver();
  }

  // ---- circuito ----------------------------------------------------------
  montarCircuito(desenho) {
    const c = this.circ = new Circuito(() => this.t());
    c.aoEstourar = () => this.avisar('osc', 'erro', 'O circuito ficou oscilando sem estabilizar; confira as ligações.');
    const P = x => 'placa:' + x;
    for (const x of ['GND.2', 'GND.3']) c.ligar(P(x), P('GND.1'));
    c.ligar(P('IOREF'), P('5V')); c.ligar(P('A4.2'), P('A4')); c.ligar(P('A5.2'), P('A5'));
    c.ligar(P('12.2'), P('12')); c.ligar(P('13.2'), P('13')); c.ligar(P('RESET.2'), P('RESET')); c.ligar(P('RESET.3'), P('RESET'));
    for (const f of desenho.fios) c.ligar(f.de, f.para);
    c.fixar(P('GND.1'), 0); c.fixar(P('5V'), this.vcc); c.fixar(P('3.3V'), 3.3);
    const curtos = c.criarNos();
    if (curtos.length) {
      this.morta = 'curto';
      this.avisar('curto', 'erro', `Curto-circuito: ${curtos.map(x => x.map(y => y.replace('placa:', '')).join(' ligado direto em ')).join('; ')}. A placa não liga (o fusível da USB abre).`);
    }
    const gnd = this.gnd = c.no(P('GND.1')), v5 = this.v5 = c.no(P('5V')), v33 = c.no(P('3.3V'));
    this.pinos = [];
    const mk = (nome, porta, bit) => {
      const no = c.no(P(nome));
      const p = { nome, porta, bit, no, estado: -1 };
      if (porta >= 0) p.drv = c.add({ a: no, b: gnd, medir: true });
      this.pinos.push(p);
    };
    for (let k = 0; k < 8; k++) mk(String(k), 0, k);
    for (let k = 0; k < 6; k++) mk(String(8 + k), 1, k);
    for (let k = 0; k < 6; k++) mk('A' + k, 2, k);
    if (this.tipo !== 'uno') { mk('A6', -1, 6); mk('A7', -1, 7); }
    // O chip USB segura o RX (D0) em HIGH através de 1 k.
    c.add({ a: v5, b: c.no(P('0')), g: 1e-3 });
    c.add({ a: v5, b: c.no(P('RESET')), g: 1e-4 });
    c.ouvir(c.no(P('RESET')), n => { if (this.cpu) this.reset(!n); });
    c.add({ a: c.no(P('AREF')), b: gnd, g: 1 / 32e3 });
    c.add({ a: c.no(P('VIN')), b: gnd, g: 1e-4 });
    // LED L: no Nano pendura direto no D13 (1 k + LED); no Uno há um buffer.
    if (this.tipo !== 'uno') this.ledL = c.add(diodo(c.no(P('13')), gnd, 1.8, 1010));

    // Componentes
    this.comps = new Map();
    for (const d of desenho.comps) {
      const def = COMPONENTES[d.tipo];
      if (!def) continue;
      const ctx = this.contexto(d, def);
      const vivo = def.criar(ctx, { ...def.padrao, ...d.props }) || {};
      this.comps.set(d.id, { d, vivo, ctx });
    }
    // Diodos de proteção internos, só onde há algo ligado por fora.
    for (const p of this.pinos) if (!p.no.fixo) {
      const externos = p.no.els > (p.drv ? 1 : 0);
      if (externos) {
        p.dAlto = c.add(diodo(p.no, v5, 0.6, 10));
        p.dBaixo = c.add(diodo(gnd, p.no, 0.6, 10));
      }
      if (p.porta >= 0) p.ouv = c.ouvir(p.no, (n, flutua) => {
        p.flutua = flutua;
        if (!flutua && this.cpu) this.portas[p.porta].setPin(p.bit, n);
      }, 0.52 * this.vcc, 0.43 * this.vcc);
    } else if (p.porta >= 0) p.ouv = { nivel: p.no.v > 2.5 };
    c.aoResolver = il => {
      for (const o of this.osc) if (o.no.ilha === il && o.no.v !== o.v && this.amostras.length < 60000) {
        o.v = o.no.v; this.amostras.push(o.n, this.t(), o.v);
      }
    };
    this.cargas5 = c.els.filter(e => e.a === v5 || e.b === v5);
    this.cargas33 = c.els.filter(e => e.a === v33 || e.b === v33);
    for (const e of this.cargas5.concat(this.cargas33)) e.medir = true;
    c.montar();
  }
  contexto(d, def) {
    const c = this.circ, s = this, nome = `${def.nome} (${d.id})`;
    const vale = el => c.add(el);
    return {
      id: d.id, nome, c,
      no: p => c.no(d.id + ':' + p),
      r: (a, b, ohms) => vale({ a, b, g: 1 / Math.max(ohms, 1e-3), medir: true }),
      fonte: (a, b, v, rs) => vale({ a, b, g: 1 / rs, i: -v / rs, medir: true }),
      cap: (a, b, F) => vale({ a, b, cap: F, vc: 0 }),
      el: vale, diodo: (a, b, vf, rs) => vale(diodo(a, b, vf, rs)),
      definir: (e, g, i) => { c.definir(e, g, i); c.resolver(); },
      limpar: () => { c.limparCache(); c.resolver(); },
      ouvir: (n, cb, hi, lo) => c.ouvir(n, cb, hi, lo),
      temDiodo: (a, b) => c.els.some(e => e.diodo && e.a === a && e.b === b),
      em: (us, fn) => s.agendarS(us * 1e-6, fn), cancelar: ev => s.cancelar(ev),
      t: () => s.t(), aviso: (k, n, m) => s.avisar(d.id + k, n, `${nome}: ${m}`),
      i2c: disp => s.i2c.push(disp),
    };
  }
  avisar(chave, nivel, msg) {
    const a = this.avisos.get(chave);
    if (a) { a.msg = msg; a.n++; a.t = this.t(); } else this.avisos.set(chave, { nivel, msg, n: 1, t: this.t() });
  }
  // Limites elétricos do datasheet, conferidos a cada 5 ms.
  verificar() {
    const mA = x => (Math.abs(x) * 1000).toFixed(0) + ' mA';
    let total = 0;
    for (const p of this.pinos) {
      if (p.drv) {
        const i = p.drv.pico; p.drv.pico = p.drv.ic;
        total += Math.abs(p.drv.ic);
        if (Math.abs(i) > 0.04) this.avisar('p' + p.nome, 'erro', `Pino ${p.nome} com ${mA(i)}: passa do máximo absoluto de 40 mA e queima o pino.`);
        else if (Math.abs(i) > 0.0205) this.avisar('p' + p.nome, 'alerta', `Pino ${p.nome} com ${mA(i)}: acima dos 20 mA recomendados.`);
      }
      if (p.dAlto) {
        const i = Math.max(p.dAlto.pico, p.dBaixo.pico); p.dAlto.pico = p.dAlto.ic; p.dBaixo.pico = p.dBaixo.ic;
        if (i > 0.001) this.avisar('d' + p.nome, 'erro', `Pino ${p.nome} recebe tensão fora de 0–${this.vcc} V (${mA(i)} pelos diodos de proteção): danifica o chip.`);
      }
    }
    if (total > 0.2) this.avisar('chip', 'erro', `Os pinos somam ${mA(total)}: o limite do ATmega328P é 200 mA.`);
    const soma = (l, n) => l.reduce((s, e) => s + (e.a === n ? e.ic : -e.ic), 0);
    this.i5 = soma(this.cargas5, this.v5) + 0.045;
    for (const p of this.pinos) if (p.drv && p.estado === PinState.High) this.i5 -= Math.min(0, p.drv.ic);
    this.iPico5 = Math.max(this.iPico5 || 0, this.i5);
    if (this.i5 > 0.5) this.avisar('usb', 'erro', `Consumo de ${mA(this.i5)} no 5V: a USB fornece 500 mA. Use fonte externa.`);
    if (this.i5 < -0.05) this.avisar('usb', 'erro', 'Há uma fonte externa empurrando corrente para o 5V da placa.');
    const i33 = this.cargas33.length ? soma(this.cargas33, this.circ.no('placa:3.3V')) : 0;
    if (i33 > 0.05) this.avisar('v33', 'erro', `Consumo de ${mA(i33)} no 3.3V: o limite é 50 mA.`);
    if (this.temRam && this.spMin <= this.fimBss) this.avisar('ram', 'erro', 'A pilha invadiu as variáveis globais (SRAM esgotada): comportamento imprevisível também na placa real.');
    for (const { vivo } of this.comps.values()) vivo.verificar?.();
  }
  zumbido() {   // entrada solta capta a rede de 60 Hz
    for (const p of this.pinos) if (p.porta >= 0 && p.flutua) this.portas[p.porta].setPin(p.bit, Math.random() < 0.5);
  }

  // ---- ADC ---------------------------------------------------------------
  lerAdc(e) {
    const { adc, cpu } = this;
    // A amostragem ocorre 1,5 clock do ADC após o início; aqui, no começo da conversão.
    let v = 0;
    if (e.type === ADCMuxInputType.Constant) v = e.voltage;
    else if (e.type === ADCMuxInputType.Temperature) v = 0.314;
    else if (e.type === ADCMuxInputType.SingleEnded) {
      const p = this.pinos.find(x => x.nome === 'A' + e.channel);
      if (p) {
        if (p.no.ilha) { this.circ.avancar(p.no.ilha); this.circ.resolver(); }
        const solto = p.no.flutua;
        const vno = solto ? 1.6 + 0.5 * Math.sin(2 * Math.PI * 60 * this.t() + e.channel) + ruido() * 0.1 : p.no.v;
        const r = (solto ? 2e6 : this.circ.impedancia(p.no)) + 5e3;
        const tAmostra = (1.5 * adc.prescaler) / F;
        v = vno + (this.capAdc - vno) * Math.exp(-tAmostra / (r * 14e-12));  // S/H de 14 pF
        if (r > 60e3 && !solto) this.avisar('adc' + e.channel, 'alerta', `A${e.channel} é lido por ${(r / 1000).toFixed(0)} kΩ: o ADC pede até 10 kΩ; a leitura fica ruidosa e mistura com o canal anterior.`);
      }
    }
    this.capAdc = v;
    let ref = adc.referenceVoltage;
    if (adc.referenceVoltageType === ADCReference.AVCC) ref = this.vcc;
    if (adc.referenceVoltageType === ADCReference.AREF) ref = Math.max(this.circ.no('placa:AREF').v, 0.05);
    const lento = adc.prescaler >= 64 ? 0.5 : 0.5 * (128 / adc.prescaler) / 2;
    const val = Math.floor((v / ref) * 1024 + ruido() * lento);
    cpu.addClockEvent(() => adc.completeADCRead(Math.min(1023, Math.max(0, val))), adc.sampleCycles);
  }

  // ---- Serial ------------------------------------------------------------
  desvioBaud() { return Math.abs(this.usart.baudRate / this.baud - 1); }
  transmitir(b) {
    this.txN++;
    this.serialTx.push(this.desvioBaud() > 0.045 ? 128 + ((Math.random() * 127) | 0) : b);
  }
  enviarSerial(bytes) {
    const parado = !this.rx.length;
    this.rx.push(...bytes);
    const passo = () => {
      if (!this.rx.length) return;
      const b = this.rx.shift();
      this.rxN++;
      this.usart.writeByte(this.desvioBaud() > 0.045 ? (Math.random() * 256) | 0 : b, true);
      this.agendarS(10 / this.baud, passo);
    };
    if (parado) this.agendarS(10 / this.baud, passo);
  }

  // ---- I2C (TWI de hardware) ----------------------------------------------
  barramentoI2C() {
    const s = this, twi = this.twi, cpu = this.cpu;
    const sda = this.circ.no('placa:A4'), scl = this.circ.no('placa:A5');
    let alvos = [];
    const em = (bits, fn) => cpu.addClockEvent(fn, Math.max(1, Math.round((bits * F) / twi.sclFrequency)));
    const espera = fn => {
      if (sda.v > 0.55 * s.vcc && scl.v > 0.55 * s.vcc) return fn();
      if (s.t() > 0.05) s.avisar('i2c', 'erro', 'Barramento I2C preso em LOW (SDA/SCL em curto ou sem pull-up): o Wire trava aqui na placa real.');
      cpu.addClockEvent(() => espera(fn), 1600);
    };
    return {
      start() { em(1, () => espera(() => twi.completeStart())); },
      stop() { alvos.forEach(a => a.fim?.()); alvos = []; em(1, () => twi.completeStop()); },
      connectToSlave(end, escrita) {
        alvos.forEach(a => a.fim?.());
        alvos = s.i2c.filter(d => d.sda === sda && d.scl === scl && d.endereco() === end && d.vivo());
        if (alvos.length > 1) s.avisar('i2cdup', 'alerta', `Dois dispositivos I2C no mesmo endereço 0x${end.toString(16)}.`);
        alvos.forEach(a => a.inicio?.(escrita));
        em(9, () => twi.completeConnect(alvos.length > 0));
      },
      writeByte(b) { alvos.forEach(a => a.escrever(b)); em(9, () => twi.completeWrite(alvos.length > 0)); },
      readByte() { const v = alvos.reduce((x, a) => x & (a.ler?.() ?? 0xff), 0xff); em(9, () => twi.completeRead(v)); },
    };
  }

  // ---- Interface com a tela ----------------------------------------------
  entrada(id, valor) { this.comps.get(id)?.vivo.entrada?.(valor); this.circ.resolver(); }
  mudar(id, props) { this.comps.get(id)?.vivo.mudar?.(props); this.circ.resolver(); }
  osciloscopio(terminais) {
    this.osc = terminais.map((t, n) => ({ n, no: this.circ.no(t), v: NaN }));
    this.amostras = [];
    for (const o of this.osc) { o.v = o.no.v; this.amostras.push(o.n, this.t(), o.v); }
  }
  quadro() {
    const t = this.t(), dt = t - (this.tQuadro ?? 0);
    this.tQuadro = t;
    for (const il of this.circ.ilhas) this.circ.avancar(il);
    this.circ.resolver();
    const comps = {};
    for (const [id, { vivo }] of this.comps) if (vivo.quadro) comps[id] = vivo.quadro(dt);
    const p13 = this.pinos[13].no;
    const L = this.ledL ? this.ledL.q / dt / 0.0032 : p13.fixo ? p13.v / 5 : p13.q / dt / this.vcc;
    const nos = {};
    for (const [t0, n] of this.circ.nos) nos[t0] = n.fixo ? n.v : dt > 0 ? n.q / dt : n.v;
    for (const n of this.circ.nos.values()) n.q = 0;
    for (const e of this.circ.els) e.q = 0;
    const q = {
      t, comps, nos, L: this.morta === 'wdt' ? (t * 8) % 1 > 0.5 ? 1 : 0 : Math.min(1, L || 0),
      tx: this.txN, rx: this.rxN, serial: this.serialTx, osc: this.amostras, morta: this.morta,
      avisos: [...this.avisos].map(([k, a]) => ({ k, ...a })), i5: this.i5 || 0,
      ramLivre: this.temRam ? this.spMin - this.fimBss : null, baud: this.usart.txEnable ? this.usart.baudRate : 0,
    };
    this.serialTx = []; this.amostras = [];
    return q;
  }
}

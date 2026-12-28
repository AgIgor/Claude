// Caminho rápido para as instruções AVR mais frequentes. O resto cai no avrInstruction da avr8js.
// teste/nucleo.test.mjs compara os dois, passo a passo, em programas reais.
import { avrInstruction } from 'avr8js';

const reg5 = o => (o >> 4) & 31, rr5 = o => (o & 15) | ((o >> 5) & 16), d4 = o => 16 + ((o >> 4) & 15), k8 = o => (o & 15) | ((o >> 4) & 0xf0);
const duas = o => (o & 0xfc0f) === 0x9000 || (o & 0xfe0c) === 0x940c;

export function decodificar(prog) {
  const N = prog.length, T = new Uint8Array(N), A = new Uint8Array(N), B = new Int16Array(N);
  const p = (k, t, a, b) => { T[k] = t; A[k] = a; B[k] = b; };
  for (let k = 0; k < N; k++) {
    const o = prog[k], h = o >> 12, m = o & 0xfc00;
    if (h === 0xe) p(k, 1, d4(o), k8(o));
    else if (m === 0x2c00) p(k, 2, reg5(o), rr5(o));
    else if ((o & 0xff00) === 0x0100) p(k, 3, ((o >> 4) & 15) * 2, (o & 15) * 2);
    else if (m === 0x0c00) p(k, 4, reg5(o), rr5(o)); else if (m === 0x1c00) p(k, 5, reg5(o), rr5(o));
    else if (m === 0x1800) p(k, 6, reg5(o), rr5(o)); else if (m === 0x0800) p(k, 7, reg5(o), rr5(o));
    else if (h === 5) p(k, 8, d4(o), k8(o)); else if (h === 4) p(k, 9, d4(o), k8(o));
    else if (m === 0x1400) p(k, 10, reg5(o), rr5(o)); else if (m === 0x0400) p(k, 11, reg5(o), rr5(o));
    else if (h === 3) p(k, 12, d4(o), k8(o));
    else if (m === 0x2000) p(k, 13, reg5(o), rr5(o)); else if (m === 0x2800) p(k, 14, reg5(o), rr5(o)); else if (m === 0x2400) p(k, 15, reg5(o), rr5(o));
    else if (h === 7) p(k, 16, d4(o), k8(o)); else if (h === 6) p(k, 17, d4(o), k8(o));
    else if ((o & 0xff00) === 0x9600) p(k, 18, 24 + ((o >> 4) & 3) * 2, (o & 15) | ((o >> 2) & 0x30));
    else if ((o & 0xff00) === 0x9700) p(k, 19, 24 + ((o >> 4) & 3) * 2, (o & 15) | ((o >> 2) & 0x30));
    else if (m === 0xf000) p(k, 20, 1 << (o & 7), ((o >> 3) & 127) - (o & 0x200 ? 128 : 0));
    else if (m === 0xf400) p(k, 21, 1 << (o & 7), ((o >> 3) & 127) - (o & 0x200 ? 128 : 0));
    else if (h === 0xc) p(k, 22, 0, (o & 0xfff) - (o & 0x800 ? 4096 : 0));
    else if ((o & 0xf800) === 0xb000) p(k, 23, reg5(o), 32 + ((o & 15) | ((o >> 5) & 0x30)));
    else if ((o & 0xf800) === 0xb800) p(k, 24, reg5(o), 32 + ((o & 15) | ((o >> 5) & 0x30)));
    else if ((o & 0xfe0f) === 0x9000) p(k, 25, reg5(o), 0); else if ((o & 0xfe0f) === 0x9200) p(k, 26, reg5(o), 0);
    else if ((o & 0xfe0f) === 0x920f) p(k, 27, reg5(o), 0); else if ((o & 0xfe0f) === 0x900f) p(k, 28, reg5(o), 0);
    else if (o === 0x9508) p(k, 29, 0, 0); else if (h === 0xd) p(k, 30, 0, (o & 0xfff) - (o & 0x800 ? 4096 : 0));
    else if ((o & 0xfe0e) === 0x940e) p(k, 31, 0, 0);
    else if ((o & 0xd200) === 0x8000) p(k, 32 + (o & 8 ? 0 : 1), reg5(o), (o & 7) | ((o >> 7) & 0x18) | ((o >> 8) & 0x20));
    else if ((o & 0xd200) === 0x8200) p(k, 34 + (o & 8 ? 0 : 1), reg5(o), (o & 7) | ((o >> 7) & 0x18) | ((o >> 8) & 0x20));
    else if (m === 0x1000) p(k, 36, reg5(o), rr5(o));
    else if ((o & 0xfe08) === 0xfc00) p(k, 37, reg5(o), 1 << (o & 7)); else if ((o & 0xfe08) === 0xfe00) p(k, 38, reg5(o), 1 << (o & 7));
    else if ((o & 0xfe0f) === 0x940a) p(k, 39, reg5(o), 0); else if ((o & 0xfe0f) === 0x9406) p(k, 40, reg5(o), 0); else if ((o & 0xfe0f) === 0x9407) p(k, 41, reg5(o), 0);
  }
  return { T, A, B };
}

const ZN = r => (r === 0 ? 2 : 0) | (r & 0x80 ? 4 : 0);
const sinal = f => f | (((f >> 2) ^ (f >> 3)) & 1) << 4;
const soma = (a, b, r) => { const c = (a & b) | (b & ~r) | (~r & a); return sinal(ZN(r) | ((c >> 7) & 1) | (((a & b & ~r) | (~a & ~b & r)) & 0x80 ? 8 : 0)) | (c & 8 ? 32 : 0); };
const sub = (a, b, r) => { const c = (~a & b) | (b & r) | (r & ~a); return sinal(ZN(r) | ((c >> 7) & 1) | (((a & ~b & ~r) | (~a & b & r)) & 0x80 ? 8 : 0)) | (c & 8 ? 32 : 0); };

export function passo(cpu, dec) {
  const d = cpu.data, pc = cpu.pc, a = dec.A[pc], b = dec.B[pc];
  let r, x, f;
  switch (dec.T[pc]) {
    case 1: d[a] = b; break;
    case 2: d[a] = d[b]; break;
    case 3: d[a] = d[b]; d[a + 1] = d[b + 1]; break;
    case 4: r = (d[a] + d[b]) & 255; f = soma(d[a], d[b], r); d[95] = (d[95] & 0xc0) | f; d[a] = r; break;
    case 5: r = (d[a] + d[b] + (d[95] & 1)) & 255; f = soma(d[a], d[b], r); d[95] = (d[95] & 0xc0) | f; d[a] = r; break;
    case 6: r = (d[a] - d[b]) & 255; d[95] = (d[95] & 0xc0) | sub(d[a], d[b], r); d[a] = r; break;
    case 7: r = (d[a] - d[b] - (d[95] & 1)) & 255; f = sub(d[a], d[b], r); if (!(d[95] & 2)) f &= ~2; d[95] = (d[95] & 0xc0) | f; d[a] = r; break;
    case 8: r = (d[a] - b) & 255; d[95] = (d[95] & 0xc0) | sub(d[a], b, r); d[a] = r; break;
    case 9: r = (d[a] - b - (d[95] & 1)) & 255; f = sub(d[a], b, r); if (!(d[95] & 2)) f &= ~2; d[95] = (d[95] & 0xc0) | f; d[a] = r; break;
    case 10: r = (d[a] - d[b]) & 255; d[95] = (d[95] & 0xc0) | sub(d[a], d[b], r); break;
    case 11: r = (d[a] - d[b] - (d[95] & 1)) & 255; f = sub(d[a], d[b], r); if (!(d[95] & 2)) f &= ~2; d[95] = (d[95] & 0xc0) | f; break;
    case 12: r = (d[a] - b) & 255; d[95] = (d[95] & 0xc0) | sub(d[a], b, r); break;
    case 13: r = d[a] = d[a] & d[b]; d[95] = (d[95] & 0xe1) | sinal(ZN(r)); break;
    case 14: r = d[a] = d[a] | d[b]; d[95] = (d[95] & 0xe1) | sinal(ZN(r)); break;
    case 15: r = d[a] = d[a] ^ d[b]; d[95] = (d[95] & 0xe1) | sinal(ZN(r)); break;
    case 16: r = d[a] = d[a] & b; d[95] = (d[95] & 0xe1) | sinal(ZN(r)); break;
    case 17: r = d[a] = d[a] | b; d[95] = (d[95] & 0xe1) | sinal(ZN(r)); break;
    case 18: x = d[a] | (d[a + 1] << 8); r = (x + b) & 0xffff; d[a] = r; d[a + 1] = r >> 8;
      d[95] = (d[95] & 0xe0) | sinal((r === 0 ? 2 : 0) | (r & 0x8000 ? 4 : 0) | (~x & r & 0x8000 ? 8 : 0) | (~r & x & 0x8000 ? 1 : 0)); cpu.cycles++; break;
    case 19: x = d[a] | (d[a + 1] << 8); r = (x - b) & 0xffff; d[a] = r; d[a + 1] = r >> 8;
      d[95] = (d[95] & 0xe0) | sinal((r === 0 ? 2 : 0) | (r & 0x8000 ? 4 : 0) | (x & ~r & 0x8000 ? 8 : 0) | (r & ~x & 0x8000 ? 1 : 0)); cpu.cycles++; break;
    case 20: if (d[95] & a) { cpu.pc = pc + b; cpu.cycles++; } break;
    case 21: if (!(d[95] & a)) { cpu.pc = pc + b; cpu.cycles++; } break;
    case 22: cpu.pc = pc + b; cpu.cycles++; break;
    case 23: d[a] = cpu.readData(b); break;
    case 24: cpu.writeData(b, d[a]); break;
    case 25: cpu.cycles++; x = cpu.progMem[pc + 1]; d[a] = x < 32 ? d[x] : cpu.readData(x); cpu.pc++; break;
    case 26: x = cpu.progMem[pc + 1]; cpu.writeData(x, d[a]); cpu.pc++; cpu.cycles++; break;
    case 27: x = d[93] | (d[94] << 8); d[x] = d[a]; x--; d[93] = x; d[94] = x >> 8; cpu.cycles++; break;
    case 28: x = (d[93] | (d[94] << 8)) + 1; d[93] = x; d[94] = x >> 8; d[a] = d[x]; cpu.cycles++; break;
    case 29: x = (d[93] | (d[94] << 8)) + 2; d[93] = x; d[94] = x >> 8; cpu.pc = ((d[x - 1] << 8) | d[x]) - 1; cpu.cycles += 3; break;
    case 30: case 31: {
      const longo = dec.T[pc] === 31, volta = pc + (longo ? 2 : 1); x = d[93] | (d[94] << 8);
      d[x] = volta & 255; d[x - 1] = volta >> 8; x -= 2; d[93] = x; d[94] = x >> 8;
      cpu.pc = longo ? cpu.progMem[pc + 1] - 1 : pc + b; cpu.cycles += longo ? 3 : 2; break;
    }
    case 32: cpu.cycles++; d[a] = cpu.readData((d[28] | (d[29] << 8)) + b); break;
    case 33: cpu.cycles++; d[a] = cpu.readData((d[30] | (d[31] << 8)) + b); break;
    case 34: cpu.writeData((d[28] | (d[29] << 8)) + b, d[a]); cpu.cycles++; break;
    case 35: cpu.writeData((d[30] | (d[31] << 8)) + b, d[a]); cpu.cycles++; break;
    case 36: if (d[a] === d[b]) pular(cpu); break;
    case 37: if (!(d[a] & b)) pular(cpu); break;
    case 38: if (d[a] & b) pular(cpu); break;
    case 39: x = d[a]; r = d[a] = x - 1; r &= 255; d[95] = (d[95] & 0xe1) | sinal(ZN(r) | (x === 128 ? 8 : 0)); break;
    case 40: x = d[a]; r = d[a] = x >> 1; f = ZN(r) | (x & 1); f |= ((f >> 2) ^ f) & 1 ? 8 : 0; d[95] = (d[95] & 0xe0) | sinal(f); break;
    case 41: x = d[a]; r = d[a] = (x >> 1) | ((d[95] & 1) << 7); f = ZN(r) | (x & 1); f |= ((f >> 2) ^ f) & 1 ? 8 : 0; d[95] = (d[95] & 0xe0) | sinal(f); break;
    default: avrInstruction(cpu); cpu.pc &= 0x3fff; return;
  }
  cpu.pc = (cpu.pc + 1) & 0x3fff; cpu.cycles++;       // PC de 14 bits: dá a volta, como no chip
}
function pular(cpu) { const n = duas(cpu.progMem[cpu.pc + 1]) ? 2 : 1; cpu.pc += n; cpu.cycles += n; }

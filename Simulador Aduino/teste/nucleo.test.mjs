import test from 'node:test';
import assert from 'node:assert/strict';
import { CPU, avrInstruction } from 'avr8js';
import { decodificar, passo } from '../motor/nucleo.js';

// Cada opcode de 16 bits, com registradores aleatórios, tem de dar o mesmo resultado que na avr8js.
test('núcleo rápido é idêntico à avr8js em todos os opcodes', () => {
  const prog = new Uint16Array(0x4000), a = new CPU(prog, 2048), b = new CPU(prog, 2048);
  let rapidos = 0;
  for (let op = 0; op < 65536; op++) for (let v = 0; v < 6; v++) {
    prog[100] = op; prog[101] = v % 2 ? 0x940e : 0x0100 + ((op * 7) % 2000); prog[102] = 0x0234;
    const dec = op === 0 && v === 0 ? null : decodificarUm(prog, 100);
    if (!dec || !dec.T[100]) continue;
    if ([25, 26, 31].includes(dec.T[100])) prog[101] = 0x100 + ((op * 7 + v) % 2000);   // aqui é endereço, não instrução
    rapidos++;
    for (let k = 0; k < 96; k++) a.data[k] = Math.random() * 256;
    for (let k = 26; k < 32; k += 2) { a.data[k + 1] = 1 + Math.random() * 6; }
    if (v === 5) for (let k = 0; k < 26; k++) a.data[k] = [0, 1, 127, 128, 255][(Math.random() * 5) | 0];
    a.data[93] = 0x80; a.data[94] = 5;
    for (let k = 0x500; k < 0x600; k++) a.data[k] = Math.random() * 256;
    b.data.set(a.data); a.pc = b.pc = 100; a.cycles = b.cycles = 0;
    // SBC/SBCI/CPC com 0x00 - 0xFF - C: o resultado de 8 bits é 0 e mantém Z (datasheet); a avr8js zera Z.
    const t = dec.T[100], sub = t === 9 ? dec.B[100] : a.data[dec.B[100]];
    const cpc = (t === 7 || t === 9 || t === 11) && a.data[dec.A[100]] === 0 && sub === 255 && a.data[95] & 1;
    avrInstruction(a); passo(b, dec);
    if (cpc) { a.data[95] &= ~2; b.data[95] &= ~2; }
    // Flag H: a avr8js olha o bit 0 em vez do 3 (o datasheet manda bit 3). Aqui conferimos o resto.
    a.data[95] &= ~32; b.data[95] &= ~32;
    if ((a.pc & 0x3fff) !== b.pc || a.cycles !== b.cycles || Buffer.compare(a.data, b.data)) {
      const k = a.data.findIndex((x, i) => x !== b.data[i]);
      assert.fail(`opcode ${op.toString(16)} tipo ${dec.T[100]}: pc ${a.pc}/${b.pc} ciclos ${a.cycles}/${b.cycles} dado[${k}] ${a.data[k]}/${b.data[k]}`);
    }
  }
  assert.ok(rapidos > 200000, 'cobertura ' + rapidos);
});
function decodificarUm(prog, pc) {
  const d = decodificar(prog.subarray(pc, pc + 1));
  const T = [], A = [], B = []; T[pc] = d.T[0]; A[pc] = d.A[0]; B[pc] = d.B[0];
  return { T, A, B };
}

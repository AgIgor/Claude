import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile, writeFile } from 'node:fs/promises';
import { Simulacao, F } from '../motor/placa.js';
import { compilarSketch, compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';

export const comp = async (nome, codigo, placa = 'uno', libs = []) => {
  const arq = new URL('../.build/cache-' + createHash('sha1').update(JSON.stringify([codigo, placa, libs])).digest('hex') + '.json', import.meta.url);
  try { return JSON.parse(await readFile(arq, 'utf8')); } catch { /* compila */ }
  const r = await compilarSketch({ codigo, placa, libs, nome: 'teste-' + nome });
  assert.ok(r.ok, r.log); await writeFile(arq, JSON.stringify(r)); return r;
};
export const sim = (r, comps = [], fios = [], extra = {}) => new Simulacao({ hex: r.hex, ramEstatica: r.ram.usado, placa: 'uno', desenho: { comps, fios: fios.map(([de, para]) => ({ de, para })) }, ...extra });
export const roda = (s, seg) => { let tx = ''; const n = Math.round(seg / 0.03); let q; for (let k = 0; k < n; k++) { s.executar(0.03 * F); q = s.quadro(); tx += String.fromCharCode(...q.serial); } return { ...q, tx, a: Object.fromEntries(q.avisos.map(a => [a.k, a])) }; };
export const c = (id, tipo, props = {}) => ({ id, tipo, props });

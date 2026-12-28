import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('NTC + LCD (Nano)', async () => {
  const e = EXEMPLOS['Termômetro NTC com LCD'], r = await comp('lcd', e.codigo, 'nano', e.libs);
  const s = new Simulacao({ hex: r.hex, ramEstatica: r.ram.usado, placa: 'nano', desenho: e });
  let q = roda(s, 2.2);
  assert.match(Buffer.from(q.comps.lcd1.ch).toString('latin1'), /^Temperatura {5}2[45]\.\d\xdfC/); assert.ok(q.comps.lcd1.luz);
  s.mudar('ntc1', { temp: 60 }); q = roda(s, 1.2);
  assert.ok(Math.abs(+q.tx.trim().split('\r\n').pop() - 60) < 0.6, q.tx);
});
test('servo, pot, botão com repique, tone', async () => {
  const e = EXEMPLOS['Botão, potenciômetro e servo'], r = await comp('servo', e.codigo, 'uno', e.libs);
  const s = new Simulacao({ hex: r.hex, ramEstatica: r.ram.usado, placa: 'uno', desenho: e });
  let q = roda(s, 1); assert.ok(Math.abs(q.comps.servo1.ang - 90) < 3, q.comps.servo1.ang);
  s.mudar('pot1', { pos: 100 }); s.entrada('bt1', true); q = roda(s, 1.2);
  assert.ok(q.comps.servo1.ang > 176, q.comps.servo1.ang);
  assert.ok(Math.abs(q.comps.bz1.hz - 880) < 20, q.comps.bz1.hz);
  assert.ok(+q.tx.match(/bordas do botao=(\d+)\r\n$/)[1] > 1, q.tx);
});

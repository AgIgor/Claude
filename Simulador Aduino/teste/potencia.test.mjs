import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('ventoinha: MOSFET, PWM e potência', async () => {
  const e = EXEMPLOS['Ventoinha 12 V com MOSFET e PWM'], r = await comp('fan', `void setup(){pinMode(9,OUTPUT);analogWrite(9,128);} void loop(){}`);
  const f = d => roda(new Simulacao({ hex: r.hex, placa: 'uno', desenho: d }), 3);
  const q = f(e); assert.ok(Math.abs(q.comps.fan1.rot - 0.5) < 0.04, q.comps.fan1.rot); assert.equal(q.avisos.length, 0, JSON.stringify(q.avisos));
  assert.ok(f({ ...e, fios: e.fios.filter(x => !x.de.startsWith('d1')) }).a.fan1d);
  assert.ok(f({ ...e, fios: e.fios.filter(x => x.de !== 'f1:-') }).comps.fan1.rot < 0.05, 'sem GND comum não gira');
  assert.ok(f({ ...e, fios: [...e.fios, { de: 'placa:7', para: 'f1:+' }] }).a.d7, '12 V no pino');
});
test('NPN, relé e RC', async () => {
  const r = await comp('rele', `void setup(){pinMode(4,OUTPUT);pinMode(5,OUTPUT);digitalWrite(5,1);digitalWrite(4,1);Serial.begin(115200);unsigned long t=micros();while(analogRead(A0)<647);Serial.println(micros()-t);} void loop(){}`);
  const q = roda(sim(r, [c('k', 'rele', { ativo: 'HIGH' }), c('l', 'led'), c('r', 'resistor', { ohms: 330 }), c('a', 'resistor', { ohms: 10000 }), c('c', 'capacitor', { uF: 1 }), c('q', 'npn'), c('b', 'resistor', { ohms: 1000 }), c('m', 'motor', { volts: 5, mA: 100 })],
    [['k:VCC', 'placa:5V'], ['k:GND', 'placa:GND.1'], ['k:IN', 'placa:4'], ['k:COM', 'placa:5V'], ['k:NO', 'r:1'], ['r:2', 'l:A'], ['l:C', 'placa:GND.1'],
      ['a:1', 'placa:5'], ['a:2', 'placa:A0'], ['c:1', 'placa:A0'], ['c:2', 'placa:GND.1'], ['b:1', 'placa:4'], ['b:2', 'q:B'], ['q:E', 'placa:GND.1'], ['q:C', 'm:-'], ['m:+', 'placa:5V']]), 3);
  assert.ok(q.comps.k.on && q.comps.l.b > 0.5); assert.ok(Math.abs(+q.tx - 10000) < 400, q.tx); assert.ok(q.comps.m.rot > 0.9, q.comps.m.rot);
});

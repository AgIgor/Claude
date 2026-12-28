import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('pisca: tempo, corrente do LED e aviso sem resistor', async () => {
  const r = await comp('pisca', EXEMPLOS['Pisca LED'].codigo);
  const e = EXEMPLOS['Pisca LED'];
  const s = new Simulacao({ hex: r.hex, ramEstatica: r.ram.usado, placa: 'uno', desenho: e });
  const q = roda(s, 2.4);
  assert.match(q.tx, /^ligado\r\ndesligado\r\nligado\r\n/);
  assert.equal(q.avisos.length, 0, JSON.stringify(q.avisos));
  s.osciloscopio(['r1:2']); s.executar(1.1 * F);
  const s2 = sim(r, [c('l', 'led')], [['placa:13', 'l:A'], ['l:C', 'placa:GND.1']]);
  const q2 = roda(s2, 0.3);
  assert.ok(q2.a.p13 && q2.a.li, JSON.stringify(q2.avisos));
  // 5 V, 25 Ω do pino, 220 Ω, LED 1,8 V + 12 Ω => 12,45 mA
  const s3 = new Simulacao({ hex: r.hex, placa: 'uno', desenho: e }); s3.executar(0.2 * F);
  const i = s3.pinos[13].drv.ic; assert.ok(Math.abs(i + 0.01245) < 1e-4, 'i=' + i);
});
test('ADC: divisor, impedância alta, pino solto, AREF interna', async () => {
  const r = await comp('adc', `void setup(){Serial.begin(115200);} void loop(){for(int k=0;k<4;k++){Serial.print(analogRead(A0+k));Serial.print(' ');}Serial.println();delay(20);}`);
  const s = sim(r, [c('a', 'resistor', { ohms: 1000 }), c('b', 'resistor', { ohms: 3000 }), c('x', 'resistor', { ohms: 1e6 }), c('y', 'resistor', { ohms: 1e6 })],
    [['a:1', 'placa:5V'], ['a:2', 'placa:A0'], ['b:1', 'placa:A0'], ['b:2', 'placa:GND.1'], ['placa:A1', 'placa:3.3V'], ['x:1', 'placa:5V'], ['x:2', 'placa:A2'], ['y:1', 'placa:A2'], ['y:2', 'placa:GND.1']]);
  const q = roda(s, 1);
  const l = q.tx.trim().split('\r\n').slice(2, -1).map(x => x.trim().split(' ').map(Number));
  for (const x of l) { assert.ok(Math.abs(x[0] - 768) <= 2, x); assert.ok(Math.abs(x[1] - 675) <= 2, x); }
  assert.ok(q.a.adc2); assert.ok(new Set(l.map(x => x[3])).size > 5, 'pino solto devia variar');
});
test('serial: eco e velocidade errada', async () => {
  const r = await comp('eco', `void setup(){Serial.begin(9600);} void loop(){if(Serial.available())Serial.write(Serial.read()+1);}`);
  const s = sim(r); s.baud = 9600; roda(s, 0.1); s.enviarSerial([65, 66, 67]);
  assert.equal(roda(s, 0.2).tx, 'BCD');
  s.baud = 115200; s.enviarSerial([65]); assert.notEqual(roda(s, 0.2).tx, 'B');
});

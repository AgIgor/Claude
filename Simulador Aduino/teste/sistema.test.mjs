import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('EEPROM, watchdog, sono e curto', async () => {
  const r = await comp('wdt', `#include <avr/wdt.h>
#include <avr/sleep.h>
#include <EEPROM.h>
ISR(WDT_vect){} void setup(){byte m=MCUSR;MCUSR=0;wdt_disable();Serial.begin(115200);byte n=EEPROM.read(0);EEPROM.write(0,n+1);Serial.print(n);Serial.print(' ');unsigned long t=millis();
cli();WDTCSR=_BV(WDCE)|_BV(WDE);WDTCSR=_BV(WDIE)|_BV(WDP2)|_BV(WDP1);sei();set_sleep_mode(SLEEP_MODE_PWR_DOWN);Serial.flush();sleep_mode();wdt_disable();Serial.println(millis()-t<50);Serial.flush();wdt_enable(WDTO_250MS);while(1);} void loop(){}`);
  const ee = new Uint8Array(1024).fill(255); ee[0] = 7;
  const s = sim(r, [], [], { eeprom: ee }), q = roda(s, 3.72);
  assert.match(q.tx, /^7 1\r\n8 1\r\n9 1\r\n/); assert.ok(q.a.wdt); assert.ok(s.ee.memory[0] <= 11, 'dormiu ~1 s por ciclo: ' + s.ee.memory[0]);
  assert.equal(roda(sim(r, [], [['placa:5V', 'placa:GND.1']]), 0.1).morta, 'curto');
});
test('projeto real do usuário (dois NTC)', async () => {
  const dir = new URL('../../Arduino NTC 2,7K/', import.meta.url);
  const { fileURLToPath } = await import('node:url'); const { existsSync } = await import('node:fs');
  const d = fileURLToPath(dir).replace(/[\\/]$/, ''); if (!existsSync(d)) return;
  const r = await compilarProjeto({ dir: d, env: 'nano' }); assert.ok(r.ok, r.log);
  const q = roda(sim(r, [c('n', 'ntc', { r25: 2700, temp: 31 }), c('a', 'resistor', { ohms: 5100 })], [['n:1', 'placa:2'], ['n:2', 'placa:A2'], ['a:1', 'placa:A2'], ['a:2', 'placa:GND.1']], { placa: r.placa }), 1.5);
  const m = q.tx.match(/A: \S+ +\S+ ohm +(\S+) C/); assert.ok(m && Math.abs(m[1] - 31) < 0.4, q.tx);
});

import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('DHT22 e HC-SR04', async () => {
  const r = await comp('dht', `#include <DHT.h>
DHT d(4, DHT22); void setup(){Serial.begin(115200);d.begin();pinMode(6,OUTPUT);} void loop(){delay(2100);Serial.print(d.readTemperature());Serial.print(' ');Serial.print(d.readHumidity());Serial.print(' ');digitalWrite(6,1);delayMicroseconds(10);digitalWrite(6,0);Serial.println(pulseIn(7,HIGH)/58.3);}`, 'uno', ['adafruit/DHT sensor library', 'adafruit/Adafruit Unified Sensor']);
  const s = sim(r, [c('d', 'dht22', { temp: -7.5, umid: 63.2 }), c('h', 'hcsr04', { cm: 123 })], [['d:VCC', 'placa:5V'], ['d:GND', 'placa:GND.1'], ['d:SDA', 'placa:4'], ['h:VCC', 'placa:5V'], ['h:GND', 'placa:GND.1'], ['h:TRIG', 'placa:6'], ['h:ECHO', 'placa:7']]);
  const m = roda(s, 2.5).tx.match(/^(\S+) (\S+) (\S+)/); assert.ok(m);
  assert.equal(m[1], '-7.50'); assert.equal(m[2], '63.20'); assert.ok(Math.abs(m[3] - 123) < 2, m[3]);
});
test('DS18B20: dois no mesmo fio, e sem pull-up falha', async () => {
  const r = await comp('ds', `#include <DallasTemperature.h>
OneWire o(3); DallasTemperature d(&o); void setup(){Serial.begin(115200);} void loop(){d.begin();Serial.print(d.getDeviceCount());d.requestTemperatures();Serial.print(' ');Serial.print(d.getTempCByIndex(0));Serial.print(' ');Serial.println(d.getTempCByIndex(1));}`, 'uno', ['paulstoffregen/OneWire', 'milesburton/DallasTemperature']);
  const cs = [c('s1', 'ds18b20', { temp: 21.5 }), c('s2', 'ds18b20', { temp: -10 })], fs = ['s1', 's2'].flatMap(x => [[x + ':GND', 'placa:GND.1'], [x + ':VDD', 'placa:5V'], [x + ':DQ', 'placa:3']]);
  const q = roda(sim(r, [...cs, c('r', 'resistor', { ohms: 4700 })], [...fs, ['r:1', 'placa:3'], ['r:2', 'placa:5V']]), 1.6);
  const l = q.tx.split('\r\n')[0]; assert.ok(/^2 /.test(l) && l.includes('21.50') && l.includes('-10.00'), q.tx);
  const f = roda(sim(r, cs, fs), 1.6); assert.ok(!f.tx.includes('21.50')); assert.ok(f.a.s1p);
});

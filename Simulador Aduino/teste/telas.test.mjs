import test from 'node:test';
import assert from 'node:assert/strict';
import { Simulacao, F } from '../motor/placa.js';
import { compilarProjeto } from '../compilar.mjs';
import { EXEMPLOS } from '../web/exemplos.js';
import { comp, sim, roda, c } from './comum.mjs';

test('WS2812, OLED e I2C ausente/preso', async () => {
  const r = await comp('oled', `#include <Adafruit_NeoPixel.h>
#include <Wire.h>
#include <U8x8lib.h>
Adafruit_NeoPixel n(4,5); U8X8_SSD1306_128X64_NONAME_HW_I2C u; void setup(){Serial.begin(115200);n.begin();n.setPixelColor(1,255,0,16);n.show();Wire.begin();Wire.beginTransmission(0x50);Serial.println(Wire.endTransmission());u.begin();u.setFont(u8x8_font_chroma48medium8_r);u.drawString(0,0,"H");Serial.println("fim");} void loop(){}`, 'uno', ['adafruit/Adafruit NeoPixel', 'olikraus/U8g2']);
  const cs = [c('w', 'ws2812', { n: 4 }), c('o', 'oled')], fs = [['w:VDD', 'placa:5V'], ['w:VSS', 'placa:GND.1'], ['w:DIN', 'placa:5'], ['o:VIN', 'placa:5V'], ['o:GND', 'placa:GND.1'], ['o:DATA', 'placa:A4'], ['o:CLK', 'placa:A5']];
  const s = sim(r, cs, fs); s.executar(F); const q = s.quadro();
  assert.equal(String.fromCharCode(...q.serial), '2\r\nfim\r\n');
  assert.deepEqual(q.comps.w.cores, [0, 0, 0, 0, 255, 16, 0, 0, 0, 0, 0, 0]);
  assert.ok(q.comps.o.on); assert.deepEqual([...q.comps.o.ram.slice(0, 8)], [0, 126, 8, 8, 8, 8, 126, 0]);
  const p = sim(r, cs, [...fs, ['placa:A4', 'placa:GND.2']]); assert.ok(!roda(p, 0.5).tx.includes('fim')); 
});

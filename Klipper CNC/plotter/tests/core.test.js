// node --test plotter/tests
const test = require('node:test');
const assert = require('node:assert/strict');
const core = require('../web/core.js');

const PPM = 20; // pixels por mm
const OPTS = { ppm: PPM, pen: 0.5, overlap: 0.2 };
const GCODE = { ppm: PPM, penDown: -0.5, penUp: 1.5, drawFeed: 1200, travelFeed: 3000, zFeed: 600 };

function canvas(wMm, hMm) {
  const w = wMm * PPM, h = hMm * PPM;
  return { w, h, mask: new Uint8Array(w * h) };
}
function rect(c, x0, y0, x1, y1) {
  for (let y = Math.round(y0 * PPM); y < Math.round(y1 * PPM); y++)
    for (let x = Math.round(x0 * PPM); x < Math.round(x1 * PPM); x++) c.mask[y * c.w + x] = 1;
}
function plan(c) {
  const p = core.planStrokes(c.mask, c.w, c.h, OPTS);
  const o = core.orderStrokes(p.strokes, p.dist, c.w, c.h, OPTS);
  return { ...p, ...o };
}
// menor distancia de um ponto do traco ate o fundo, em mm
function minClearance(p, groups, w) {
  let min = Infinity;
  for (const g of groups) for (const [x, y] of g) {
    const d = p.dist[Math.round(y) * w + Math.round(x)];
    if (d < min) min = d;
  }
  return (min - 0.5) / PPM;
}

test('pad largo: caneta fica dentro do cobre e cobre quase tudo', () => {
  const c = canvas(20, 20);
  rect(c, 5, 5, 15, 10);
  const p = plan(c);
  assert.equal(p.thinStrokes, 0);
  assert.ok(p.coverage > 0.97, `cobertura ${p.coverage}`);
  assert.ok(minClearance(p, p.groups, c.w) >= 0.25 - 0.06, 'a caneta passa da borda');
});

test('furo no meio do pad nao e pintado', () => {
  const c = canvas(20, 20);
  rect(c, 4, 4, 16, 16);
  for (let y = 8 * PPM; y < 12 * PPM; y++) for (let x = 8 * PPM; x < 12 * PPM; x++) c.mask[y * c.w + x] = 0;
  const p = plan(c);
  for (const g of p.groups) for (const [x, y] of g) {
    const inHole = x > 8 * PPM && x < 12 * PPM && y > 8 * PPM && y < 12 * PPM;
    assert.ok(!inHole, 'traco dentro do furo');
  }
});

test('trilha mais fina que a caneta e desenhada pelo meio e avisada', () => {
  const c = canvas(20, 10);
  rect(c, 2, 5, 18, 5.25); // 0,25 mm
  const p = plan(c);
  assert.ok(p.thinStrokes > 0);
  assert.ok(p.coverage > 0.95, `cobertura ${p.coverage}`);
  for (const g of p.groups) for (const [, y] of g) assert.ok(Math.abs(y / PPM - 5.1) < 0.15);
});

test('aneis concentricos sao ligados sem levantar a caneta', () => {
  const c = canvas(20, 20);
  rect(c, 2, 2, 18, 18);
  const p = plan(c);
  assert.ok(p.strokes.length > 10);
  assert.ok(p.groups.length < p.strokes.length / 3, `${p.groups.length} subidas para ${p.strokes.length} tracos`);
});

test('ordenacao percorre menos que a ordem original', () => {
  const c = canvas(60, 40);
  for (let i = 0; i < 6; i++) for (let j = 0; j < 4; j++) rect(c, 3 + i * 9, 3 + j * 9, 6 + i * 9, 6 + j * 9);
  const p = plan(c);
  let naive = 0, prev = [-0.5, c.h - 0.5];
  for (const s of p.strokes) { naive += Math.hypot(s.pts[0][0] - prev[0], s.pts[0][1] - prev[1]); prev = s.pts[0]; }
  assert.ok(p.travel < naive, `${p.travel} >= ${naive}`);
});

test('G-code: origem no canto inferior esquerdo, espelho e cabecalho', () => {
  const c = canvas(20, 10);
  rect(c, 1, 1, 4, 4); // canto superior esquerdo da imagem
  const p = plan(c);
  const normal = core.toGcode(p.groups, c.w, c.h, GCODE);
  assert.match(normal.text, /^; pcb plot\nCNC_JOB_START XMIN=[\d.]+ XMAX=[\d.]+ YMIN=[\d.]+ YMAX=[\d.]+ ZMIN=-0\.5 ZMAX=1\.5 MESH=0\nG0 Z1\.5 F600\n/);
  assert.ok(normal.bounds.xmin > 1 && normal.bounds.xmax < 4);
  assert.ok(normal.bounds.ymin > 6 && normal.bounds.ymax < 9);
  const mirrored = core.toGcode(p.groups, c.w, c.h, { ...GCODE, mirror: true });
  assert.ok(mirrored.bounds.xmin > 16 && mirrored.bounds.xmax < 19);
  assert.ok(normal.text.trimEnd().endsWith('CNC_JOB_END'));
  for (const line of normal.text.split('\n')) {
    if (line.startsWith('G1 X')) assert.match(line, /F1200$/);
    if (line.startsWith('G0 X')) assert.match(line, /F3000$/);
  }
});

test('imagem sem cobre gera erro claro', () => {
  const c = canvas(5, 5);
  assert.throws(() => core.planStrokes(c.mask, c.w, c.h, OPTS), /inverter/);
});

test('mascara: escuro e cobre, transparente e fundo, invertido troca', () => {
  const rgba = new Uint8ClampedArray([0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 0]);
  assert.deepEqual([...core.buildMask(rgba, 3, 1)], [1, 0, 0]);
  assert.deepEqual([...core.buildMask(rgba, 3, 1, { invert: true })], [0, 1, 0]);
});

test('placa de 100 x 80 mm processa em tempo aceitavel', () => {
  const c = canvas(100, 80);
  for (let i = 0; i < 40; i++) rect(c, 2 + (i % 10) * 9.5, 2 + Math.floor(i / 10) * 19, 8 + (i % 10) * 9.5, 8 + Math.floor(i / 10) * 19);
  for (let i = 0; i < 20; i++) rect(c, 2, 10 + i * 3.5, 98, 10.4 + i * 3.5);
  const t0 = Date.now();
  const p = plan(c);
  const g = core.toGcode(p.groups, c.w, c.h, GCODE);
  const ms = Date.now() - t0;
  assert.ok(ms < 20000, `${ms} ms`);
  console.log(`  100x80 mm: ${ms} ms, ${p.strokes.length} tracos, ${p.groups.length} subidas, ` +
    `${Math.round(g.drawn)} mm desenhando, ${g.minutes.toFixed(1)} min, cobertura ${(p.coverage * 100).toFixed(1)}%`);
});

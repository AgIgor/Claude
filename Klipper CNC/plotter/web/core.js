// Nucleo do PCB Caneta: imagem -> tracos de caneta -> G-code para o Klipper.
// Roda no navegador (window.PlotCore) e no Node (require), para os testes.
(function (root, factory) {
  const api = factory();
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.PlotCore = api;
})(typeof self !== 'undefined' ? self : this, function () {
  'use strict';

  const FAR = 1e20;

  // Cobre = pixel opaco e escuro (ou claro, com invert).
  function buildMask(rgba, w, h, { threshold = 128, invert = false } = {}) {
    const mask = new Uint8Array(w * h);
    for (let i = 0; i < w * h; i++) {
      if (rgba[i * 4 + 3] < 128) continue;
      const lum = 0.299 * rgba[i * 4] + 0.587 * rgba[i * 4 + 1] + 0.114 * rgba[i * 4 + 2];
      mask[i] = (lum < threshold) !== invert ? 1 : 0;
    }
    return mask;
  }

  function edt1d(f, n, d, v, z) {
    let k = 0;
    v[0] = 0;
    z[0] = -FAR;
    z[1] = FAR;
    for (let q = 1; q < n; q++) {
      let s = (f[q] + q * q - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]);
      while (s <= z[k]) {
        k--;
        s = (f[q] + q * q - (f[v[k]] + v[k] * v[k])) / (2 * q - 2 * v[k]);
      }
      k++;
      v[k] = q;
      z[k] = s;
      z[k + 1] = FAR;
    }
    k = 0;
    for (let q = 0; q < n; q++) {
      while (z[k + 1] < q) k++;
      const dq = q - v[k];
      d[q] = dq * dq + f[v[k]];
    }
  }

  // Distancia euclidiana de cada pixel marcado ate o pixel nao marcado mais
  // proximo (Felzenszwalb). Fora da imagem conta como nao marcado, a menos
  // que outsideMarked seja true.
  function distanceField(mask, w, h, outsideMarked = false) {
    const W = w + 2, H = h + 2;
    const g = new Float64Array(W * H).fill(outsideMarked ? FAR : 0);
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) g[(y + 1) * W + x + 1] = mask[y * w + x] ? FAR : 0;
    }
    const n = Math.max(W, H);
    const f = new Float64Array(n), d = new Float64Array(n);
    const v = new Int32Array(n), z = new Float64Array(n + 1);
    for (let x = 0; x < W; x++) {
      for (let y = 0; y < H; y++) f[y] = g[y * W + x];
      edt1d(f, H, d, v, z);
      for (let y = 0; y < H; y++) g[y * W + x] = d[y];
    }
    for (let y = 0; y < H; y++) {
      for (let x = 0; x < W; x++) f[x] = g[y * W + x];
      edt1d(f, W, d, v, z);
      for (let x = 0; x < W; x++) g[y * W + x] = d[x];
    }
    const out = new Float32Array(w * h);
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        out[y * w + x] = mask[y * w + x] ? Math.sqrt(g[(y + 1) * W + x + 1]) : 0;
      }
    }
    return out;
  }

  // Curvas de nivel (marching squares) do campo no valor iso.
  // Fora da imagem o campo vale 0, entao toda curva e fechada.
  function contours(field, w, h, iso) {
    const W = w + 2;
    const get = (x, y) => (x < 0 || y < 0 || x >= w || y >= h ? 0 : field[y * w + x]);
    const points = new Map();
    const links = new Map();
    const hEdge = (x, y) => ((y + 1) * W + x + 1) * 2;
    const vEdge = (x, y) => ((y + 1) * W + x + 1) * 2 + 1;

    function point(id, x0, y0, x1, y1) {
      if (points.has(id)) return;
      const a = get(x0, y0), b = get(x1, y1);
      const t = (iso - a) / (b - a);
      points.set(id, [x0 + (x1 - x0) * t, y0 + (y1 - y0) * t]);
    }
    function link(a, b) {
      if (links.has(a)) links.get(a).push(b); else links.set(a, [b]);
      if (links.has(b)) links.get(b).push(a); else links.set(b, [a]);
    }

    for (let y = -1; y < h; y++) {
      for (let x = -1; x < w; x++) {
        const tl = get(x, y), tr = get(x + 1, y), br = get(x + 1, y + 1), bl = get(x, y + 1);
        const c = (tl >= iso ? 8 : 0) | (tr >= iso ? 4 : 0) | (br >= iso ? 2 : 0) | (bl >= iso ? 1 : 0);
        if (c === 0 || c === 15) continue;
        const T = hEdge(x, y), B = hEdge(x, y + 1), L = vEdge(x, y), R = vEdge(x + 1, y);
        const pT = () => point(T, x, y, x + 1, y);
        const pB = () => point(B, x, y + 1, x + 1, y + 1);
        const pL = () => point(L, x, y, x, y + 1);
        const pR = () => point(R, x + 1, y, x + 1, y + 1);
        const centerIn = (tl + tr + br + bl) / 4 >= iso;
        switch (c) {
          case 1: case 14: pL(); pB(); link(L, B); break;
          case 2: case 13: pB(); pR(); link(B, R); break;
          case 3: case 12: pL(); pR(); link(L, R); break;
          case 4: case 11: pT(); pR(); link(T, R); break;
          case 6: case 9: pT(); pB(); link(T, B); break;
          case 7: case 8: pL(); pT(); link(L, T); break;
          case 5:
            pL(); pT(); pB(); pR();
            if (centerIn) { link(L, T); link(B, R); } else { link(T, R); link(L, B); }
            break;
          case 10:
            pL(); pT(); pB(); pR();
            if (centerIn) { link(T, R); link(L, B); } else { link(L, T); link(B, R); }
            break;
        }
      }
    }

    const loops = [];
    const seen = new Set();
    for (const start of links.keys()) {
      if (seen.has(start)) continue;
      const loop = [];
      let prev = -1, cur = start;
      while (!seen.has(cur)) {
        seen.add(cur);
        loop.push(points.get(cur));
        const [a, b] = links.get(cur);
        const next = a !== prev ? a : b;
        prev = cur;
        cur = next;
      }
      loops.push(loop);
    }
    return loops;
  }

  // Ramer-Douglas-Peucker num laco fechado.
  function simplifyLoop(loop, tolerance) {
    if (loop.length < 4) return loop;
    const keep = new Uint8Array(loop.length);
    let far = 0, farDist = -1;
    for (let i = 1; i < loop.length; i++) {
      const dd = (loop[i][0] - loop[0][0]) ** 2 + (loop[i][1] - loop[0][1]) ** 2;
      if (dd > farDist) { farDist = dd; far = i; }
    }
    keep[0] = keep[far] = 1;
    const stack = [[0, far], [far, loop.length]];
    while (stack.length) {
      const [a, b] = stack.pop();
      const p = loop[a], q = loop[b % loop.length];
      const dx = q[0] - p[0], dy = q[1] - p[1];
      const len = Math.hypot(dx, dy) || 1;
      let worst = -1, worstDist = tolerance;
      for (let i = a + 1; i < b; i++) {
        const dist = Math.abs(dy * (loop[i][0] - p[0]) - dx * (loop[i][1] - p[1])) / len;
        if (dist > worstDist) { worstDist = dist; worst = i; }
      }
      if (worst >= 0) {
        keep[worst] = 1;
        stack.push([a, worst], [worst, b]);
      }
    }
    return loop.filter((_, i) => keep[i]);
  }

  function loopLength(loop) {
    let total = 0;
    for (let i = 0; i < loop.length; i++) {
      const p = loop[i], q = loop[(i + 1) % loop.length];
      total += Math.hypot(q[0] - p[0], q[1] - p[1]);
    }
    return total;
  }

  // Marca os pixels por onde a caneta passa (0 = desenhado).
  function rasterize(strokes, w, h) {
    const free = new Uint8Array(w * h).fill(1);
    const mark = (x, y) => {
      const xi = Math.round(x), yi = Math.round(y);
      if (xi >= 0 && yi >= 0 && xi < w && yi < h) free[yi * w + xi] = 0;
    };
    for (const { pts } of strokes) {
      for (let i = 0; i < pts.length; i++) {
        const p = pts[i], q = pts[(i + 1) % pts.length];
        const steps = Math.ceil(Math.hypot(q[0] - p[0], q[1] - p[1]) * 2) || 1;
        for (let s = 0; s <= steps; s++) mark(p[0] + (q[0] - p[0]) * s / steps, p[1] + (q[1] - p[1]) * s / steps);
      }
    }
    return free;
  }

  const THIN_ISO = 1.5;

  // Preenche o cobre com contornos concentricos que mantem a caneta dentro
  // dele. O que a caneta nao alcanca (trilhas mais finas que ela) e desenhado
  // pelo meio, avisando que a tinta passa da borda.
  function planStrokes(mask, w, h, { ppm, pen, overlap = 0.2 }) {
    const radius = (pen / 2) * ppm;
    const step = Math.max(1, pen * (1 - overlap) * ppm);
    const dist = distanceField(mask, w, h);
    let maxDist = 0;
    let copper = 0;
    for (let i = 0; i < w * h; i++) {
      if (dist[i] > maxDist) maxDist = dist[i];
      copper += mask[i];
    }
    if (!copper) throw new Error('nenhum cobre encontrado na imagem (tente inverter as cores)');

    const strokes = [];
    // sobras menores que a caneta (quinas vivas) borrariam para fora do cobre
    const add = (loops, iso, thin) => {
      for (const loop of loops) {
        if (loopLength(loop) < (thin ? 2 * radius : 1)) continue;
        strokes.push({ pts: simplifyLoop(loop, 0.35), iso, thin });
      }
    };
    for (let iso = radius + 0.5; iso <= maxDist; iso += step) add(contours(dist, w, h, iso), iso, false);

    const coverLimit = radius + 0.5;
    let reach = distanceField(rasterize(strokes, w, h), w, h, true);
    const thinField = new Float32Array(w * h);
    for (let i = 0; i < w * h; i++) if (mask[i] && reach[i] > coverLimit) thinField[i] = dist[i];
    const before = strokes.length;
    add(contours(thinField, w, h, THIN_ISO), THIN_ISO, true);
    // so conta como fina a trilha em que a caneta passa da borda do cobre
    let thinStrokes = 0;
    for (const stroke of strokes.slice(before)) {
      stroke.thin = stroke.pts.some(([x, y]) => dist[Math.round(y) * w + Math.round(x)] < coverLimit);
      if (stroke.thin) thinStrokes++;
    }

    if (strokes.length > before) reach = distanceField(rasterize(strokes, w, h), w, h, true);
    let covered = 0;
    for (let i = 0; i < w * h; i++) if (mask[i] && reach[i] <= coverLimit) covered++;

    return { strokes, dist, thinStrokes, coverage: covered / copper };
  }

  // Ordem gulosa pelo inicio mais proximo. Ligacoes curtas que ficam dentro
  // do cobre sao desenhadas sem levantar a caneta.
  function orderStrokes(strokes, dist, w, h, { ppm, pen, start = [-0.5, h - 0.5] }) {
    const cell = Math.max(8, Math.round(2 * ppm));
    const cols = Math.ceil((w + 2) / cell) + 1, rows = Math.ceil((h + 2) / cell) + 1;
    const grid = new Map();
    strokes.forEach((s, si) => s.pts.forEach((p, vi) => {
      const key = Math.floor((p[1] + 1) / cell) * cols + Math.floor((p[0] + 1) / cell);
      if (grid.has(key)) grid.get(key).push(si, vi); else grid.set(key, [si, vi]);
    }));
    const used = new Uint8Array(strokes.length);

    function nearest(x, y) {
      const cx = Math.floor((x + 1) / cell), cy = Math.floor((y + 1) / cell);
      let best = null, bestDist = Infinity;
      for (let ring = 0; ring <= Math.max(cols, rows); ring++) {
        if (best && bestDist <= (ring - 1) * cell) break;
        for (let gy = cy - ring; gy <= cy + ring; gy++) {
          for (let gx = cx - ring; gx <= cx + ring; gx++) {
            if (Math.max(Math.abs(gx - cx), Math.abs(gy - cy)) !== ring) continue;
            if (gx < 0 || gy < 0 || gx >= cols || gy >= rows) continue;
            const list = grid.get(gy * cols + gx);
            if (!list) continue;
            let write = 0;
            for (let i = 0; i < list.length; i += 2) {
              const si = list[i], vi = list[i + 1];
              if (used[si]) continue;
              list[write++] = si;
              list[write++] = vi;
              const p = strokes[si].pts[vi];
              const dd = Math.hypot(p[0] - x, p[1] - y);
              if (dd < bestDist) { bestDist = dd; best = [si, vi]; }
            }
            list.length = write;
          }
        }
      }
      return best && { si: best[0], vi: best[1], dist: bestDist };
    }

    function insideCopper(p, q, minDist) {
      const steps = Math.ceil(Math.hypot(q[0] - p[0], q[1] - p[1]) * 2) || 1;
      for (let s = 0; s <= steps; s++) {
        const x = Math.round(p[0] + (q[0] - p[0]) * s / steps);
        const y = Math.round(p[1] + (q[1] - p[1]) * s / steps);
        if (x < 0 || y < 0 || x >= w || y >= h || dist[y * w + x] < minDist) return false;
      }
      return true;
    }

    const joinLimit = 2 * pen * ppm;
    const groups = [];
    let position = start, lastIso = 0, travel = 0;
    for (let n = 0; n < strokes.length; n++) {
      const found = nearest(position[0], position[1]);
      if (!found) break;
      const stroke = strokes[found.si];
      used[found.si] = 1;
      const pts = stroke.pts.slice(found.vi).concat(stroke.pts.slice(0, found.vi + 1));
      const minDist = Math.min(lastIso, stroke.iso) - 0.5;
      if (groups.length && found.dist <= joinLimit && insideCopper(position, pts[0], minDist)) {
        groups[groups.length - 1].push(...pts);
      } else {
        travel += found.dist;
        groups.push(pts);
      }
      position = pts[pts.length - 1];
      lastIso = stroke.iso;
    }
    return { groups, travel };
  }

  function num(value) {
    const text = value.toFixed(3).replace(/\.?0+$/, '');
    return text === '-0' || text === '' ? '0' : text;
  }

  // G-code no dialeto do modo CNC: Z0 e a ponta encostando no cobre.
  function toGcode(groups, w, h, opts) {
    const { ppm, mirror = false, penDown, penUp, drawFeed, travelFeed, zFeed, name = '' } = opts;
    const widthMm = w / ppm;
    const toMm = ([x, y]) => {
      const X = (x + 0.5) / ppm;
      return [mirror ? widthMm - X : X, (h - 0.5 - y) / ppm];
    };
    let xmin = Infinity, xmax = -Infinity, ymin = Infinity, ymax = -Infinity;
    let drawn = 0, travel = 0, prev = [0, 0];
    const body = [];
    for (const group of groups) {
      const pts = group.map(toMm);
      travel += Math.hypot(pts[0][0] - prev[0], pts[0][1] - prev[1]);
      body.push(`G0 X${num(pts[0][0])} Y${num(pts[0][1])} F${num(travelFeed)}`);
      body.push(`G1 Z${num(penDown)} F${num(zFeed)}`);
      for (let i = 1; i < pts.length; i++) {
        drawn += Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
        body.push(`G1 X${num(pts[i][0])} Y${num(pts[i][1])} F${num(drawFeed)}`);
      }
      body.push(`G0 Z${num(penUp)} F${num(zFeed)}`);
      for (const [x, y] of pts) {
        if (x < xmin) xmin = x;
        if (x > xmax) xmax = x;
        if (y < ymin) ymin = y;
        if (y > ymax) ymax = y;
      }
      prev = pts[pts.length - 1];
    }
    const minutes = drawn / drawFeed + travel / travelFeed + groups.length * 2 * (penUp - penDown) / zFeed;
    const text = [
      `; pcb plot ${name}`.trim(),
      `CNC_JOB_START XMIN=${num(xmin)} XMAX=${num(xmax)} YMIN=${num(ymin)} YMAX=${num(ymax)}` +
        ` ZMIN=${num(penDown)} ZMAX=${num(penUp)} MESH=0`,
      `G0 Z${num(penUp)} F${num(zFeed)}`,
      ...body,
      'CNC_JOB_END',
      '',
    ].join('\n');
    return { text, bounds: { xmin, xmax, ymin, ymax }, drawn, travel, minutes, lifts: groups.length };
  }

  return { buildMask, distanceField, contours, simplifyLoop, planStrokes, orderStrokes, toGcode };
});

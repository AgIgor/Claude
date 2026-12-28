// Solver elétrico: análise nodal por ilhas. Cada elemento é linearizado como
// i(a→b) = g·(va−vb) + i0. Diodos e transistores ajustam g/i0 até convergir.
const GMIN = 1e-9;
export const ABERTO = 1e-10;

export class Circuito {
  constructor(agora) {
    this.agora = agora;          // () => tempo em segundos
    this.pai = new Map();        // união de terminais ligados por fio
    this.fixos = new Map();      // terminal -> tensão fixa
    this.els = [];
    this.fila = [];
    this.resolvendo = false;
    this.aoEstourar = null;
    this.aoResolver = null;
  }
  raiz(t) {
    let p = this.pai.get(t);
    if (p === undefined) { this.pai.set(t, t); return t; }
    while (p !== t) { t = p; p = this.pai.get(t); }
    return t;
  }
  ligar(a, b) { this.pai.set(this.raiz(a), this.raiz(b)); }
  fixar(t, v) { this.fixos.set(t, v); }

  // Depois de ligar/fixar tudo. Devolve lista de conflitos entre trilhos.
  criarNos() {
    this.nos = new Map();
    const conflitos = [];
    for (const [t, v] of this.fixos) {
      const n = this.no(t);
      if (n.fixo && Math.abs(n.v - v) > 1e-6) conflitos.push([n.nome, t]);
      if (!n.fixo) { n.fixo = true; n.v = v; n.nome = t; }
    }
    return conflitos;
  }
  no(t) {
    const r = this.raiz(t);
    let n = this.nos.get(r);
    if (!n) {
      n = { nome: t, v: 0, q: 0, fixo: false, ilha: null, idx: -1, ouvintes: [], flutua: false, els: 0 };
      this.nos.set(r, n);
    }
    return n;
  }
  add(el) {
    el.g ??= ABERTO; el.i ??= 0; el.q = 0; el.pico = 0; el.ic = 0;
    this.els.push(el);
    el.a.els++; el.b.els++;
    return el;
  }
  // Separa em ilhas independentes (os nós fixos isolam uma da outra).
  montar() {
    const p = new Map();
    const f = n => { while (p.get(n) !== n) n = p.get(n); return n; };
    for (const n of this.nos.values()) if (!n.fixo) p.set(n, n);
    const livres = el => [el.a, el.b, ...(el.ctl || [])].filter(n => !n.fixo);
    for (const el of this.els) {
      const l = livres(el);
      for (let k = 1; k < l.length; k++) p.set(f(l[0]), f(l[k]));
    }
    const ilhas = new Map();
    const nova = () => ({ nos: [], els: [], vars: [], naoLin: [], caps: [], medidos: [], cache: new Map(), sol: null, t: this.agora(), suja: false });
    for (const n of p.keys()) {
      const r = f(n);
      if (!ilhas.has(r)) ilhas.set(r, nova());
      const il = ilhas.get(r);
      n.ilha = il; n.idx = il.nos.length; il.nos.push(n);
    }
    this.ilhas = [...ilhas.values()];
    for (const el of this.els) {
      const l = livres(el);
      let il;
      if (l.length) il = l[0].ilha; else { il = nova(); this.ilhas.push(il); }
      el.ilha = il; il.els.push(el);
      if (el.cap) il.caps.push(el);
      else if (el.ajustar) il.naoLin.push(el);
      else il.vars.push(el);
      if (el.medir) il.medidos.push(el);
    }
    this.comCap = this.ilhas.filter(i => i.caps.length);
    for (const il of this.ilhas) this.sujar(il);
    this.resolver();
  }
  // Muda um elemento em tempo de execução.
  definir(el, g, i = 0) {
    if (el.g === g && el.i === i) return;
    const il = el.ilha;
    if (!il) { el.g = g; el.i = i; return; }
    this.avancar(il);
    el.g = g; el.i = i;
    this.sujar(il);
  }
  sujar(il) { if (!il.suja) { il.suja = true; this.fila.push(il); } }
  limparCache() { for (const il of this.ilhas) { il.cache.clear(); this.avancar(il); this.sujar(il); } }

  // Integra medições até agora e, se houver capacitor, dá um passo no tempo.
  avancar(il) {
    const t = this.agora(), dt = t - il.t;
    if (dt <= 0) return;
    this.integrar(il, dt);
    il.t = t;
    if (il.caps.length) { this.calcular(il, dt); this.avisarOuvintes(il); }
  }
  integrar(il, dt) {
    for (const n of il.nos) n.q += n.v * dt;
    for (const e of il.medidos) e.q += e.ic * dt;
  }
  passoCaps() { for (const il of this.comCap) this.avancar(il); this.resolver(); }

  resolver() {
    if (this.resolvendo) return;
    this.resolvendo = true;
    let voltas = 0;
    while (this.fila.length) {
      const il = this.fila.shift();
      il.suja = false;
      this.calcular(il, 1e-7);
      this.avisarOuvintes(il);
      if (++voltas > 2000) { this.fila.forEach(i => { i.suja = false; }); this.fila.length = 0; this.aoEstourar?.(); break; }
    }
    this.resolvendo = false;
  }
  avisarOuvintes(il) {
    for (const n of il.nos) for (const o of n.ouvintes) this.testar(o, n);
    this.aoResolver?.(il);
  }
  testar(o, n) {
    const nv = o.nivel ? n.v > o.vil : n.v >= o.vih;
    if (nv !== o.nivel || n.flutua !== o.flutua) { o.nivel = nv; o.flutua = n.flutua; o.cb(nv, n.flutua); }
  }
  ouvir(n, cb, vih = 2.6, vil = 2.1) {
    const o = { cb, vih, vil, nivel: false, flutua: false };
    n.ouvintes.push(o);
    if (n.fixo) o.nivel = n.v >= vih;
    return o;
  }

  calcular(il, dt) {
    let chave = null;
    if (!il.caps.length) {
      chave = '';
      for (const e of il.vars) chave += e.g + ',' + e.i + ';';
      const s = il.cache.get(chave);
      if (s) return this.aplicar(il, s);
    }
    for (const c of il.caps) { c.g = c.cap / dt; c.i = -c.g * c.vc; }
    const N = il.nos.length;
    const v = new Float64Array(N);
    const V = n => (n.fixo ? n.v : v[n.idx]);
    for (let it = 0; it < 300; it++) {
      const m = this.matriz(il);
      eliminar(m, N);
      for (let k = 0; k < N; k++) v[k] = m[k][N];
      if (!il.naoLin.length) break;
      let mudou = false, trocas = 0;
      for (const e of il.naoLin) {
        const r = e.ajustar(V, it > 30 && trocas > 0);
        if (r) { mudou = true; trocas++; }
      }
      if (!mudou) break;
    }
    // Quais nós têm caminho condutor até um nó fixo (senão, flutuam).
    const ok = new Uint8Array(N);
    const cond = n => n.fixo || ok[n.idx] === 1;
    for (let mudou = true; mudou;) {
      mudou = false;
      for (const e of il.els) if (e.g > 1e-7 && cond(e.a) !== cond(e.b)) {
        ok[(cond(e.a) ? e.b : e.a).idx] = 1; mudou = true;
      }
    }
    const s = { v, ok, nl: il.naoLin.map(e => [e.g, e.i]), rth: [] };
    if (chave !== null) { if (il.cache.size > 256) il.cache.clear(); il.cache.set(chave, s); }
    this.aplicar(il, s);
    for (const c of il.caps) c.vc = c.a.v - c.b.v;
  }
  aplicar(il, s) {
    if (il.sol === s) return;
    il.sol = s;
    for (const n of il.nos) { n.v = s.v[n.idx]; n.flutua = !s.ok[n.idx]; }
    il.naoLin.forEach((e, k) => { [e.g, e.i] = s.nl[k]; });
    for (const e of il.medidos) {
      e.ic = e.g * (e.a.v - e.b.v) + e.i;
      if (Math.abs(e.ic) > Math.abs(e.pico)) e.pico = e.ic;
    }
  }
  matriz(il) {
    const N = il.nos.length;
    const m = Array.from({ length: N }, (_, k) => { const l = new Float64Array(N + 1); l[k] = GMIN; return l; });
    for (const e of il.els) {
      const { a, b, g, i } = e;
      if (!a.fixo) { const r = m[a.idx]; r[a.idx] += g; r[N] -= i; if (b.fixo) r[N] += g * b.v; else r[b.idx] -= g; }
      if (!b.fixo) { const r = m[b.idx]; r[b.idx] += g; r[N] += i; if (a.fixo) r[N] += g * a.v; else r[a.idx] -= g; }
    }
    return m;
  }
  // Resistência de Thévenin vista do nó (importa para o ADC).
  impedancia(n) {
    if (n.fixo) return 0;
    const s = n.ilha.sol;
    if (s.rth[n.idx] === undefined) {
      const N = n.ilha.nos.length, m = this.matriz(n.ilha);
      for (let k = 0; k < N; k++) m[k][N] = k === n.idx ? 1 : 0;
      eliminar(m, N);
      s.rth[n.idx] = m[n.idx][N];
    }
    return s.rth[n.idx];
  }
}

function eliminar(m, N) {
  for (let c = 0; c < N; c++) {
    let p = c;
    for (let r = c + 1; r < N; r++) if (Math.abs(m[r][c]) > Math.abs(m[p][c])) p = r;
    if (p !== c) [m[p], m[c]] = [m[c], m[p]];
    const d = m[c][c];
    for (let k = c; k <= N; k++) m[c][k] /= d;
    for (let r = 0; r < N; r++) {
      const f = m[r][c];
      if (r !== c && f !== 0) for (let k = c; k <= N; k++) m[r][k] -= f * m[c][k];
    }
  }
}

export function diodo(a, b, vf, rs, extra) {
  return {
    a, b, vf, rs, on: false, diodo: true, medir: true, ...extra,
    ajustar(V, travado) {
      const on = V(this.a) - V(this.b) > this.vf;
      if (on === this.on || travado) return on !== this.on;
      this.on = on;
      this.g = on ? 1 / this.rs : ABERTO;
      this.i = on ? -this.vf / this.rs : 0;
      return true;
    },
  };
}
const aproximar = (el, alvo) => {
  if (Math.abs(alvo - el.g) <= 1e-5 * alvo + 1e-13) return false;
  el.g = alvo; return true;
};
export function mosfetN(g, d, s, { vth, k, ron }) {
  return {
    a: d, b: s, ctl: [g], medir: true,
    ajustar(V) {
      const ov = V(g) - V(s) - vth, vds = Math.abs(V(d) - V(s));
      if (ov <= 0) return aproximar(this, ABERTO);
      return aproximar(this, Math.min(1 / ron, k * ov, (k * ov * ov) / 2 / Math.max(vds, 1e-6)));
    },
  };
}
export function npn(be, c, e, beta) {
  return {
    a: c, b: e, ctl: [be.a], medir: true,
    ajustar(V) {
      const ib = be.on ? Math.max(0, (V(be.a) - V(be.b) - be.vf) / be.rs) : 0;
      const vce = V(c) - V(e);
      if (ib <= 0 || vce < 0) return aproximar(this, ABERTO);
      return aproximar(this, Math.max(ABERTO, (beta * ib) / Math.max(vce, 0.1)));
    },
  };
}

import http from 'node:http';
import { readFile, writeFile, readdir, mkdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { compilarSketch, compilarProjeto, acharProjetos } from './compilar.mjs';

const RAIZ = path.dirname(fileURLToPath(import.meta.url));
const PORTA = +(process.env.PORTA || 8095), PROJETOS = path.dirname(RAIZ), CIRC = path.join(RAIZ, 'circuitos');
const TIPOS = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8' };
const json = (r, o, c = 200) => { r.writeHead(c, { 'content-type': 'application/json; charset=utf-8' }); r.end(JSON.stringify(o)); };
const nomeOk = n => { if (typeof n !== 'string' || !/^[\p{L}\p{N} _.,()-]{1,60}$/u.test(n) || n.startsWith('.')) throw new Error('Nome inválido'); return n; };
const corpo = q => new Promise((ok, e) => { let s = ''; q.setEncoding('utf8'); q.on('data', d => { s += d; if (s.length > 5e6) { e(new Error('Muito grande')); q.destroy(); } }); q.on('end', () => { try { ok(JSON.parse(s)); } catch (x) { e(x); } }); });
let fila = Promise.resolve();
const emFila = f => (fila = fila.then(f, f));

http.createServer(async (q, r) => {
  // Só a própria página pode mandar compilar: barra outros sites abertos no navegador.
  const hosts = [`localhost:${PORTA}`, `127.0.0.1:${PORTA}`];
  if (!hosts.includes(q.headers.host) || (q.headers.origin && !hosts.some(h => q.headers.origin === 'http://' + h))) { r.writeHead(403); return r.end(); }
  const u = new URL(q.url, 'http://localhost');
  try {
    if (q.method === 'POST' && !/^application\/json/.test(q.headers['content-type'] || '')) return json(r, { erro: 'JSON esperado' }, 415);
    if (u.pathname === '/api/projetos') return json(r, await acharProjetos(PROJETOS));
    if (u.pathname === '/api/circuitos') { await mkdir(CIRC, { recursive: true }); return json(r, (await readdir(CIRC)).filter(f => f.endsWith('.json')).map(f => f.slice(0, -5))); }
    if (u.pathname === '/api/abrir') return json(r, JSON.parse(await readFile(path.join(CIRC, nomeOk(u.searchParams.get('nome')) + '.json'), 'utf8')));
    if (u.pathname === '/api/salvar' && q.method === 'POST') { const { nome, dados } = await corpo(q); await writeFile(path.join(CIRC, nomeOk(nome) + '.json'), JSON.stringify(dados, null, 1)); return json(r, { ok: true }); }
    if (u.pathname === '/api/compilar' && q.method === 'POST') {
      const b = await corpo(q);
      if (b.projeto) {
        if (!(await acharProjetos(PROJETOS)).some(p => p.dir === b.projeto.dir)) throw new Error('Projeto não encontrado');
        return json(r, await emFila(() => compilarProjeto(b.projeto)));
      }
      return json(r, await emFila(() => compilarSketch(b)));
    }
    const arq = path.join(RAIZ, 'web', u.pathname === '/' ? 'index.html' : path.normalize(decodeURIComponent(u.pathname)));
    if (!arq.startsWith(path.join(RAIZ, 'web') + path.sep)) { r.writeHead(404); return r.end(); }
    const d = await readFile(arq);
    r.writeHead(200, { 'content-type': TIPOS[path.extname(arq)] || 'application/octet-stream', 'cache-control': 'no-cache' }); r.end(d);
  } catch (e) { if (e.code === 'ENOENT') { r.writeHead(404); r.end('404'); } else json(r, { erro: e.message }, 400); }
}).listen(PORTA, '127.0.0.1', () => console.log(`Simulador em http://localhost:${PORTA}  (feche esta janela para parar)`))
  .on('error', e => { console.log(e.code === 'EADDRINUSE' ? `A porta ${PORTA} já está em uso: o simulador já deve estar aberto.` : e.message); process.exitCode = 1; });

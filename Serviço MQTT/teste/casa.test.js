// Aparelho em JS e núcleo do ESP (compilado para o PC, com as duas bibliotecas de criptografia) contra um servidor MQTT local.
import { describe, test } from 'node:test'
import assert from 'node:assert/strict'
import http from 'node:http'
import { spawn } from 'node:child_process'
import { existsSync, rmSync } from 'node:fs'
import { Aedes } from 'aedes'
import { WebSocketServer, createWebSocketStream } from 'ws'
import { Aparelho, Controlador, Mqtt, PedidoDeControle, cifra, decifra } from '../js/casa.js'

const espera = ms => new Promise(r => setTimeout(r, ms))
async function ate (fn, msg = 'condição', s = 10) { for (let i = 0; i < s * 50; i++) { const v = fn(); if (v) return v; await espera(20) } assert.fail('tempo esgotado: ' + msg) }

async function casa (t) {
  const br = await Aedes.createBroker(), srv = http.createServer(), pac = []
  new WebSocketServer({ server: srv }).on('connection', (w, r) => br.handle(createWebSocketStream(w), r))
  br.on('publish', (p, c) => { if (c) pac.push({ t: p.topic, d: Buffer.from(p.payload) }) })
  await new Promise(r => srv.listen(0, '127.0.0.1', r))
  const servidor = `ws://127.0.0.1:${srv.address().port}`, pontas = []
  const guarda = p => { pontas.push(p); p.liga(); return p }
  t.after(async () => { for (const p of pontas) await p.desliga(); br.close(); srv.closeAllConnections(); srv.close() })
  const controlador = (dados = {}) => { const c = new Controlador({ servidor, dados }); if (!dados.raiz) c.criaCasa(); return guarda(c) }
  const joga = async (t, d, retido) => { const m = await new Promise(r => { const m = new Mqtt(servidor, { cliente: 'x' + Math.random(), abriu: () => r(m), chegou () {}, caiu () {} }) }); m.publica(t, d, retido); await espera(100); m.encerra() }
  return { br, pac, servidor, guarda, controlador, joga }
}
const luz = (x, dados = {}, mais = {}) => {
  const a = new Aparelho({ servidor: x.servidor, dados, nome: 'Luz', tipo: 'luz', intervalo: 50, campos: [{ c: 'luz', t: 'liga', rw: 1 }],
    comando (d) { if (typeof d.luz !== 'boolean') throw new Error('não entendi'); a.vezes++; a.estado.luz = d.luz; return { feito: a.vezes } }, ...mais })
  a.vezes = 0; a.estado = { luz: false }; return x.guarda(a)
}
const junta = async (c, a) => { const { id } = await c.parear(a.codigo); await ate(() => c.aparelhos.get(id)?.online, 'aparelho aparecer'); return id }

/** Dá ao núcleo do ESP a mesma cara do aparelho em JS. */
class Esp {
  constructor (exe, x, arq) { Object.assign(this, { exe, x, arq, linhas: [], codigo: '' }) }
  liga () {
    this.vivo = true; this.p = spawn(this.exe, [this.arq]); let r = ''
    this.p.stdout.on('data', d => { r += d; const l = r.split(/\r?\n/); r = l.pop(); l.forEach(s => this.le(s)) })
    this.tique = setInterval(() => this.diz('tique'), 30); this.diz('testamento')
  }
  diz (s) { if (this.p.stdin.writable) this.p.stdin.write(s + '\n') }
  le (s) {
    this.linhas.push(s); const p = s.split(' '), m = this.m, bin = h => new Uint8Array(Buffer.from(h === '-' ? '' : h, 'hex'))
    if (p[0] === 'fim') {
      if (p[2]) assert.ok(!bin(p[2]).includes(0), 'testamento com byte zero')
      const n = this.m = new Mqtt(this.x.servidor, { cliente: 'esp' + Math.random(), fim: p[1] && { t: p[1], d: bin(p[2]) }, abriu: () => this.diz('abriu'),
        chegou: (t, d) => this.diz(`msg ${t} ${Buffer.from(d).toString('hex') || '-'}`), caiu: () => { if (this.m === n && this.vivo) { this.diz('caiu'); this.diz('testamento') } } })
    } else if (p[0] === 'pub') m.publica(p[2], bin(p[3]), p[1] === '1')
    else if (p[0] === 'sub') m.assina(p[1])
    else if (p[0] === 'codigo') this.codigo = p[1]
    else if (p[0] === 'reconecta') { this.m = null; m.encerra(); this.diz('caiu'); this.diz('testamento') }
  }
  async desliga () { this.vivo = false; clearInterval(this.tique); this.m?.corta(); this.p.kill(); await espera(50) }
}

describe('casa', { concurrency: true }, () => {
test('aparelho JS: pareia, comanda, recusa, renomeia e avisa quando cai', async t => {
  const x = await casa(t), c = x.controlador(), a = luz(x), id = await junta(c, a), f = () => c.aparelhos.get(id)
  assert.deepEqual([f().nome, f().tipo, f().dados], ['Luz', 'luz', { luz: false }])
  assert.deepEqual(await c.comanda(id, { luz: true }), { feito: 1 })
  await ate(() => f().dados.luz === true)
  await assert.rejects(c.comanda(id, {}), /não entendi/)
  await c.renomeia(id, 'Sala'); await ate(() => f().nome === 'Sala')
  await Promise.all([1, 0, 1, 0].map(v => c.comanda(id, { luz: !!v }))); assert.equal(a.vezes, 5)
  a.ligado = false; a.m.w.close(); await ate(() => !f().online, 'testamento')
  await assert.rejects(c.comanda(id, { luz: true }, { validade: 0.3 }), /desconectado/)
})

test('nada legível passa pelo servidor', async t => {
  const x = await casa(t), c = x.controlador(), a = luz(x), id = await junta(c, a); await c.comanda(id, { luz: true })
  assert.ok(x.pac.length > 5)
  for (const p of x.pac) { assert.match(p.t, /^casa1\/(p\/[0-9a-f]{32}|[0-9a-f]{32}\/[0-9a-f]{16}\/[eicar])$/); for (const s of ['"luz"', 'true', '"Luz"', '"cmd"', c.d.raiz, a.d.k]) assert.ok(!p.d.includes(s)) }
})

test('repetir pacotes gravados não executa nada, nem depois de reiniciar', async t => {
  const x = await casa(t), c = x.controlador(), dados = {}, a = luz(x, dados), id = await junta(c, a)
  await c.comanda(id, { luz: true }); await c.comanda(id, { luz: false })
  const cmds = x.pac.filter(p => p.t.endsWith('/c')), est = x.pac.filter(p => p.t.endsWith('/e') && p.d.length); assert.equal(cmds.length, 2)
  for (const p of cmds) await x.joga(p.t, p.d); assert.equal(a.vezes, 2)
  await a.desliga(); const b = luz(x, dados); await ate(() => c.aparelhos.get(id).online && c.aparelhos.get(id).s === dados.s)
  for (const p of cmds) await x.joga(p.t, p.d); assert.equal(b.vezes, 0)
  const s = c.aparelhos.get(id).s; await x.joga(est[0].t, est[0].d, true); assert.equal(c.aparelhos.get(id).s, s, 'estado antigo aceito')
  await x.joga(est[0].t, Buffer.from('lixo'), true); await x.joga(cmds[0].t.replace(/c$/, 'a'), cmds[0].d)
  assert.deepEqual(await c.comanda(id, { luz: true }), { feito: 1 })
})

test('um aparelho não tem a chave dos outros, e código errado não entra', async t => {
  const x = await casa(t), c = x.controlador(), a = luz(x), b = luz(x), ia = await junta(c, a), ib = await junta(c, b)
  const tb = b.topico('c')
  for (const k of [a.ch.c, a.ch.a, a.ch.e]) await x.joga(tb, await cifra(k, tb, new TextEncoder().encode(JSON.stringify({ s: b.d.s, de: '00000000', n: 1, k: 'cmd', d: { luz: true } }))))
  assert.equal(b.vezes, 0); assert.notEqual(ia, ib)
  await assert.rejects(decifra(b.ch.c, 'outro/topico', await cifra(b.ch.c, tb, new Uint8Array(3))))
  luz(x); await assert.rejects(c.parear('aaaa-aaaa-aaaa-aaaa', { espera: 1 }), /Ninguém/); await assert.rejects(c.parear('abc'), /16/)
})

test('segundo controlador, cópia com senha e remoção', async t => {
  const x = await casa(t), c = x.controlador(), a = luz(x), id = await junta(c, a)
  const p = x.guarda(new PedidoDeControle({ servidor: x.servidor }))
  await assert.rejects(c.parear(p.codigo, { espera: 8 }), /controle total/)
  const p2 = x.guarda(new PedidoDeControle({ servidor: x.servidor })); await c.parear(p2.codigo, { controlador: true })
  const c2 = x.controlador({ raiz: await p2.pronto }); await ate(() => c2.aparelhos.get(id)?.online)
  assert.deepEqual(await c2.comanda(id, { luz: true }), { feito: 1 }); assert.deepEqual(await c.comanda(id, { luz: true }), { feito: 2 })
  const copia = await c.copia('senha boa'); assert.ok(!copia.includes(c.d.raiz))
  const c3 = x.guarda(new Controlador({ servidor: x.servidor })); await assert.rejects(c3.restaura(copia, 'senha ruim'), /errada/)
  await c3.restaura(copia, 'senha boa'); await ate(() => c3.aparelhos.get(id)?.online)
  await c.remove(id); await ate(() => !a.pareado && a.codigo); assert.ok(!c.aparelhos.has(id)); assert.equal(a.d.k, undefined)
})

test('muitos controladores: a sessão gira e os comandos continuam', async t => {
  const x = await casa(t), c = x.controlador(), a = luz(x), id = await junta(c, a), s = a.d.s
  for (let i = 0; i < 14; i++) { c.de = i.toString(16).padStart(8, '0'); await c.comanda(id, { luz: true }) }
  assert.equal(a.vezes, 14); assert.equal(a.d.s, s + 1)
})

for (const nome of ['bearssl', 'mbedtls']) {
  const exe = new URL(`./build/${nome}.exe`, import.meta.url).pathname.slice(1)
  test(`núcleo do ESP com ${nome}`, { skip: !existsSync(decodeURI(exe)) && 'rode teste/compilar.sh' }, async t => {
    const x = await casa(t), c = x.controlador(), arq = decodeURI(exe) + '.chaves'; rmSync(arq, { force: true }); t.after(() => rmSync(arq, { force: true }))
    let e = x.guarda(new Esp(decodeURI(exe), x, arq)); await ate(() => e.codigo, 'código')
    const { id } = await c.parear(e.codigo), f = () => c.aparelhos.get(id); await ate(() => f()?.online && f().nome === 'ESP de teste', 'ESP aparecer')
    assert.equal(f().campos[0].c, 'luz')
    assert.deepEqual(await c.comanda(id, { luz: true }), { feito: 1 }); await ate(() => f().dados.luz)
    await assert.rejects(c.comanda(id, { x: 1 }), /não entendi/)
    await c.renomeia(id, 'Cozinha'); await ate(() => f().nome === 'Cozinha')
    const cmds = x.pac.filter(p => p.t.endsWith('/c')); for (const p of cmds) await x.joga(p.t, p.d); await espera(200); assert.equal(f().dados.vezes, 1, 'repetido executou')
    // vínculos nos dois sentidos com um aparelho em JS
    const lidos = [], a = luz(x, {}, { recebe: (...r) => lidos.push(r) }), ia = await junta(c, a)
    await c.vincula(id, ia, 'luz2', true); await ate(() => e.linhas.some(l => l.startsWith('recebe luz2 1 {"luz":false')), 'ESP ler o vinculado')
    e.diz('comanda luz2 {"luz":true}'); await ate(() => e.linhas.some(l => l.startsWith('resposta luz2 1 {"feito":1')), 'ESP comandar'); assert.equal(a.vezes, 1)
    await c.vincula(ia, id, 'esp'); await ate(() => lidos.some(l => l[0] === 'esp' && l[2] && l[1].luz === true)); await assert.rejects(a.comandaAlvo('esp', { luz: false }), /permissão/)
    await c.vincula(ia, id, 'esp', true); assert.deepEqual(await a.comandaAlvo('esp', { luz: false }), { feito: 2 })
    await c.desvincula(id, ia); await ate(() => f().vinculos.length === 0)
    // reinício: continua pareado, e os pacotes de antes não valem
    const s = f().s; await e.desliga(); await ate(() => !f().online, 'ESP cair')
    e = x.guarda(new Esp(decodeURI(exe), x, arq)); await ate(() => f().online && f().s > s, 'ESP voltar'); assert.equal(f().nome, 'Cozinha')
    for (const p of cmds) await x.joga(p.t, p.d); await espera(200); assert.equal(f().dados.vezes, undefined)
    for (let i = 0; i < 14; i++) { c.de = i.toString(16).padStart(8, 'a'); await c.comanda(id, { luz: true }) }
    await ate(() => f().dados.vezes === 14)
    await c.remove(id); await ate(() => /^\w{4}-/.test(e.codigo), 'código novo'); assert.ok(!c.aparelhos.has(id))
  })
}
})

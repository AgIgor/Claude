import { describe, test } from 'node:test'
import assert from 'node:assert/strict'
import net from 'node:net'
import mqtt from 'mqtt'
import { Nucleo, validarFiltro } from '../nucleo.js'

const usadas = new Set()
async function livre () {
  const p = await new Promise(r => { const s = net.createServer().listen(0, '127.0.0.1', () => { const n = s.address().port; s.close(() => r(n)) }) })
  if (usadas.has(p)) return livre()
  usadas.add(p)
  return p
}
async function ate (fn, msg = 'condição') {
  for (let i = 0; i < 300; i++) { const v = fn(); if (v) return v; await new Promise(r => setTimeout(r, 20)) }
  assert.fail('tempo esgotado esperando ' + msg)
}
const texto = i => Buffer.from(i.b64, 'base64').toString()
const temEv = (n, re) => n.itens.find(i => i.tipo === 'ev' && re.test(i.texto))
const temMsg = (n, t, dir) => n.itens.find(i => i.tipo === 'msg' && i.topico === t && (!dir || i.dir === dir))
const op = { reconnectPeriod: 0 }

async function broker (t, cfg = {}) {
  const n = new Nucleo(); const porta = await livre()
  await n.iniciarBroker({ porta, soLocal: true, ...cfg })
  t.after(() => n.parar())
  return { n, porta }
}

// Cada teste usa portas próprias, então rodam em paralelo.
describe('nucleo', { concurrency: true }, () => {
test('broker: clientes, assinaturas, mensagens e testamento', async t => {
  const { n, porta } = await broker(t)
  const c = await mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, { ...op, clientId: 'esp', will: { topic: 'esp/status', payload: 'off', qos: 0, retain: false } })
  await c.subscribeAsync('casa/#', { qos: 1 })
  await c.publishAsync('casa/temp', '21.5', { qos: 1, retain: true })
  const m = await ate(() => temMsg(n, 'casa/temp'))
  assert.equal(texto(m), '21.5'); assert.equal(m.cli, 'esp'); assert.equal(m.qos, 1); assert.equal(m.ret, true)
  const [f] = n.estado().clientes
  assert.deepEqual([f.id, f.ip, f.testamento, f.assinaturas], ['esp', '127.0.0.1', 'esp/status', [{ topico: 'casa/#', qos: 1 }]])
  c.stream.destroy()
  await ate(() => temMsg(n, 'esp/status'), 'testamento')
  await ate(() => n.estado().clientes.length === 0)
  assert.equal(temEv(n, /Cancelou/), undefined)
  assert.ok(!n.itens.some(i => i.topico?.startsWith('$SYS')))
})

test('broker: publicar pelo painel, binário, retida para quem chega depois', async t => {
  const { n, porta } = await broker(t)
  await n.publicar({ topico: 'a/b', hex: '0x00, FF 10', reter: true })
  const c = mqtt.connect(`mqtt://127.0.0.1:${porta}`, op); t.after(() => c.end(true))
  let rec; c.on('message', (tp, p, pac) => { rec = [tp, p.toString('hex'), pac.retain] })
  c.subscribe('#')
  await ate(() => rec)
  assert.deepEqual(rec, ['a/b', '00ff10', true])
  await assert.rejects(n.publicar({ topico: 'a/#', texto: 'x' }), /\+ ou #/)
  await assert.rejects(n.publicar({ topico: 'a', hex: 'ABC' }), /inválido/)
})

test('broker: senha', async t => {
  const { n, porta } = await broker(t, { usuario: 'u', senha: 's' })
  await assert.rejects(mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, op, false))
  await assert.rejects(mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, { ...op, username: 'u', password: 'x' }, false))
  assert.ok(temEv(n, /Login recusado/))
  assert.equal(JSON.stringify(n.estado()).includes('senha'), false)
  const c = await mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, { ...op, username: 'u', password: 's' })
  await c.endAsync()
})

for (const protocolVersion of [4, 5]) test(`broker v${protocolVersion}: mesmo client ID, derrubar, porta ocupada`, async t => {
  const { n, porta } = await broker(t)
  const a = await mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, { ...op, protocolVersion, clientId: 'x' })
  const b = await mqtt.connectAsync(`mqtt://127.0.0.1:${porta}`, { ...op, protocolVersion, clientId: 'x' })
  t.after(() => { a.end(true); b.end(true) })
  await ate(() => temEv(n, /mesmo client ID/), 'aviso de ID repetido')
  await ate(() => n.estado().clientes.length === 1, 'só um na lista')
  await ate(() => b.connected && !a.connected)
  n.derrubar('x')
  await ate(() => !b.connected, 'derrubar')
  const outro = new Nucleo()
  await assert.rejects(outro.iniciarBroker({ porta, soLocal: true }), /em uso/)
  assert.equal(outro.estado().modo, null)
})

test('broker: WebSocket e MQTT 5', async t => {
  const ws = await livre()
  const { n } = await broker(t, { portaWs: ws })
  const c = await mqtt.connectAsync(`ws://127.0.0.1:${ws}/mqtt`, { ...op, protocolVersion: 5 })
  await c.publishAsync('w', 'oi')
  await ate(() => temMsg(n, 'w'))
  const [f] = n.estado().clientes
  assert.deepEqual([f.via, f.versao, f.ip], ['WebSocket', '5.0', '127.0.0.1'])
  await n.parar() // tem que fechar mesmo com cliente ligado
  await ate(() => !c.connected)
  c.end(true)
})

for (const versao of [4, 5]) {
  test(`cliente v${versao}: recebe, publica, assina e cancela`, async t => {
    const { n: b, porta } = await broker(t)
    const n = new Nucleo(); t.after(() => n.parar())
    await n.conectar({ host: '127.0.0.1', porta, versao, assinaturas: [{ topico: 'x/#', qos: 1 }] })
    await ate(() => n.estado().assinaturas[0]?.situacao === 'ativa')
    await b.publicar({ topico: 'x/1', texto: 'olá' })
    assert.equal(texto(await ate(() => temMsg(n, 'x/1', 'in'))), 'olá')
    await n.publicar({ topico: 'x/2', texto: 'ida', qos: 2 })
    await ate(() => temMsg(n, 'x/2', 'out') && temMsg(n, 'x/2', 'in') && temMsg(b, 'x/2'))
    n.cancelar({ topico: 'x/#' }); n.assinar({ topico: 'y', qos: 0 })
    await ate(() => n.estado().assinaturas[0]?.situacao === 'ativa' && b.estado().clientes[0].assinaturas.length === 1)
    await b.publicar({ topico: 'x/3', texto: '' }); await b.publicar({ topico: 'y', texto: '1' })
    await ate(() => temMsg(n, 'y'))
    assert.equal(temMsg(n, 'x/3'), undefined)
  })
}

test('cliente: senha errada não fica repetindo; sem broker explica', async t => {
  const { porta } = await broker(t, { usuario: 'u', senha: 's' })
  const n = new Nucleo(); t.after(() => n.parar())
  await n.conectar({ host: '127.0.0.1', porta, usuario: 'u', senha: 'errada' })
  await ate(() => n.estado().situacao === 'recusado')
  assert.match(n.estado().erro, /usuário ou senha/)
  await n.conectar({ host: 'localhost', porta: await livre() })
  await ate(() => /recusada/.test(n.estado().erro))
  assert.equal(n.estado().situacao, 'conectando')
  await assert.rejects(n.publicar({ topico: 'a', texto: '' }), /Sem conexão/)
})

test('cliente: reconecta e assina de novo quando o broker volta', async t => {
  const { n: b, porta } = await broker(t)
  const n = new Nucleo(); t.after(() => n.parar())
  await n.conectar({ host: '127.0.0.1', porta })
  await ate(() => n.estado().assinaturas[0]?.situacao === 'ativa')
  await b.parar()
  await ate(() => temEv(n, /Conexão perdida/))
  await b.iniciarBroker({ porta, soLocal: true })
  await ate(() => n.estado().assinaturas[0]?.situacao === 'ativa', 'reassinar')
  await b.publicar({ topico: 'volta', texto: '1' })
  await ate(() => temMsg(n, 'volta'))
})

test('repetição e troca de modo', async t => {
  const { n } = await broker(t)
  n.repetir({ topico: 'r', texto: '1', ms: 50 })
  await ate(() => n.itens.filter(i => i.topico === 'r').length >= 3)
  await n.parar()
  assert.equal(n.estado().repeticao, null)
  assert.throws(() => n.repetir({ topico: 'r', texto: '1', ms: 50 }), /Inicie/)
})

test('filtros', () => {
  for (const f of ['#', '+', 'a/+/b', 'a/#', '/a']) validarFiltro(f)
  for (const f of ['', 'a#', '#/a', 'a+/b']) assert.throws(() => validarFiltro(f))
})
})

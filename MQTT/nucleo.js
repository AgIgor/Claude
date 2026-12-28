// Núcleo do debug: um único "Nucleo" roda como broker OU como cliente, e
// transforma tudo o que acontece em itens (mensagens e eventos) para o painel.
import net from 'node:net'
import http from 'node:http'
import os from 'node:os'
import { EventEmitter } from 'node:events'
import { Aedes } from 'aedes'
import mqtt from 'mqtt'
import { WebSocketServer, createWebSocketStream } from 'ws'

export const MAX_ITENS = 5000
const MAX_BYTES = 50 * 1024 * 1024 // memória do histórico
const MAX_PAYLOAD = 64 * 1024 // acima disso o painel só recebe o começo

const ERROS = {
  ECONNREFUSED: 'conexão recusada (não há broker nesse endereço/porta)',
  ENOTFOUND: 'endereço não encontrado',
  EAI_AGAIN: 'falha ao resolver o endereço',
  ETIMEDOUT: 'tempo esgotado',
  EHOSTUNREACH: 'equipamento inacessível na rede',
  ENETUNREACH: 'rede inacessível',
  ECONNRESET: 'conexão derrubada pelo outro lado',
  EADDRINUSE: 'porta já está em uso por outro programa',
  EACCES: 'sem permissão para usar essa porta',
  EADDRNOTAVAIL: 'endereço local indisponível',
  DEPTH_ZERO_SELF_SIGNED_CERT: 'certificado autoassinado (marque "aceitar qualquer certificado")',
  SELF_SIGNED_CERT_IN_CHAIN: 'certificado autoassinado (marque "aceitar qualquer certificado")',
  UNABLE_TO_VERIFY_LEAF_SIGNATURE: 'certificado não confiável (marque "aceitar qualquer certificado")',
  CERT_HAS_EXPIRED: 'certificado vencido'
}
const CONNACK = {
  1: 'versão do protocolo não aceita', 2: 'client ID rejeitado', 3: 'servidor indisponível',
  4: 'usuário ou senha incorretos', 5: 'não autorizado',
  132: 'versão do protocolo não aceita', 133: 'client ID rejeitado',
  134: 'usuário ou senha incorretos', 135: 'não autorizado'
}

export function explicar (e) {
  if (typeof e?.code === 'number' && CONNACK[e.code]) return CONNACK[e.code]
  const real = e?.errors?.[0] ?? e
  return ERROS[real?.code] ?? (real?.message || String(real?.code ?? e))
}

function porta (v, nome) {
  const n = Number(v)
  if (!Number.isInteger(n) || n < 1 || n > 65535) throw new Error(`${nome}: use um número de 1 a 65535`)
  return n
}

function qosDe (v) {
  const n = Number(v ?? 0)
  if (![0, 1, 2].includes(n)) throw new Error('QoS deve ser 0, 1 ou 2')
  return n
}

export function validarTopico (t) {
  if (typeof t !== 'string' || !t) throw new Error('Informe o tópico')
  if (/[+#\0]/.test(t)) throw new Error('Não dá para publicar em tópico com + ou #')
  return t
}

export function validarFiltro (f) {
  if (typeof f !== 'string' || !f) throw new Error('Informe o tópico')
  const partes = f.split('/')
  const ok = partes.every((p, i) =>
    p === '+' || (p === '#' && i === partes.length - 1) || !/[+#\0]/.test(p))
  if (!ok) throw new Error('Filtro inválido: + ocupa um nível inteiro e # só pode ser o último')
  return f
}

export function enderecosLocais () {
  return Object.values(os.networkInterfaces()).flat()
    .filter(i => i && i.family === 'IPv4' && !i.internal && !i.address.startsWith('169.254.'))
    .map(i => i.address)
}

const ipDe = s => (s?.remoteAddress ?? '').replace(/^::ffff:/, '')

export class Nucleo extends EventEmitter {
  itens = []
  #bytes = 0
  #seq = 0
  #fila = Promise.resolve()
  #limpar = null // encerra o modo atual
  #publicar = null
  #cliente = null
  #broker = null
  #substituidos = new WeakSet() // conexões derrubadas por outra com o mesmo ID
  #sessoes = new Map() // client do aedes -> ficha
  #assinaturas = new Map() // modo cliente: filtro -> { qos, situacao }
  #repeticao = null
  #modo = null
  #situacao = 'parado'
  #config = null
  #erro = null

  estado () {
    return {
      modo: this.#modo,
      situacao: this.#situacao,
      config: this.#config,
      erro: this.#erro,
      enderecos: enderecosLocais(),
      clientes: [...this.#sessoes.values()].map(f => ({ ...f, assinaturas: [...f.assinaturas].map(([topico, qos]) => ({ topico, qos })) })),
      assinaturas: [...this.#assinaturas].map(([topico, a]) => ({ topico, ...a })),
      repeticao: this.#repeticao && { topico: this.#repeticao.topico, ms: this.#repeticao.ms, enviadas: this.#repeticao.enviadas }
    }
  }

  // Ações que trocam de modo rodam uma por vez.
  #emOrdem (fn) {
    const p = this.#fila.then(fn)
    this.#fila = p.catch(() => {})
    return p
  }

  iniciarBroker (cfg) { return this.#emOrdem(() => this.#iniciarBroker(cfg)) }
  conectar (cfg) { return this.#emOrdem(() => this.#conectar(cfg)) }
  parar () { return this.#emOrdem(() => this.#parar()) }

  #mudou () { this.emit('estado') }

  #guardar (item) {
    item.n = ++this.#seq
    item.h = Date.now()
    this.itens.push(item)
    this.#bytes += item.b64?.length ?? 0
    while (this.itens.length > MAX_ITENS || this.#bytes > MAX_BYTES) {
      this.#bytes -= this.itens.shift().b64?.length ?? 0
    }
    this.emit('item', item)
  }

  #evento (nivel, texto, cli) { this.#guardar({ tipo: 'ev', nivel, texto, cli }) }

  #mensagem (dir, p, cli) {
    const buf = Buffer.isBuffer(p.payload) ? p.payload : Buffer.from(p.payload ?? '')
    this.#guardar({
      tipo: 'msg', dir, topico: p.topic, qos: p.qos ?? 0, ret: !!p.retain, dup: !!p.dup, cli,
      tam: buf.length, cortado: buf.length > MAX_PAYLOAD,
      b64: buf.subarray(0, MAX_PAYLOAD).toString('base64')
    })
  }

  limparHistorico () { this.itens = []; this.#bytes = 0; this.emit('limpo') }

  async #parar () {
    this.pararRepeticao()
    const limpar = this.#limpar
    this.#limpar = this.#publicar = this.#cliente = this.#broker = null
    if (limpar) await limpar()
    this.#sessoes.clear()
    this.#assinaturas.clear()
    if (this.#modo) this.#evento('info', this.#modo === 'broker' ? 'Broker parado' : 'Cliente desconectado')
    this.#modo = null
    this.#situacao = 'parado'
    this.#erro = null
    this.#mudou()
  }

  // ---------------------------------------------------------------- broker

  async #iniciarBroker (cfg) {
    const tcp = porta(cfg.porta ?? 1883, 'Porta')
    const portaWs = cfg.portaWs ? porta(cfg.portaWs, 'Porta WebSocket') : null
    if (portaWs === tcp) throw new Error('A porta WebSocket precisa ser diferente da porta MQTT')
    const usuario = cfg.usuario || ''
    const senha = cfg.senha || ''
    if (senha && !usuario) throw new Error('Informe também o usuário')
    const host = cfg.soLocal ? '127.0.0.1' : '0.0.0.0'
    await this.#parar()

    const broker = await Aedes.createBroker({
      authenticate: (client, u, s, pronto) => {
        if (!usuario || (u === usuario && (s?.toString() ?? '') === senha)) {
          // O aedes vai derrubar quem já usa este ID; marca antes para explicar o motivo.
          for (const antigo of this.#sessoes.keys()) if (antigo.id === client.id) this.#substituidos.add(antigo)
          return pronto(null, true)
        }
        this.#evento('erro', u ? `Login recusado (usuário "${u}")` : 'Login recusado (cliente não enviou usuário)', client.id)
        pronto(Object.assign(new Error('login recusado'), { returnCode: 4 }), false)
      }
    })
    const sockets = new Set()
    const guardarSocket = s => { sockets.add(s); s.on('close', () => sockets.delete(s)) }
    const servidores = []
    const fechar = async () => {
      await new Promise(resolve => broker.close(resolve))
      await Promise.all(servidores.map(s => new Promise(resolve => {
        s.close(resolve)
        for (const k of sockets) k.destroy()
      })))
    }

    try {
      const sTcp = net.createServer(s => { guardarSocket(s); broker.handle(s) })
      await escutar(sTcp, tcp, host, 'Porta')
      servidores.push(sTcp)
      if (portaWs) {
        const sHttp = http.createServer((q, r) => { r.writeHead(426); r.end('Broker MQTT: use WebSocket') })
        sHttp.on('connection', guardarSocket)
        const wss = new WebSocketServer({ server: sHttp, handleProtocols: ps => ps.has('mqtt') ? 'mqtt' : ps.has('mqttv3.1') ? 'mqttv3.1' : false })
        wss.on('error', () => {}) // o erro de porta já chega por sHttp
        wss.on('connection', (ws, req) => {
          const fluxo = createWebSocketStream(ws)
          fluxo.on('error', () => {})
          broker.handle(fluxo, req)
        })
        await escutar(sHttp, portaWs, host, 'Porta WebSocket')
        servidores.push(sHttp)
      }
    } catch (e) {
      await fechar()
      throw e
    }

    this.#ouvirBroker(broker)
    this.#broker = broker
    this.#limpar = fechar
    this.#publicar = (p) => new Promise((resolve, reject) =>
      broker.publish({ cmd: 'publish', dup: false, ...p }, e => e ? reject(e) : resolve()))
    this.#modo = 'broker'
    this.#situacao = 'rodando'
    this.#config = { porta: tcp, portaWs, usuario, soLocal: !!cfg.soLocal }
    this.#evento('ok', `Broker no ar na porta ${tcp}${portaWs ? ` (WebSocket na ${portaWs})` : ''}${usuario ? ', com senha' : ', sem senha'}`)
    this.#mudou()
  }

  #ouvirBroker (broker) {
    broker.on('clientReady', c => {
      this.#sessoes.set(c, {
        id: c.id,
        ip: ipDe(c.conn) || ipDe(c.req?.socket),
        via: c.req ? 'WebSocket' : 'TCP',
        versao: c.version === 5 ? '5.0' : c.version === 3 ? '3.1' : '3.1.1',
        limpa: c.clean,
        testamento: c.will?.topic ?? null,
        desde: Date.now(),
        mensagens: 0,
        assinaturas: new Map()
      })
      const f = this.#sessoes.get(c)
      this.#evento('ok', `Conectou de ${f.ip} (MQTT ${f.versao}, ${f.via})`, c.id)
      this.#mudou()
    })
    broker.on('clientDisconnect', c => {
      if (!this.#sessoes.delete(c)) return
      if (this.#substituidos.has(c)) this.#evento('aviso', 'Conexão antiga derrubada: entrou outra com o mesmo client ID. Se isso se repete, dois aparelhos estão usando o mesmo ID.', c.id)
      else this.#evento('info', 'Desconectou', c.id)
      this.#mudou()
    })
    broker.on('keepaliveTimeout', c => this.#evento('aviso', 'Parou de responder (keepalive esgotado)', c.id))
    broker.on('clientError', (c, e) => this.#evento('erro', `Erro: ${explicar(e)}`, c?.id))
    broker.on('connectionError', (c, e) => {
      if (e?.returnCode !== 4) this.#evento('erro', `Falha na conexão: ${explicar(e)}`, c?.id ?? undefined)
    })
    broker.on('subscribe', (subs, c) => {
      const f = this.#sessoes.get(c)
      for (const s of subs) {
        if (s.qos > 2) { this.#evento('erro', `Assinatura recusada: ${s.topic}`, c?.id); continue }
        f?.assinaturas.set(s.topic, s.qos)
        this.#evento('info', `Assinou ${s.topic} (QoS ${s.qos})`, c?.id)
      }
      this.#mudou()
    })
    broker.on('unsubscribe', (topicos, c) => {
      const f = this.#sessoes.get(c)
      if (!f || c.closed || c.conn.destroyed) return // limpeza automática ao desconectar
      for (const t of topicos) {
        f.assinaturas.delete(t)
        this.#evento('info', `Cancelou a assinatura de ${t}`, c.id)
      }
      this.#mudou()
    })
    broker.on('publish', (p, c) => {
      if (!c && p.topic.startsWith('$SYS/')) return // avisos internos do aedes
      const f = this.#sessoes.get(c)
      if (f) f.mensagens++
      this.#mensagem(c ? 'in' : 'out', p, c?.id)
    })
  }

  derrubar (id) {
    if (!this.#broker) throw new Error('O broker não está rodando')
    const alvos = [...this.#sessoes.keys()].filter(c => c.id === id)
    if (!alvos.length) throw new Error('Esse cliente já saiu')
    this.#evento('aviso', 'Derrubado pelo painel', id)
    for (const c of alvos) c.close()
  }

  // --------------------------------------------------------------- cliente

  async #conectar (cfg) {
    const proto = cfg.protocolo ?? 'mqtt'
    if (!['mqtt', 'mqtts', 'ws', 'wss'].includes(proto)) throw new Error('Protocolo inválido')
    const host = String(cfg.host ?? '').trim()
    if (!host || /[\s/@?#]/.test(host)) throw new Error('Informe só o endereço do broker, sem mqtt:// nem porta')
    const p = porta(cfg.porta ?? 1883, 'Porta')
    const v5 = Number(cfg.versao) === 5
    const clientId = cfg.clientId || 'debug-' + Math.random().toString(16).slice(2, 10)
    const assinar = (cfg.assinaturas ?? [{ topico: '#', qos: 0 }]).map(a => [validarFiltro(a.topico), { qos: qosDe(a.qos), situacao: 'pendente' }])
    await this.#parar()

    this.#assinaturas = new Map(assinar)
    this.#modo = 'cliente'
    this.#situacao = 'conectando'
    this.#config = { protocolo: proto, host, porta: p, caminho: cfg.caminho, usuario: cfg.usuario || '', clientId, versao: v5 ? 5 : 4, inseguro: !!cfg.inseguro }

    const caminho = proto.startsWith('ws') ? '/' + String(cfg.caminho ?? '/mqtt').replace(/^\/+/, '') : ''
    const c = mqtt.connect(`${proto}://${host.includes(':') ? `[${host}]` : host}:${p}${caminho}`, {
      clientId,
      username: cfg.usuario || undefined,
      password: cfg.senha || undefined,
      protocolVersion: v5 ? 5 : 4,
      clean: true,
      keepalive: 30,
      connectTimeout: 10000,
      reconnectPeriod: 3000,
      resubscribe: false,
      queueQoSZero: false,
      rejectUnauthorized: !cfg.inseguro
    })
    this.#cliente = c
    const atual = () => this.#cliente === c
    const url = `${proto}://${host}:${p}${caminho}`
    this.#evento('info', `Conectando em ${url}`)

    c.on('connect', () => {
      if (!atual()) return
      this.#situacao = 'conectado'
      this.#erro = null
      this.#evento('ok', `Conectado em ${url} como ${clientId}`)
      for (const [t, a] of this.#assinaturas) this.#assinarNoBroker(c, t, a)
      this.#mudou()
    })
    c.on('close', () => {
      if (!atual()) return
      if (this.#situacao === 'conectado') this.#evento('erro', 'Conexão perdida, tentando de novo a cada 3 s')
      if (this.#situacao !== 'recusado') this.#situacao = 'conectando'
      for (const a of this.#assinaturas.values()) a.situacao = 'pendente'
      this.#mudou()
    })
    c.on('disconnect', d => atual() && this.#evento('aviso', `O broker pediu a desconexão (código ${d.reasonCode ?? '?'})`))
    c.on('error', e => {
      if (!atual()) return
      const texto = explicar(e)
      if (texto !== this.#erro) this.#evento('erro', `Falha: ${texto}`)
      this.#erro = texto
      // Recusa do broker (senha, ID...) não melhora repetindo.
      if (typeof e.code === 'number') { this.#situacao = 'recusado'; c.end(true) }
      this.#mudou()
    })
    c.on('message', (t, carga, pacote) => atual() && this.#mensagem('in', pacote))

    this.#limpar = () => new Promise(resolve => {
      c.on('error', () => {})
      const limite = setTimeout(resolve, 2000)
      c.end(!c.connected, () => { clearTimeout(limite); resolve() })
    })
    this.#publicar = pac => {
      if (!c.connected) throw new Error('Sem conexão com o broker')
      return new Promise((resolve, reject) => {
        // Com QoS 1/2 o retorno só vem com a confirmação do broker.
        const limite = setTimeout(() => reject(new Error('O broker não confirmou em 10 s')), 10000)
        c.publish(pac.topic, pac.payload, { qos: pac.qos, retain: pac.retain }, e => {
          clearTimeout(limite)
          e ? reject(new Error(explicar(e))) : resolve()
        })
        this.#mensagem('out', pac)
      })
    }
    this.#mudou()
  }

  #assinarNoBroker (c, topico, a) {
    // rap (MQTT 5): mantém a marca "retida" como quem publicou enviou
    c.subscribe(topico, { qos: a.qos, rap: true }, (e, dados) => {
      if (this.#cliente !== c || this.#assinaturas.get(topico) !== a) return
      const recusada = e || dados?.some(g => g.qos > 2)
      a.situacao = recusada ? 'recusada' : 'ativa'
      this.#evento(recusada ? 'erro' : 'ok', recusada ? `Assinatura recusada: ${topico}` : `Assinado ${topico} (QoS ${a.qos})`)
      this.#mudou()
    })
  }

  assinar ({ topico, qos }) {
    if (!this.#cliente) throw new Error('Conecte como cliente primeiro')
    const a = { qos: qosDe(qos), situacao: 'pendente' }
    this.#assinaturas.set(validarFiltro(topico), a)
    if (this.#cliente.connected) this.#assinarNoBroker(this.#cliente, topico, a)
    this.#mudou()
  }

  cancelar ({ topico }) {
    if (!this.#cliente || !this.#assinaturas.delete(topico)) return
    if (this.#cliente.connected) this.#cliente.unsubscribe(topico, () => {})
    this.#evento('info', `Assinatura cancelada: ${topico}`)
    this.#mudou()
  }

  // -------------------------------------------------------------- publicar

  async publicar ({ topico, texto, hex, qos, reter }) {
    const pac = this.#montar({ topico, texto, hex, qos, reter })
    if (!this.#publicar) throw new Error('Inicie o broker ou conecte como cliente primeiro')
    await this.#publicar(pac)
  }

  #montar ({ topico, texto, hex, qos, reter }) {
    let payload
    if (hex !== undefined) {
      const limpo = String(hex).replace(/0x|[\s,:]/gi, '')
      if (limpo.length % 2 || /[^0-9a-f]/i.test(limpo)) throw new Error('Hexadecimal inválido: use pares como 0A FF 10')
      payload = Buffer.from(limpo, 'hex')
    } else payload = Buffer.from(String(texto ?? ''))
    return { topic: validarTopico(topico), payload, qos: qosDe(qos), retain: !!reter }
  }

  repetir ({ ms, ...msg }) {
    const pac = this.#montar(msg)
    const t = Number(ms)
    if (!(t >= 50 && t <= 86400000)) throw new Error('Intervalo mínimo: 50 ms')
    if (!this.#publicar) throw new Error('Inicie o broker ou conecte como cliente primeiro')
    this.pararRepeticao()
    const r = this.#repeticao = { topico: pac.topic, ms: t, enviadas: 0 }
    const enviar = async () => {
      try { await this.#publicar({ ...pac }); r.enviadas++ } catch (e) {
        if (this.#repeticao !== r) return
        this.#evento('erro', `Repetição parada: ${e.message}`)
        this.pararRepeticao()
      }
    }
    r.timer = setInterval(enviar, t)
    enviar()
    this.#mudou()
  }

  pararRepeticao () {
    if (!this.#repeticao) return
    clearInterval(this.#repeticao.timer)
    this.#repeticao = null
    this.#mudou()
  }
}

function escutar (servidor, p, host, nome) {
  return new Promise((resolve, reject) => {
    servidor.once('error', e => reject(new Error(`${nome} ${p}: ${explicar(e)}`)))
    servidor.listen({ port: p, host, exclusive: true }, () => { servidor.on('error', () => {}); resolve() })
  })
}

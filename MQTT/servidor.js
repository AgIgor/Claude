// Serve o painel e liga o navegador ao núcleo por WebSocket.
//   node servidor.js [--porta 8090] [--rede] [--abrir]
import http from 'node:http'
import { readFile } from 'node:fs/promises'
import { spawn } from 'node:child_process'
import { WebSocketServer } from 'ws'
import { Nucleo, enderecosLocais } from './nucleo.js'

const args = process.argv.slice(2)
const opcao = (nome, padrao) => { const i = args.indexOf(nome); return i < 0 ? padrao : args[i + 1] }
const PORTA = Number(opcao('--porta', 8090))
const REDE = args.includes('--rede')
const URL_PAINEL = `http://localhost:${PORTA}`

const ARQUIVOS = {
  '/': ['index.html', 'text/html'],
  '/painel.js': ['painel.js', 'text/javascript'],
  '/estilo.css': ['estilo.css', 'text/css']
}

// Sem isto, qualquer site aberto no navegador poderia comandar o painel.
const hostOk = h => REDE || [`localhost:${PORTA}`, `127.0.0.1:${PORTA}`].includes(h)
const origemOk = r => hostOk(r.headers.host) && r.headers.origin === `http://${r.headers.host}`

const servidor = http.createServer(async (req, res) => {
  if (!hostOk(req.headers.host)) { res.writeHead(403); return res.end() }
  if (req.url === '/quem') return res.end('mqtt-debug')
  const a = ARQUIVOS[req.url.split('?')[0]]
  if (!a) { res.writeHead(404); return res.end() }
  res.writeHead(200, {
    'Content-Type': a[1] + '; charset=utf-8',
    'Cache-Control': 'no-cache',
    'Content-Security-Policy': "default-src 'self'; img-src data:; frame-ancestors 'none'"
  })
  res.end(await readFile(new URL('./web/' + a[0], import.meta.url)))
})

const nucleo = new Nucleo()
const wss = new WebSocketServer({ server: servidor, path: '/painel', maxPayload: 16 * 1024 * 1024, verifyClient: i => origemOk(i.req) })
wss.on('error', () => {})

const ACOES = {
  broker: m => nucleo.iniciarBroker(m),
  conectar: m => nucleo.conectar(m),
  parar: () => nucleo.parar(),
  publicar: m => nucleo.publicar(m),
  repetir: m => nucleo.repetir(m),
  pararRepeticao: () => nucleo.pararRepeticao(),
  assinar: m => nucleo.assinar(m),
  cancelar: m => nucleo.cancelar(m),
  derrubar: m => nucleo.derrubar(m.id),
  limpar: () => { lote = []; nucleo.limparHistorico() }
}

wss.on('connection', ws => {
  ws.send(JSON.stringify({ t: 'estado', estado: nucleo.estado() }))
  // Os itens ainda no lote vão em seguida para todos; aqui só os anteriores.
  const enviados = nucleo.itens.slice(0, nucleo.itens.length - lote.length)
  ws.send(JSON.stringify({ t: 'itens', itens: enviados, inicio: true }))
  ws.on('error', () => {})
  ws.on('message', async dados => {
    let m
    try { m = JSON.parse(dados) } catch { return }
    let erro
    try {
      if (!Object.hasOwn(ACOES, m.acao)) throw new Error('Ação desconhecida')
      await ACOES[m.acao](m.dados ?? {})
    } catch (e) { erro = e.message }
    if (ws.readyState === 1) ws.send(JSON.stringify({ t: 'resposta', id: m.id, erro }))
  })
})

// Junta os itens para não afogar o navegador quando chegam milhares por segundo.
let lote = []
let estadoMudou = false
const todos = o => { const s = JSON.stringify(o); for (const c of wss.clients) if (c.readyState === 1) c.send(s) }
nucleo.on('item', i => { lote.push(i); if (lote.length > 5000) lote.shift() })
nucleo.on('estado', () => { estadoMudou = true })
nucleo.on('limpo', () => todos({ t: 'limpo' }))
setInterval(() => {
  if (lote.length) { todos({ t: 'itens', itens: lote }); lote = []; if (nucleo.estado().modo) estadoMudou = true }
  if (estadoMudou) { estadoMudou = false; todos({ t: 'estado', estado: nucleo.estado() }) }
}, 100)

const abrir = () => args.includes('--abrir') && spawn('cmd', ['/c', 'start', '', URL_PAINEL], { stdio: 'ignore', windowsHide: true })

servidor.on('error', async e => {
  if (e.code === 'EADDRINUSE') {
    const quem = await fetch(URL_PAINEL + '/quem').then(r => r.text()).catch(() => '')
    if (quem === 'mqtt-debug') { console.log('O painel já está aberto em ' + URL_PAINEL); abrir(); return setTimeout(() => process.exit(0), 500) }
    console.error(`A porta ${PORTA} está em uso. Tente: node servidor.js --porta 8095`)
  } else console.error(e.message)
  process.exit(1)
})
servidor.listen(PORTA, REDE ? '0.0.0.0' : '127.0.0.1', () => {
  console.log(`MQTT Debug: ${URL_PAINEL}`)
  if (REDE) for (const ip of enderecosLocais()) console.log(`  na rede:  http://${ip}:${PORTA}`)
  console.log('Feche esta janela (ou Ctrl+C) para encerrar.')
  abrir()
})

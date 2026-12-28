// Serve o painel só para este computador. As chaves ficam no navegador; este programa nunca as vê.
//   node servidor.js [--porta 8100] [--abrir]
import http from 'node:http'
import { readFile } from 'node:fs/promises'
import { spawn } from 'node:child_process'

const args = process.argv.slice(2), i = args.indexOf('--porta'), PORTA = i < 0 ? 8100 : Number(args[i + 1]), URL_PAINEL = `http://localhost:${PORTA}`
const ARQUIVOS = { '/': ['web/index.html', 'text/html'], '/painel.js': ['web/painel.js', 'text/javascript'], '/casa.js': ['js/casa.js', 'text/javascript'] }
const abre = () => args.includes('--abrir') && spawn('cmd', ['/c', 'start', '', URL_PAINEL], { detached: true, stdio: 'ignore' })

const s = http.createServer(async (req, res) => {
  const a = ARQUIVOS[req.url.split('?')[0]]
  if (![`localhost:${PORTA}`, `127.0.0.1:${PORTA}`].includes(req.headers.host) || !a) { res.writeHead(404); return res.end() }
  res.writeHead(200, { 'Content-Type': a[1] + '; charset=utf-8', 'Cache-Control': 'no-cache', 'X-Content-Type-Options': 'nosniff',
    'Content-Security-Policy': "default-src 'self'; style-src 'self' 'unsafe-inline'; connect-src ws: wss:; frame-ancestors 'none'" })
  res.end(await readFile(new URL(a[0], import.meta.url)))
})
s.on('error', e => {
  if (e.code !== 'EADDRINUSE') throw e
  console.log(`A porta ${PORTA} já está em uso. Se o painel já estiver aberto, use ${URL_PAINEL}`); abre(); setTimeout(() => process.exit(0), 500)
})
s.listen(PORTA, '127.0.0.1', () => { console.log('Painel em ' + URL_PAINEL); abre() })

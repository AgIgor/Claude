const $ = s => document.querySelector(s)
const MAX_ITENS = 5000
const MAX_LINHAS = 500 // linhas desenhadas; o filtro procura em todas as guardadas

let itens = []
let estado = null
let aba = 'mensagens'
let selecionada = null
let vista = 'auto'
let pausado = false
let topicos = new Map()
const abertos = new Set()
const fechados = new Set()

// ------------------------------------------------------------ utilidades

function el (tag, attrs = {}, ...filhos) {
  const e = document.createElement(tag)
  for (const [k, v] of Object.entries(attrs)) {
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v)
    else if (k === 'class') e.className = v
    else if (v === true) e.setAttribute(k, '')
    else if (v !== false && v != null) e.setAttribute(k, v)
  }
  e.append(...filhos.filter(f => f != null && f !== false))
  return e
}

const guardar = (k, v) => { try { localStorage.setItem('mqttdebug.' + k, JSON.stringify(v)) } catch {} }
const ler = (k, padrao) => { try { return JSON.parse(localStorage.getItem('mqttdebug.' + k)) ?? padrao } catch { return padrao } }

const p2 = (n, c = 2) => String(n).padStart(c, '0')
const hora = ms => { const d = new Date(ms); return `${p2(d.getHours())}:${p2(d.getMinutes())}:${p2(d.getSeconds())}.${p2(d.getMilliseconds(), 3)}` }
const duracao = ms => ms < 1000 ? `${ms} ms` : ms < 60000 ? `${(ms / 1000).toFixed(2).replace('.', ',')} s` : ms < 3600000 ? `${Math.floor(ms / 60000)} min ${Math.floor(ms / 1000) % 60} s` : `${Math.floor(ms / 3600000)} h ${Math.floor(ms / 60000) % 60} min`
const tamanho = b => b < 1024 ? `${b} B` : `${(b / 1024).toFixed(1).replace('.', ',')} KB`

const bytes = i => Uint8Array.from(atob(i.b64), c => c.charCodeAt(0))
const decod = new TextDecoder('utf-8', { fatal: true })
function texto (i) { // null quando não é texto
  if (i._t !== undefined) return i._t
  let t
  try { t = decod.decode(bytes(i), { stream: false }) } catch { t = i.cortado ? new TextDecoder().decode(bytes(i)) : null }
  if (t !== null && /[\0-\x08\x0e-\x1f]/.test(t)) t = null
  return (i._t = t)
}
const hex = (i, max = Infinity) => Array.from(bytes(i).slice(0, max), b => p2(b.toString(16))).join(' ')
const resumo = i => i.tam === 0 ? '(vazia)' : (texto(i)?.slice(0, 300) ?? hex(i, 48))

function despejo (i) {
  const b = bytes(i).slice(0, 4096)
  const l = []
  for (let k = 0; k < b.length; k += 8) {
    const f = [...b.slice(k, k + 8)]
    l.push(`${p2(k.toString(16), 4)}  ${f.map(x => p2(x.toString(16))).join(' ').padEnd(23)}  ${f.map(x => x > 31 && x < 127 ? String.fromCharCode(x) : '.').join('')}`)
  }
  return l.join('\n') + (i.tam > 4096 ? '\n…' : '')
}

function casa (filtro, topico) {
  const f = filtro.split('/'); const t = topico.split('/')
  for (let k = 0; k < f.length; k++) {
    if (f[k] === '#') return true
    if (k >= t.length || (f[k] !== '+' && f[k] !== t[k])) return false
  }
  return f.length === t.length
}

// ------------------------------------------------------------- servidor

let ws
let pedidos = new Map()
let nPedido = 0
function ligar () {
  ws = new WebSocket(`ws://${location.host}/painel`)
  ws.onmessage = e => {
    const m = JSON.parse(e.data)
    if (m.t === 'estado') { estado = m.estado; desenharEstado() }
    else if (m.t === 'itens') receber(m.itens, m.inicio)
    else if (m.t === 'limpo') { zerar(); desenharTudo() }
    else if (m.t === 'resposta') {
      const p = pedidos.get(m.id); pedidos.delete(m.id)
      if (m.erro) p?.reject(new Error(m.erro)); else p?.resolve()
    }
  }
  ws.onclose = () => {
    for (const p of pedidos.values()) p.reject(new Error('O programa foi fechado'))
    pedidos.clear()
    estado = null
    desenharEstado()
    setTimeout(ligar, 1500)
  }
}
function pedir (acao, dados) {
  return new Promise((resolve, reject) => {
    if (ws.readyState !== 1) return reject(new Error('O programa está fechado: abra o Iniciar.bat'))
    const id = ++nPedido
    pedidos.set(id, { resolve, reject })
    ws.send(JSON.stringify({ id, acao, dados }))
  })
}
async function tentar (onde, fn) {
  const e = $(onde)
  e.textContent = ''
  try { await fn(); return true } catch (x) { e.textContent = x.message; return false }
}

// --------------------------------------------------------------- estado

function desenharEstado () {
  const s = $('#situacao')
  const ligado = !!estado?.modo
  let cls = ''; let txt = 'Parado'
  if (!estado) { cls = 'ruim'; txt = 'O programa está fechado. Abra o Iniciar.bat.' } else if (estado.modo === 'broker') {
    cls = 'ok'; txt = `Broker no ar na porta ${estado.config.porta}`
  } else if (ligado) {
    const alvo = `${estado.config.host}:${estado.config.porta}`
    if (estado.situacao === 'conectado') { cls = 'ok'; txt = `Conectado em ${alvo}` }
    else if (estado.situacao === 'recusado') { cls = 'ruim'; txt = `${alvo} recusou: ${estado.erro}` }
    else { cls = 'espera'; txt = `Conectando em ${alvo}…${estado.erro ? ' ' + estado.erro : ''}` }
  }
  s.className = 'situacao ' + cls
  if (s.lastElementChild.textContent !== txt) s.lastElementChild.textContent = txt
  $('#parar').hidden = !ligado
  $('#parar').textContent = estado?.modo === 'cliente' ? 'Desconectar' : 'Parar broker'
  $('#ligar').hidden = ligado
  $('#ligado').hidden = !ligado
  const broker = estado?.modo === 'broker'
  $('[data-aba=clientes]').hidden = !broker
  if (!broker && aba === 'clientes') trocarAba('mensagens')
  $('#nClientes').textContent = broker ? estado.clientes.length : ''

  if (ligado) {
    const c = estado.config
    $('#tituloLigado').textContent = broker ? 'Aponte os aparelhos para' : 'Conexão'
    $('#blocoAssin').hidden = broker
    if (broker) {
      const ips = c.soLocal ? ['127.0.0.1'] : estado.enderecos.length ? estado.enderecos : ['127.0.0.1']
      trocar($('#resumo'), 'broker' + JSON.stringify([ips, c]),
        ...ips.map(ip => el('div', { class: 'enderecos' }, `mqtt://${ip}:${c.porta}`)),
        ...(c.portaWs ? ips.map(ip => el('div', { class: 'enderecos' }, `ws://${ip}:${c.portaWs}`)) : []),
        el('p', { class: 'nota' }, c.usuario ? `Login: ${c.usuario}` : c.soLocal ? 'Só programas deste computador entram.' : 'Sem login: qualquer aparelho da rede entra.'))
    } else {
      trocar($('#resumo'), 'cliente' + JSON.stringify(c),
        el('div', { class: 'enderecos' }, `${c.protocolo}://${c.host}:${c.porta}`),
        el('p', { class: 'nota' }, `Client ID ${c.clientId}, MQTT ${c.versao === 5 ? '5.0' : '3.1.1'}${c.usuario ? `, usuário ${c.usuario}` : ''}`))
      trocar($('#assinaturas'), JSON.stringify(estado.assinaturas), ...estado.assinaturas.map(a => el('li', {},
        el('span', { class: 't' }, a.topico),
        el('span', { class: a.situacao === 'recusada' ? 'erro' : 'nota' }, a.situacao === 'ativa' ? `QoS ${a.qos}` : a.situacao),
        el('button', { class: 'mini', onclick: () => tentar('#erroAssinar', () => pedir('cancelar', { topico: a.topico })) }, 'Cancelar'))))
    }
  }
  const r = estado?.repeticao
  $('#repetindo').hidden = !r
  $('#repetir').textContent = r ? 'Parar repetição' : 'Repetir a cada'
  if (r) $('#repetindo').textContent = `Repetindo ${r.topico} a cada ${duracao(r.ms)}, ${r.enviadas} enviadas`
  if (aba === 'clientes') desenharClientes()
  if (!itens.length) desenharMensagens()
}

// Só refaz quando muda, para não roubar foco nem cliques no meio.
function trocar (e, chave, ...filhos) {
  if (e._chave === chave) return
  e._chave = chave
  e.replaceChildren(...filhos)
}

function desenharClientes () {
  const cs = estado?.clientes ?? []
  const f = $('#filtro').value.trim().toLowerCase()
  const vis = cs.filter(c => !f || (c.id + ' ' + c.ip).toLowerCase().includes(f) || c.assinaturas.some(a => a.topico.toLowerCase().includes(f)))
  trocar($('#clientes'), JSON.stringify(vis) + cs.length, vis.length
    ? el('table', {},
      el('tr', {}, ...['Client ID', 'Origem', 'Desde', 'Publicou', 'Assina', ''].map(t => el('th', {}, t))),
      ...vis.map(c => el('tr', {},
        el('td', { class: 't' }, c.id),
        el('td', {}, c.ip, el('div', { class: 'nota' }, `MQTT ${c.versao}, ${c.via}`)),
        el('td', {}, hora(c.desde).slice(0, 8)),
        el('td', {}, String(c.mensagens)),
        el('td', { class: 't' }, ...c.assinaturas.map(a => el('div', {}, `${a.topico} (QoS ${a.qos})`)),
          !c.assinaturas.length && el('span', { class: 'nota' }, 'nada'),
          c.testamento && el('div', { class: 'nota' }, `testamento em ${c.testamento}`)),
        el('td', {}, el('button', { class: 'mini', onclick: () => pedir('derrubar', { id: c.id }).catch(() => {}) }, 'Derrubar')))))
    : el('p', { class: 'vazio' }, cs.length ? 'Nenhum cliente bate com o filtro.' : 'Nenhum cliente conectado ainda.'))
}

// ----------------------------------------------------------------- itens

function zerar () { itens = []; topicos = new Map(); selecionada = null; $('#detalhe').hidden = true }

const chegadas = [] // [hora, quantidade] para a taxa
function receber (novos, inicio) {
  if (inicio) { zerar(); $('#mensagens').replaceChildren() }
  let nMsg = 0
  for (const i of novos) {
    itens.push(i)
    if (i.tipo !== 'msg') continue
    nMsg++
    const t = topicos.get(i.topico) ?? { n: 0, ret: false }
    if (t.ultima) i._delta = i.h - t.ultima.h
    // Em modo cliente a própria publicação volta pela assinatura: não conta em dobro.
    if (i.dir === 'in' || estado?.modo !== 'cliente') t.n++
    if (i.ret) t.ret = i.tam > 0
    t.ultima = i
    topicos.set(i.topico, t)
  }
  if (itens.length > MAX_ITENS) itens.splice(0, itens.length - MAX_ITENS)
  if (nMsg && !inicio) chegadas.push([Date.now(), nMsg])
  if (inicio) return desenharTudo()
  if (aba === 'mensagens' && !pausado) acrescentar(novos)
  if (nMsg) {
    $('#nTopicos').textContent = topicos.size
    if (aba === 'topicos') agendarTopicos()
    if (selecionada && novos.some(i => i.topico === selecionada.topico)) agendarHistorico()
  }
}

setInterval(() => {
  const agora = Date.now()
  while (chegadas.length && agora - chegadas[0][0] > 5000) chegadas.shift()
  const n = chegadas.reduce((s, c) => s + c[1], 0) / 5
  $('#taxa').textContent = n ? `${n < 10 ? n.toFixed(1).replace('.', ',') : Math.round(n)} msg/s` : ''
}, 1000)

function passa (i) {
  if (i.tipo === 'ev' && !$('#verEventos').checked) return false
  const f = $('#filtro').value.trim()
  if (!f) return true
  if (i.tipo === 'msg' && /[+#/]/.test(f) && casa(f, i.topico)) return true
  const b = f.toLowerCase()
  return [i.topico, i.cli, i.tipo === 'ev' ? i.texto : texto(i)].some(s => s?.toLowerCase().includes(b))
}

function linha (i) {
  if (i.tipo === 'ev') {
    return el('div', { class: 'm ev ' + i.nivel }, el('span', { class: 'h' }, hora(i.h)), el('span'),
      el('span', { class: 'txt' }, i.cli && el('b', {}, i.cli + '  '), i.texto))
  }
  const extras = [i.cli, i.qos ? `QoS ${i.qos}` : null, i.ret ? 'retida' : null, i.dup ? 'duplicada' : null].filter(Boolean).join(', ')
  const e = el('button', { class: 'm' + (i === selecionada ? ' sel' : ''), onclick: () => selecionar(i) },
    el('span', { class: 'h' }, hora(i.h)),
    el('span', { class: 'd', title: i.dir === 'out' ? 'enviada por este painel' : 'recebida' }, i.dir === 'out' ? '↑' : '↓'),
    el('span', { class: 't', title: i.topico }, i.topico), el('span', { class: 'p' }, resumo(i)), el('span', { class: 'x' }, extras))
  e._item = i
  return e
}

function acrescentar (novos) {
  const vis = novos.filter(passa).slice(-MAX_LINHAS)
  if (!vis.length) return
  const cx = $('#mensagens')
  cx.querySelector('.vazio')?.remove()
  const antes = cx.scrollTop
  const altura = cx.scrollHeight
  cx.style.overflowAnchor = 'none'
  cx.prepend(...vis.reverse().map(linha))
  if (antes > 0) cx.scrollTop = antes + cx.scrollHeight - altura // quem rolou para ler não perde o lugar
  while (cx.childElementCount > MAX_LINHAS) cx.lastElementChild.remove()
}

function desenharMensagens () {
  const cx = $('#mensagens')
  const vis = itens.filter(passa).slice(-MAX_LINHAS).reverse()
  cx.replaceChildren(...vis.map(linha))
  if (!vis.length) {
    cx.append(el('p', { class: 'vazio' }, itens.length ? 'Nada bate com o filtro.'
      : estado?.modo ? 'Esperando mensagens. Publique algo ao lado ou ligue um aparelho.'
        : 'Hospede um broker aqui ou conecte em um que já existe. O tráfego aparece nesta lista.'))
  }
}

// --------------------------------------------------------------- tópicos

let topicosAgendado = false
function agendarTopicos () {
  if (topicosAgendado) return
  topicosAgendado = true
  setTimeout(() => { topicosAgendado = false; if (aba === 'topicos') desenharTopicos() }, 300)
}

function desenharTopicos () {
  const f = $('#filtro').value.trim()
  const raiz = { filhos: new Map(), n: 0 }
  for (const [t, d] of topicos) {
    if (f && !(casa(f, t) || t.toLowerCase().includes(f.toLowerCase()) || texto(d.ultima)?.toLowerCase().includes(f.toLowerCase()))) continue
    let no = raiz; let cam = ''
    for (const [k, parte] of t.split('/').entries()) {
      cam = k ? cam + '/' + parte : parte
      if (!no.filhos.has(parte)) no.filhos.set(parte, { nome: parte, cam, filhos: new Map(), n: 0 })
      no = no.filhos.get(parte)
      no.n += d.n
    }
    no.dado = d
  }
  const linhas = []
  const andar = (no, nivel) => {
    for (const k of [...no.filhos.values()].sort((a, b) => a.nome.localeCompare(b.nome, 'pt-BR', { numeric: true }))) {
      const pasta = k.filhos.size > 0
      const aberto = pasta && (f || abertos.has(k.cam) || (nivel < 3 && !fechados.has(k.cam)))
      const e = el('button', {
        class: 'no' + (k.dado && selecionada?.topico === k.cam ? ' sel' : ''), 'data-cam': k.cam, 'aria-expanded': pasta ? String(!!aberto) : null,
        onclick: ev => {
          if (k.dado && !ev.target.classList.contains('seta')) return selecionar(k.dado.ultima)
          if (aberto) { abertos.delete(k.cam); fechados.add(k.cam) } else { fechados.delete(k.cam); abertos.add(k.cam) }
          desenharTopicos()
        }
      },
      el('span', { class: 'seta' }, pasta ? (aberto ? '▾' : '▸') : ''), el('span', { class: 'nome' }, k.nome || '(vazio)'),
      el('span', { class: 'val' }, k.dado ? resumo(k.dado.ultima) : ''),
      el('span', { class: 'x' }, `${k.dado?.ret ? 'retida, ' : ''}${k.n}`))
      e.style.setProperty('--nivel', nivel)
      linhas.push(e)
      if (aberto) andar(k, nivel + 1)
    }
  }
  andar(raiz, 0)
  const foco = document.activeElement?.dataset?.cam
  $('#topicos').replaceChildren(...linhas)
  if (foco !== undefined) linhas.find(l => l.dataset.cam === foco)?.focus({ preventScroll: true })
  if (!linhas.length) $('#topicos').append(el('p', { class: 'vazio' }, topicos.size ? 'Nenhum tópico bate com o filtro.' : 'Os tópicos aparecem aqui conforme as mensagens chegam.'))
  $('#nTopicos').textContent = topicos.size || ''
}

// --------------------------------------------------------------- detalhe

function selecionar (i) {
  selecionada = i
  for (const e of document.querySelectorAll('.m.sel, .no.sel')) e.classList.remove('sel')
  for (const e of $('#mensagens').children) if (e._item === i) e.classList.add('sel')
  for (const e of $('#topicos').children) if (e.dataset.cam === i.topico) e.classList.add('sel')
  desenharDetalhe()
}

let histAgendado = false
function agendarHistorico () {
  if (histAgendado) return
  histAgendado = true
  setTimeout(() => {
    histAgendado = false
    if (!selecionada) return
    // Na aba Tópicos o detalhe acompanha o último valor; em Mensagens fica na escolhida.
    if (aba === 'topicos') { selecionada = topicos.get(selecionada.topico)?.ultima ?? selecionada; desenharDetalhe() } else desenharHistorico()
  }, 300)
}

function desenharDetalhe () {
  const i = selecionada
  const d = $('#detalhe')
  d.hidden = !i
  if (!i) return
  const t = texto(i)
  let json
  try { const o = JSON.parse(t); if (o && typeof o === 'object') json = JSON.stringify(o, null, 2) } catch {}
  const opcoes = [json && 'JSON', t !== null && 'Texto', 'Hex'].filter(Boolean)
  const v = opcoes.includes(vista) ? vista : opcoes[0]
  const conteudo = v === 'JSON' ? json : v === 'Texto' ? t : despejo(i)
  const info = [i.dir === 'out' ? 'Enviada por este painel' : i.cli ? `De ${i.cli}` : 'Recebida', `às ${hora(i.h)}`, tamanho(i.tam), `QoS ${i.qos}`, i.ret && 'retida', i.dup && 'duplicada'].filter(Boolean).join(', ')
  const repetida = () => { const f = $('#fPublicar'); f.topico.value = i.topico; f.formato.value = t === null ? 'hex' : 'texto'; f.carga.value = t ?? hex(i); f.qos.value = i.qos; f.reter.checked = i.ret; f.carga.focus() }
  d.replaceChildren(
    el('div', { class: 'topo' }, el('h2', {}, i.topico), el('button', { class: 'mini', onclick: () => { selecionada = null; d.hidden = true; for (const e of document.querySelectorAll('.sel')) e.classList.remove('sel') } }, 'Fechar')),
    el('p', { class: 'nota' }, info),
    el('div', { class: 'linha' },
      ...opcoes.map(o => el('button', { class: 'mini', 'aria-pressed': String(o === v), onclick: () => { vista = o; desenharDetalhe() } }, o)),
      el('button', { class: 'mini', onclick: async e => { const b = e.target; try { await navigator.clipboard.writeText(conteudo); b.textContent = 'Copiado' } catch { b.textContent = 'Não deu para copiar' } } }, 'Copiar'),
      !i.cortado && el('button', { class: 'mini', onclick: repetida }, 'Usar para publicar'),
      topicos.get(i.topico)?.ret && el('button', { class: 'mini', title: 'Publica uma mensagem vazia com retenção, que apaga a retida', onclick: () => tentar('#erroPublicar', () => pedir('publicar', { topico: i.topico, texto: '', reter: true })) }, 'Apagar retida')),
    el('pre', {}, i.tam ? conteudo : '(vazia)'),
    i.cortado ? el('p', { class: 'nota' }, `Mostrando os primeiros 64 KB de ${tamanho(i.tam)}.`) : '',
    el('h3', {}, 'Últimas neste tópico'), el('div', { class: 'hist' }))
  desenharHistorico()
}

function desenharHistorico () {
  const h = $('#detalhe .hist')
  if (!h || !selecionada) return
  const doTopico = itens.filter(i => i.tipo === 'msg' && i.topico === selecionada.topico).slice(-30).reverse()
  h.replaceChildren(...doTopico.flatMap(i => [
    el('span', {}, hora(i.h)), el('span', { class: 'x', title: 'tempo desde a anterior' }, i._delta === undefined ? '' : '+' + duracao(i._delta)), el('span', {}, (i.dir === 'out' ? '↑ ' : '') + resumo(i))]))
}

function desenharTudo () { desenharMensagens(); desenharTopicos(); desenharDetalhe(); if (aba === 'clientes') desenharClientes() }

// -------------------------------------------------------------- controles

function trocarAba (a) {
  aba = a
  for (const b of document.querySelectorAll('[data-aba]')) b.setAttribute('aria-pressed', String(b.dataset.aba === a))
  for (const n of ['mensagens', 'topicos', 'clientes']) $('#' + n).hidden = n !== a
  for (const e of document.querySelectorAll('[data-na]')) e.hidden = e.dataset.na !== a
  if (a === 'mensagens') { if (!pausado) desenharMensagens() } else if (a === 'topicos') desenharTopicos(); else desenharClientes()
}
for (const b of document.querySelectorAll('[data-aba]')) b.onclick = () => trocarAba(b.dataset.aba)

let tFiltro
$('#filtro').oninput = () => { clearTimeout(tFiltro); tFiltro = setTimeout(() => aba === 'mensagens' ? desenharMensagens() : aba === 'topicos' ? desenharTopicos() : desenharClientes(), 150) }
$('#verEventos').onchange = desenharMensagens
$('#pausar').onclick = e => {
  pausado = !pausado
  e.target.setAttribute('aria-pressed', String(pausado))
  e.target.textContent = pausado ? 'Continuar' : 'Pausar'
  if (!pausado) desenharMensagens()
}
$('#limpar').onclick = () => pedir('limpar').catch(() => {})
$('#parar').onclick = () => pedir('parar').catch(() => {})

$('#exportar').onchange = e => {
  const tipo = e.target.value
  e.target.value = ''
  const lista = itens.filter(passa).map(i => ({
    hora: new Date(i.h).toISOString(), tipo: i.tipo === 'ev' ? 'evento' : i.dir === 'out' ? 'enviada' : 'recebida',
    cliente: i.cli ?? '', topico: i.topico ?? '', qos: i.qos ?? '', retida: i.ret ?? '', bytes: i.tam ?? '',
    formato: i.tipo === 'ev' || texto(i) !== null ? 'texto' : 'hex', conteudo: i.tipo === 'ev' ? i.texto : texto(i) ?? hex(i)
  }))
  // Aspas protegem o CSV; o apóstrofo evita que o Excel execute um payload como fórmula.
  const cel = v => typeof v === 'number' ? v : '"' + String(v).replace(/^(?=[=@\t\r]|[+-](?![\d.]+$))/, "'").replaceAll('"', '""') + '"'
  const cab = ['hora', 'tipo', 'cliente', 'topico', 'qos', 'retida', 'bytes', 'formato', 'conteudo']
  const s = tipo === 'json' ? JSON.stringify(lista, null, 2) : '\ufeff' + [cab.join(';'), ...lista.map(l => cab.map(c => cel(l[c])).join(';'))].join('\r\n')
  const url = URL.createObjectURL(new Blob([s], { type: tipo === 'json' ? 'application/json' : 'text/csv' }))
  el('a', { href: url, download: `mqtt-${new Date().toISOString().slice(0, 19).replace(/[T:]/g, '-')}.${tipo}` }).click()
  setTimeout(() => URL.revokeObjectURL(url), 5000)
}

// formulários de ligação
const fB = $('#fBroker'); const fC = $('#fCliente')
const dadosDe = f => Object.fromEntries([...f.elements].filter(e => e.name).map(e => [e.name, e.type === 'checkbox' ? e.checked : e.value]))
function preencher (f, d) { for (const e of f.elements) if (e.name && d[e.name] !== undefined) e.type === 'checkbox' ? (e.checked = d[e.name]) : (e.value = d[e.name]) }
const semSenha = ({ senha, ...d }) => d

function trocarModo (m) {
  for (const b of document.querySelectorAll('[data-modo]')) b.setAttribute('aria-pressed', String(b.dataset.modo === m))
  fB.hidden = m !== 'broker'; fC.hidden = m === 'broker'
  $('#erroLigar').textContent = ''
  guardar('modo', m)
}
for (const b of document.querySelectorAll('[data-modo]')) b.onclick = () => trocarModo(b.dataset.modo)

const PORTAS = { mqtt: '1883', mqtts: '8883', ws: '9001', wss: '443' }
function ajustarProtocolo () {
  const p = fC.protocolo.value
  $('[data-so=ws]').hidden = !p.startsWith('ws')
  $('[data-so=tls]').hidden = !['mqtts', 'wss'].includes(p)
}
fC.protocolo.onchange = () => { if (Object.values(PORTAS).includes(fC.porta.value)) fC.porta.value = PORTAS[fC.protocolo.value]; ajustarProtocolo() }

fB.onsubmit = e => {
  e.preventDefault()
  const d = dadosDe(fB)
  guardar('broker', semSenha(d))
  tentar('#erroLigar', () => pedir('broker', d))
}
fC.onsubmit = e => {
  e.preventDefault()
  const d = dadosDe(fC)
  guardar('cliente', semSenha(d))
  const assinaturas = d.assinar.split(',').map(t => t.trim()).filter(Boolean).map(topico => ({ topico, qos: 0 }))
  tentar('#erroLigar', () => pedir('conectar', { ...d, assinaturas }))
}

let perfis = ler('perfis', {})
function desenharPerfis (atual = '') {
  $('#perfis').replaceChildren(el('option', { value: '' }, 'Conexões salvas'), ...Object.keys(perfis).sort().map(n => el('option', { value: n }, n)))
  $('#perfis').value = atual
  $('#apagarPerfil').disabled = !atual
}
$('#perfis').onchange = e => { const p = perfis[e.target.value]; if (p) { fC.senha.value = ''; preencher(fC, p); ajustarProtocolo() } $('#apagarPerfil').disabled = !p }
$('#salvarPerfil').onclick = () => {
  if (!fC.host.value) return fC.host.reportValidity()
  const nome = `${fC.usuario.value ? fC.usuario.value + '@' : ''}${fC.host.value}:${fC.porta.value}`
  perfis = { ...perfis, [nome]: semSenha(dadosDe(fC)) }
  guardar('perfis', perfis); desenharPerfis(nome)
}
$('#apagarPerfil').onclick = () => { delete perfis[$('#perfis').value]; guardar('perfis', perfis); desenharPerfis() }

$('#fAssinar').onsubmit = async e => {
  e.preventDefault()
  const f = e.target
  if (await tentar('#erroAssinar', () => pedir('assinar', dadosDe(f)))) f.topico.value = ''
}

// publicar
const fP = $('#fPublicar')
const msgDoForm = () => { const d = dadosDe(fP); return { topico: d.topico, [d.formato]: d.carga, qos: d.qos, reter: d.reter } }
fP.onsubmit = e => { e.preventDefault(); guardar('publicar', dadosDe(fP)); tentar('#erroPublicar', () => pedir('publicar', msgDoForm())) }
$('#repetir').onclick = () => tentar('#erroPublicar', () => estado?.repeticao ? pedir('pararRepeticao') : pedir('repetir', { ...msgDoForm(), ms: fP.ms.value }))
fP.topico.onfocus = () => $('#topicosVistos').replaceChildren(...[...topicos.keys()].sort().slice(0, 500).map(t => el('option', { value: t })))
fP.carga.onkeydown = e => { if (e.key === 'Enter' && e.ctrlKey) fP.requestSubmit() }

let salvas = ler('salvas', [])
function desenharSalvas () {
  $('#salvas').replaceChildren(...salvas.map((s, k) => el('li', {},
    el('button', { class: 't', title: 'Carregar no formulário', onclick: () => preencher(fP, s) }, s.topico, el('div', { class: 'nota' }, s.carga.slice(0, 60))),
    el('button', { class: 'mini', onclick: () => { preencher(fP, s); fP.requestSubmit() } }, 'Enviar'),
    el('button', { class: 'mini', onclick: () => { salvas.splice(k, 1); guardar('salvas', salvas); desenharSalvas() } }, 'Apagar'))))
}
$('#salvarMsg').onclick = () => {
  if (!fP.topico.value) return fP.topico.reportValidity()
  salvas.push(dadosDe(fP)); guardar('salvas', salvas); desenharSalvas()
}

preencher(fB, ler('broker', {})); preencher(fC, ler('cliente', {})); preencher(fP, ler('publicar', {}))
trocarModo(ler('modo', 'broker')); ajustarProtocolo(); desenharPerfis(); desenharSalvas()
ligar()

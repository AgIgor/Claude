// Aparelhos de mentira para experimentar o painel sem placa. Serve de modelo para programas no PC.
//   node exemplos/simulado.js [luz|geladeira] [servidor wss://...]
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { Aparelho, SERVIDOR } from '../js/casa.js'

const qual = process.argv[2] || 'luz', servidor = process.argv[3] || SERVIDOR
const pasta = new URL('../dados/', import.meta.url), arq = new URL(`simulado-${qual}.json`, pasta); mkdirSync(pasta, { recursive: true })
let dados = {}; try { dados = JSON.parse(readFileSync(arq)) } catch {}

const TIPOS = {
  luz: { nome: 'Luz simulada', campos: [{ c: 'luz', n: 'Luz', t: 'liga', rw: 1 }, { c: 'brilho', n: 'Brilho', t: 'num', min: 0, max: 100, u: '%', rw: 1 }, { c: 'cena', n: 'Cena', t: 'opcao', op: ['normal', 'noite', 'festa'], rw: 1 }], estado: { luz: false, brilho: 80, cena: 'normal' } },
  geladeira: { nome: 'Geladeira simulada', campos: [{ c: 'temp', n: 'Refrigerador', t: 'num', u: '°C' }, { c: 'porta', n: 'Porta aberta', t: 'liga' }, { c: 'alvo', n: 'Temperatura desejada', t: 'num', min: 1, max: 8, u: '°C', rw: 1 }, { c: 'degelo', n: 'Iniciar degelo', t: 'botao', rw: 1 }], estado: { temp: 4.2, porta: false, alvo: 4 } }
}
const { nome, campos, estado } = TIPOS[qual]
const a = new Aparelho({ dados, salva: () => writeFileSync(arq, JSON.stringify(dados)), servidor, nome, tipo: qual, campos,
  evento: e => { if (e.k === 'conexao') console.log(e.ligado ? 'conectado' : 'sem conexão ' + (e.motivo || '')); if (e.k === 'pareado') console.log('pareado'); if (e.k === 'esquecido') console.log('saiu da casa; código novo:', a.codigo) },
  comando (d) {
    for (const [c, v] of Object.entries(d)) { const x = campos.find(x => x.c === c && x.rw); if (!x) throw new Error('campo desconhecido: ' + c); if (x.t === 'num' && !(v >= x.min && v <= x.max)) throw new Error(`${x.n}: de ${x.min} a ${x.max}`); if (x.t !== 'botao') a.estado[c] = v }
    console.log('comando', d)
  },
  recebe: (apelido, d, online) => console.log(apelido, online ? 'ligado' : 'desconectado', d) })
a.estado = estado; a.liga()
if (!a.pareado) console.log('Código para o painel:', a.codigo)
if (qual === 'geladeira') setInterval(() => a.muda({ temp: Math.round((a.estado.alvo + Math.random() - 0.5) * 10) / 10 }), 10000)
process.on('SIGINT', () => a.desliga().then(() => process.exit()))

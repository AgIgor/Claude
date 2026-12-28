import { Controlador, PedidoDeControle, SERVIDOR } from './casa.js';
const $ = s => document.querySelector(s), CHAVE = 'casa-mqtt', D = $('#d');
// Nomes e valores vêm dos aparelhos: entram sempre como texto, nunca como HTML.
const h = (tag, p = {}, ...f) => { const e = document.createElement(tag); for (const [k, v] of Object.entries(p)) if (k in e) e[k] = v; else e.setAttribute(k, v); e.append(...f.filter(x => x != null)); return e; };
const L = JSON.parse(localStorage.getItem(CHAVE) || '{}'); L.casa ||= {}; L.rede ||= {servidor:SERVIDOR, usuario:'', senha:''};
const salva = () => localStorage.setItem(CHAVE, JSON.stringify(L));
let c, pedido, somAviso;
const aviso = t => { $('#aviso').textContent = t; clearTimeout(somAviso); somAviso = setTimeout(() => $('#aviso').textContent = '', 5000); };
const tenta = async (f, bom) => { try { const r = await f(); if (bom) aviso(bom); return r ?? true; } catch (e) { aviso(e.message); return false; } };

// ---------------------------------------------------------------- lista
const cartoes = new Map(), velhos = new Set();
function valor(v, x = {}) { return v == null ? '–' : typeof v === 'boolean' ? (x.t === 'liga' ? (v ? 'Sim' : 'Não') : String(v)) : typeof v === 'number' ? v.toLocaleString('pt-BR') + (x.u ? ' ' + x.u : '') : typeof v === 'object' ? JSON.stringify(v) : String(v); }
function campo(a, x) {
  const v = a.dados[x.c], nome = x.n || x.c, manda = v => tenta(() => c.comanda(a.id, {[x.c]:v})).then(ok => { if (!ok) desenha(a.id, true); });
  const pe = {disabled:!a.online, 'aria-label':nome}; let e;
  if (!x.rw) e = h('b', {}, valor(v, x));
  else if (x.t === 'liga') e = h('input', {...pe, type:'checkbox', className:'chave', role:'switch', checked:!!v, onchange:ev => manda(ev.target.checked)});
  else if (x.t === 'botao') return h('div', {className:'linha'}, h('button', {...pe, style:'width:100%', onclick:() => manda(true)}, nome));
  else if (x.t === 'opcao') { e = h('select', {...pe, onchange:ev => { manda(ev.target.value); ev.target.blur(); }}, ...(x.op || []).map(o => h('option', {}, o))); e.value = v; }
  else if (x.t === 'num' && x.min != null && x.max != null) {
    const o = h('output', {}, valor(v, x));
    e = h('span', {className:'faixa'}, h('input', {...pe, type:'range', min:x.min, max:x.max, step:x.passo || 1, value:v ?? x.min, oninput:ev => o.textContent = valor(+ev.target.value, x), onchange:ev => { manda(+ev.target.value); ev.target.blur(); }}), o);
  } else e = h('input', {...pe, value:v ?? '', onchange:ev => {
    const n = x.t === 'num' ? Number(ev.target.value.replace(',', '.')) : ev.target.value; ev.target.blur();
    if (Number.isNaN(n)) { aviso('Digite um número.'); desenha(a.id, true); } else manda(n); }});
  return h('div', {className:'linha'}, h('span', {}, nome), e);
}
function desenha(id, forca) {
  const a = c.aparelhos.get(id); let e = cartoes.get(id);
  if (!a) { e?.remove(); cartoes.delete(id); return vazio(); }
  // não troca o controle enquanto a pessoa mexe nele
  if (!forca && e && e.contains(document.activeElement) && document.activeElement.matches('input:not([type=checkbox]),select')) { velhos.add(id); return; }
  const foco = e?.contains(document.activeElement) ? document.activeElement.getAttribute('aria-label') : null;
  const conhecidos = new Set(a.campos.map(x => x.c)), extras = Object.keys(a.dados).filter(k => !conhecidos.has(k)).map(k => ({c:k}));
  const n = h('article', {className:'ap' + (a.online ? '' : ' fora')},
    h('div', {}, h('h2', {}, a.nome), a.online ? null : h('span', {className:'dim'}, 'desconectado'), h('button', {'aria-label':'Opções de ' + a.nome, onclick:() => opcoes(id)}, '⋯')),
    h('div', {className:'campos'}, ...[...a.campos, ...extras].map(x => campo(a, x))));
  if (e) e.replaceWith(n); else {
    if (!cartoes.size) $('#lista').replaceChildren();
    $('#lista').append(n);
  }
  cartoes.set(id, n); if (foco) [...n.querySelectorAll('[aria-label]')].find(x => x.getAttribute('aria-label') === foco)?.focus();
}
$('#lista').addEventListener('focusout', () => setTimeout(() => { for (const id of [...velhos]) { velhos.delete(id); desenha(id); } }));
function vazio() {
  if (cartoes.size) return;
  $('#lista').replaceChildren(h('div', {className:'vazio'}, h('h2', {}, 'Nenhum aparelho por aqui'), h('p', {className:'dim'}, 'Ligue o aparelho, veja o código que ele mostra e use “Adicionar aparelho”.')));
}

// ---------------------------------------------------------------- janelas
function janela(titulo, corpo, botoes = []) {
  D.replaceChildren(h('h2', {}, titulo), ...corpo, h('div', {className:'pe'}, ...botoes)); if (!D.open) D.showModal();
}
const fecha = (t = 'Fechar') => h('button', {onclick:() => D.close()}, t);
const texto = (rotulo, p = {}) => { const i = h('input', {autocomplete:'off', spellcheck:false, ...p}); return {i, e:h('label', {}, h('span', {}, rotulo), i)}; };
D.addEventListener('cancel', e => { if (!c.temCasa) e.preventDefault(); });
D.addEventListener('close', () => { if (c.pareando) c.cancelaPareamento(); });

function inicio() {
  janela('Bem-vindo', [h('p', {}, 'Uma casa é o conjunto de chaves dos seus aparelhos. Ela é criada aqui e nunca passa aberta pelo servidor.')], [
    h('button', {onclick:restaurar}, 'Restaurar cópia'), h('button', {onclick:entrar}, 'Entrar numa casa'), h('button', {className:'cor', onclick:() => { c.criaCasa(); D.close(); recomeca(); }}, 'Criar casa')]);
}
function recomeca() { c.faz(() => c.recomeca()); mostra(); }
function entrar() {
  pedido = new PedidoDeControle({...L.rede, evento:e => { if (e.k === 'conexao') st.textContent = e.ligado ? 'Esperando o outro controlador…' : 'Sem conexão com o servidor. Tentando de novo…'; }});
  const st = h('p', {className:'dim', role:'status'}, 'Conectando…'), volta = () => { pedido.desliga(); pedido = null; inicio(); };
  janela('Entrar numa casa', [h('p', {}, 'No outro controlador, abra Ajustes, escolha “Adicionar controlador” e digite:'), h('div', {className:'codigo'}, pedido.codigo), st], [h('button', {onclick:volta}, 'Voltar')]);
  pedido.liga(); pedido.pronto.then(raiz => { L.casa.raiz = raiz; salva(); D.close(); recomeca(); aviso('Pronto: este controlador entrou na casa.'); });
}
function restaurar() {
  const arq = h('input', {type:'file', accept:'.json', style:'padding:9px 12px'}), s = texto('Senha da cópia', {type:'password'});
  janela('Restaurar cópia', [h('label', {}, h('span', {}, 'Arquivo'), arq), s.e], [h('button', {onclick:inicio}, 'Voltar'), h('button', {className:'cor', onclick:async () => {
    if (!arq.files[0]) return aviso('Escolha o arquivo.');
    if (await tenta(async () => c.restaura(await arq.files[0].text(), s.i.value), 'Casa restaurada.')) { D.close(); mostra(); }
  }}, 'Restaurar')]);
}
function adicionar(controlador) {
  const cod = texto('Código', {placeholder:'xxxx-xxxx-xxxx-xxxx', maxLength:24}), st = h('p', {className:'dim', role:'status'});
  const b = h('button', {className:'cor', onclick:async () => {
    b.disabled = true; st.className = 'dim'; st.textContent = 'Procurando… pode levar alguns segundos.';
    try { await c.parear(cod.i.value, {controlador}); D.close(); aviso(controlador ? 'Controlador adicionado.' : 'Aparelho adicionado.'); }
    catch (e) { st.className = 'mal'; st.textContent = e.message; b.disabled = false; }
  }}, 'Adicionar');
  janela(controlador ? 'Adicionar controlador' : 'Adicionar aparelho', [h('p', {}, controlador ? 'Quem entrar como controlador terá as chaves de toda a casa. Digite o código que ele mostra.' : 'Digite o código que o aparelho mostra na serial, na tela ou na página dele.'), cod.e, st], [fecha('Cancelar'), b]);
  cod.i.focus(); cod.i.onkeydown = e => { if (e.key === 'Enter') b.click(); };
}
function opcoes(id) {
  const a = c.aparelhos.get(id), nome = texto('Nome', {value:a.nome, maxLength:30}), outros = [...c.aparelhos.values()].filter(x => x.id !== id);
  const quem = v => c.aparelhos.get(v.id)?.nome || v.ap;
  const vinc = a.vinculos.map(v => h('div', {className:'linha'}, h('span', {}, `${quem(v)} (${v.ap})`, h('span', {className:'dim'}, v.cmd ? ' lê e comanda' : ' só lê')), h('button', {className:'mal', onclick:() => tenta(() => c.desvincula(id, v.id), 'Vínculo desfeito.').then(ok => ok && D.close())}, 'Desfazer')));
  janela(a.nome, [nome.e, h('h3', {}, 'Outros aparelhos que ele acompanha'), ...(vinc.length ? vinc : [h('p', {className:'dim'}, 'Nenhum.')]), outros.length ? h('button', {onclick:() => vincular(id, outros)}, 'Vincular aparelho') : null].filter(Boolean),
    [h('button', {className:'mal', onclick:() => remover(id)}, 'Remover'), fecha(), h('button', {className:'cor', onclick:() => tenta(() => c.renomeia(id, nome.i.value.trim()), 'Nome salvo.').then(ok => ok && D.close())}, 'Salvar nome')]);
}
function vincular(id, outros) {
  const sel = h('select', {onchange:() => sugere()}, ...outros.map(x => h('option', {value:x.id}, x.nome))), ap = texto('Apelido usado no programa do aparelho', {maxLength:15}), cmd = h('input', {type:'checkbox'});
  const sugere = () => ap.i.value = (c.aparelhos.get(sel.value).tipo || 'aparelho').toLowerCase().replace(/[^a-z0-9_-]/g, '').slice(0, 15); sugere();
  janela('Vincular aparelho', [h('p', {}, `“${c.aparelhos.get(id).nome}” vai receber os dados do aparelho escolhido.`), h('label', {}, h('span', {}, 'Aparelho'), sel), ap.e, h('label', {className:'op'}, cmd, h('span', {}, 'Também pode mandar comandos'))],
    [h('button', {onclick:() => opcoes(id)}, 'Voltar'), h('button', {className:'cor', onclick:() => tenta(() => c.vincula(id, sel.value, ap.i.value, cmd.checked), 'Vínculo criado.').then(ok => ok && D.close())}, 'Vincular')]);
}
function remover(id) {
  const a = c.aparelhos.get(id);
  janela(`Remover ${a.nome}?`, [h('p', {}, a.online ? 'Ele apaga as chaves e mostra um código novo.' : 'Ele está desconectado, então some daqui mas continua com as chaves dele. Se alguém pode estar com o aparelho, refaça também os que ele comandava.')],
    [fecha('Cancelar'), h('button', {className:'cor', onclick:() => tenta(() => c.remove(id, {forcar:!a.online}), 'Aparelho removido.').then(ok => ok && D.close())}, 'Remover')]);
}
function ajustes() {
  const s = texto('Servidor (wss://…)', {value:L.rede.servidor}), u = texto('Usuário (se tiver)', {value:L.rede.usuario}), p = texto('Senha', {value:L.rede.senha, type:'password'});
  janela('Ajustes', [h('p', {className:'dim'}, 'Os aparelhos precisam usar o mesmo servidor.'), s.e, u.e, p.e, h('h3', {}, 'Casa'),
    h('div', {className:'pe', style:'justify-content:flex-start;margin-top:8px'}, h('button', {onclick:() => adicionar(true)}, 'Adicionar controlador'), h('button', {onclick:copiar}, 'Salvar cópia'), h('button', {className:'mal', onclick:apagar}, 'Apagar deste navegador'))],
  [fecha('Cancelar'), h('button', {className:'cor', onclick:() => {
    if (!/^wss?:\/\/./.test(s.i.value.trim())) return aviso('O endereço começa com wss:// (ou ws:// na sua rede).');
    L.rede = {servidor:s.i.value.trim(), usuario:u.i.value, senha:p.i.value}; salva(); Object.assign(c, L.rede); D.close(); recomeca();
  }}, 'Salvar')]);
}
function copiar() {
  const s = texto('Senha da cópia (8 letras ou mais)', {type:'password'});
  janela('Salvar cópia', [h('p', {}, 'Sem a cópia ou outro controlador, limpar o navegador obriga a parear tudo de novo. Quem tiver o arquivo e a senha controla a casa.'), s.e], [fecha('Cancelar'), h('button', {className:'cor', onclick:() => tenta(async () => {
    const u = URL.createObjectURL(new Blob([await c.copia(s.i.value)], {type:'application/json'})); h('a', {href:u, download:'casa-mqtt.json'}).click(); setTimeout(() => URL.revokeObjectURL(u), 1000); D.close();
  }, 'Cópia salva nos downloads.')}, 'Salvar')]);
}
function apagar() {
  janela('Apagar a casa deste navegador?', [h('p', {}, 'As chaves somem daqui. Os aparelhos continuam funcionando com os outros controladores; sem nenhum outro e sem cópia, será preciso parear todos de novo.')],
    [fecha('Cancelar'), h('button', {className:'cor', onclick:() => { localStorage.removeItem(CHAVE); c.salva = () => {}; location.reload(); }}, 'Apagar')]);
}

// ---------------------------------------------------------------- partida
const mostra = () => { $('#mais').hidden = $('#ajustes').hidden = !c.temCasa; vazio(); };
c = new Controlador({...L.rede, dados:L.casa, salva, evento:e => {
  if (e.k === 'conexao') $('#rede').textContent = !c.temCasa ? '' : e.ligado ? 'conectado' : 'sem conexão' + (e.motivo ? ': ' + e.motivo : '');
  else if (e.k === 'aparelho') desenha(e.a.id); else if (e.k === 'removido') desenha(e.id);
}});
$('#mais').onclick = () => adicionar(false); $('#ajustes').onclick = ajustes;
mostra(); if (c.temCasa) { $('#rede').textContent = 'conectando…'; c.liga(); } else { c.ligado = true; inicio(); }

// Casa MQTT: controlador e aparelho em JavaScript (navegador ou Node 22+), sem dependências.
// O protocolo está descrito em PROTOCOLO.md; a versão para ESP fica em esp/CasaMqtt.
const S = globalThis.crypto.subtle, EC = {name:'ECDH', namedCurve:'P-256'};
const utf = s => new TextEncoder().encode(s), txt = b => new TextDecoder().decode(b);
export const b64 = b => { let s = ''; for (const x of new Uint8Array(b)) s += String.fromCharCode(x); return btoa(s); };
export const de64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const hex = b => [...b].map(x => x.toString(16).padStart(2, '0')).join('');
const sorte = n => crypto.getRandomValues(new Uint8Array(n));
const junta = (...a) => { const r = new Uint8Array(a.reduce((n, x) => n + x.length, 0)); let i = 0; for (const x of a) { r.set(x, i); i += x.length; } return r; };
const ULTIMO = 0xffffffff; // ordem do testamento: vale mais que tudo o que veio antes na mesma conexão
export const SERVIDOR = 'wss://broker.hivemq.com:8884/mqtt';

// ------------------------------------------------------------------ criptografia (a mesma do chat)

const hmac = async (k, d) => new Uint8Array(await S.sign('HMAC', await S.importKey('raw', k, {name:'HMAC', hash:'SHA-256'}, false, ['sign']), typeof d === 'string' ? utf(d) : d));
/** nonce (12 bytes) + texto cifrado + selo (16). O tópico entra na autenticação: o pacote não vale em outro lugar. */
export async function cifra(k, t, d) {
  const iv = sorte(12), c = await S.importKey('raw', k, 'AES-GCM', false, ['encrypt']);
  return junta(iv, new Uint8Array(await S.encrypt({name:'AES-GCM', iv, additionalData:utf(t)}, c, d)));
}
export async function decifra(k, t, p) {
  const c = await S.importKey('raw', k, 'AES-GCM', false, ['decrypt']);
  return new Uint8Array(await S.decrypt({name:'AES-GCM', iv:p.slice(0, 12), additionalData:utf(t)}, c, p.slice(12)));
}
const fecha = (k, t, o) => cifra(k, t, utf(JSON.stringify(o)));
const abre = async (k, t, p) => { try { return JSON.parse(txt(await decifra(k, t, p))); } catch { return null; } }; // null: não veio de quem tem a chave

const LETRAS = 'abcdefghjkmnpqrstuvwxyz234567891'; // 32 símbolos, sem i, l, o e 0
export const novoCodigo = () => [...sorte(16)].map((x, i) => (i && i % 4 === 0 ? '-' : '') + LETRAS[x & 31]).join('');
const limpaCodigo = c => c.toLowerCase().replace(/[^a-z0-9]/g, '');
async function doCodigo(codigo) {
  const c = limpaCodigo(codigo);
  if (c.length !== 16 || [...c].some(x => !LETRAS.includes(x))) throw new Error('O código tem 16 letras e números.');
  const k = await hmac(utf('casa-mqtt-1'), c);
  return {k, ola:await hmac(k, 'ola'), topico:'casa1/p/' + hex(await hmac(k, 'topico')).slice(0, 32)};
}
async function novoPar() {
  const p = await S.generateKey(EC, false, ['deriveBits']);
  return {secreta:p.privateKey, publica:new Uint8Array(await S.exportKey('raw', p.publicKey))};
}
/** pa: pública do aparelho; pc: pública do controlador. */
async function combina(secreta, dela, pa, pc, kc) {
  const z = new Uint8Array(await S.deriveBits({name:'ECDH', public:await S.importKey('raw', dela, EC, false, [])}, secreta, 256));
  const raiz = await hmac(new Uint8Array(await S.digest('SHA-256', junta(pa, pc, kc))), z);
  return {c:await hmac(raiz, 'de c'), a:await hmac(raiz, 'de a')};
}
const daCasa = async raiz => 'casa1/' + hex(await hmac(raiz, 'topico')).slice(0, 32);
const doAparelho = (raiz, id) => hmac(raiz, 'aparelho ' + id);
const chaves = async k => ({e:await hmac(k, 'estado'), c:await hmac(k, 'comando'), a:await hmac(k, 'ajuste')});

// ------------------------------------------------------------------ MQTT 3.1.1 mínimo sobre WebSocket

export class Mqtt {
  constructor(url, {cliente, usuario, senha, fim, abriu, chegou, caiu}) {
    Object.assign(this, {abriu, chegou, caiu, pid:0, buf:new Uint8Array(0), pronto:false, fechado:false, rx:Date.now()});
    const w = this.w = new WebSocket(url, 'mqtt'); w.binaryType = 'arraybuffer';
    const c16 = b => junta(Uint8Array.of(b.length >> 8, b.length & 255), b);
    this.s = x => c16(utf(x));
    w.onopen = () => this.manda(0x10, junta(this.s('MQTT'), Uint8Array.of(4, 2 | (fim ? 0x2c : 0) | (usuario ? 0x80 : 0) | (usuario && senha ? 0x40 : 0), 0, 45), this.s(cliente),
      ...(fim ? [this.s(fim.t), c16(fim.d)] : []), ...(usuario ? [this.s(usuario)] : []), ...(usuario && senha ? [this.s(senha)] : [])));
    w.onmessage = e => { this.rx = Date.now(); this.buf = junta(this.buf, new Uint8Array(e.data)); this.le(); };
    w.onerror = () => {}; w.onclose = () => this.corta();
    this.prazo = setTimeout(() => this.corta('sem resposta do servidor'), 12000);
    this.pulso = setInterval(() => { if (Date.now() - this.rx > 65000) this.corta('conexão parada'); else if (this.pronto) this.manda(0xc0, new Uint8Array(0)); }, 25000);
  }
  le() {
    for (;;) {
      const b = this.buf; let n = 0, i = 1, x;
      do { if (i >= b.length) return; if (i > 4) return this.corta('pacote inválido'); x = b[i]; n |= (x & 127) << 7 * (i - 1); i++; } while (x & 128);
      if (b.length < i + n) return;
      const p = b.slice(i, i + n), tipo = b[0] >> 4; this.buf = b.slice(i + n);
      if (tipo === 2) { clearTimeout(this.prazo); if (p[1]) return this.corta(p[1] >= 4 ? 'usuário ou senha recusados' : 'o servidor recusou a conexão'); this.pronto = true; this.abriu(this); }
      else if (tipo === 3) {
        const l = p[0] << 8 | p[1], q = b[0] >> 1 & 3;
        this.chegou(txt(p.slice(2, 2 + l)), p.slice(2 + l + (q ? 2 : 0)));
        if (q) this.manda(0x40, p.slice(2 + l, 4 + l));
      }
    }
  }
  manda(c, p) {
    if (this.w.readyState !== 1) return false;
    const t = []; let n = p.length; do { const x = n % 128; n = Math.floor(n / 128); t.push(n ? x | 128 : x); } while (n);
    this.w.send(junta(Uint8Array.of(c, ...t), p)); return true;
  }
  id() { this.pid = this.pid % 65535 + 1; return Uint8Array.of(this.pid >> 8, this.pid & 255); }
  publica(t, d, retido = false) { return this.manda(0x32 | (retido ? 1 : 0), junta(this.s(t), this.id(), d)); }
  assina(...ts) { this.manda(0x82, junta(this.id(), ...ts.map(t => junta(this.s(t), Uint8Array.of(1))))); }
  larga(...ts) { this.manda(0xa2, junta(this.id(), ...ts.map(t => this.s(t)))); }
  encerra() { this.manda(0xe0, new Uint8Array(0)); this.corta(); }
  corta(motivo = '') { if (this.fechado) return; this.fechado = true; this.pronto = false; clearTimeout(this.prazo); clearInterval(this.pulso); this.w.close(); this.caiu(motivo); }
}

/** Conexão que se refaz sozinha. Tudo passa por uma fila única, então os métodos não se atropelam. */
class Ponta {
  constructor({dados = {}, salva = () => {}, evento = () => {}, servidor = SERVIDOR, usuario = '', senha = ''}) {
    Object.assign(this, {d:dados, salva, evento, servidor, usuario, senha, m:null, ligado:false, falhas:0, fila:Promise.resolve()});
  }
  get conectado() { return !!this.m?.pronto; }
  faz(f) { const r = this.fila.then(f); this.fila = r.catch(e => console.warn('casa:', e)); return r; }
  liga() { this.ligado = true; return this.faz(() => this.conecta()); }
  desliga() { this.ligado = false; clearTimeout(this.volta); return this.faz(() => { const m = this.m; this.m = null; m?.encerra(); }); }
  async conecta() {
    if (!this.ligado || this.m) return;
    clearTimeout(this.volta);
    const fim = await this.testamento();
    const m = this.m = new Mqtt(this.servidor, {
      cliente:'casa' + hex(sorte(8)), usuario:this.usuario, senha:this.senha, fim,
      abriu:() => this.faz(async () => { if (this.m !== m) return; this.falhas = 0; await this.abriu(); this.evento({k:'conexao', ligado:true}); }),
      chegou:(t, d) => this.faz(() => this.m === m && this.chegou(t, d)),
      caiu:motivo => {
        if (this.m !== m) return;
        this.m = null; this.caiu(); this.evento({k:'conexao', ligado:false, motivo});
        this.reconecta([1, 3, 8, 20, 45][Math.min(this.falhas++, 4)]);
      }});
  }
  reconecta(s) { if (!this.ligado) return; clearTimeout(this.volta); this.volta = setTimeout(() => this.faz(() => this.conecta()), s * 1000); }
  /** Derruba e refaz já, para trocar o testamento. */
  recomeca() { const m = this.m; this.m = null; m?.encerra(); return this.conecta(); }
  async testamento() { return null; }
  caiu() {}
}

const antes = (a, b) => { for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] < b[i]; return false; };
const ordem = o => [o.s, o.c, o.n].every(x => Number.isInteger(x) && x >= 0) ? [o.s, o.c, o.n] : null;

// ------------------------------------------------------------------ controlador

/** Quem manda na casa: guarda a raiz, da qual saem as chaves de todos os aparelhos.
 *  dados: {raiz, vistos, removidos}, gravado por salva(). Eventos: conexao, aparelho, removido. */
export class Controlador extends Ponta {
  constructor(o = {}) {
    super(o); this.d.vistos ||= {}; this.d.removidos ||= {};
    this.de = hex(sorte(4)); this.n = 0; this.aparelhos = new Map(); this.pareando = null;
  }
  get temCasa() { return !!this.d.raiz; }
  criaCasa() { if (this.d.raiz) throw new Error('Já existe uma casa neste controlador.'); this.d.raiz = b64(sorte(32)); this.salva(); }
  async prepara() { if (this.d.raiz && !this.base) { this.raiz = de64(this.d.raiz); this.base = await daCasa(this.raiz); } }
  async conecta() { await this.prepara(); return super.conecta(); }
  abriu() {
    if (this.base) this.m.assina(...'eir'.split('').map(x => `${this.base}/+/${x}`));
    if (this.pareando) this.m.assina(this.pareando.c.topico);
  }
  caiu() { for (const a of this.aparelhos.values()) if (a.online) { a.online = false; this.avisa(a); } }
  avisa(a) { const {id, nome, tipo, campos, vinculos, online, dados} = a; this.evento({k:'aparelho', a:{id, nome, tipo, campos, vinculos, online, dados}}); }

  async aparelho(id) {
    let a = this.aparelhos.get(id);
    if (!a) {
      a = {id, nome:id.slice(0, 6), tipo:'', campos:[], vinculos:[], online:false, dados:{}, s:null, fila:[], ch:await chaves(await doAparelho(this.raiz, id))};
      this.aparelhos.set(id, a);
    }
    return a;
  }
  async chegou(t, d) {
    if (this.pareando && t === this.pareando.c.topico) return this.recebeOla(d);
    const p = t.split('/'); if (!this.base || !t.startsWith(this.base + '/') || p.length !== 4 || !/^[0-9a-f]{16}$/.test(p[2])) return;
    const id = p[2], x = p[3];
    if (this.d.removidos[id] || !d.length) return;
    const ch = this.aparelhos.get(id)?.ch || await chaves(await doAparelho(this.raiz, id));
    const o = await abre(ch.e, t, d); if (!o) return; // lixo no tópico não cria aparelho
    if (this.pareando?.id === id) this.fimPareamento(); // a confirmação se perdeu, mas ele entrou
    const a = await this.aparelho(id);
    if (x === 'r') return this.recebeResposta(a, o);
    // estado repetido ou antigo não vale: a ordem só cresce
    const q = ordem(o), v = this.d.vistos[id] ||= {}; if (!q || v[x] && antes(q, v[x])) return;
    v[x] = q; this.salvaLogo();
    if (x === 'i') Object.assign(a, {nome:String(o.nome || a.nome), tipo:String(o.tipo || ''), campos:Array.isArray(o.campos) ? o.campos : [], vinculos:Array.isArray(o.vinc) ? o.vinc : []});
    else { a.online = !!o.on; a.s = o.s; if (o.d) a.dados = o.d; }
    this.avisa(a);
    if (x === 'e' && a.online) await this.envia(a);
  }
  salvaLogo() { if (!this.sujo) this.sujo = setTimeout(() => { this.sujo = null; this.salva(); }, 1000); }

  /** Manda e espera a confirmação do aparelho. validade: segundos até desistir; depois disso ele não executa mais o reenvio. */
  comanda(id, dados, {validade = 20} = {}) { return this.poe(id, 'c', {k:'cmd', d:dados}, validade); }
  renomeia(id, nome) { return this.poe(id, 'a', {k:'nome', nome:String(nome).slice(0, 30)}); }
  /** Deixa um aparelho ler o estado de outro (e, com comandar, mandar comandos). apelido é como o firmware o chama. */
  async vincula(leitor, alvo, apelido, comandar = false) {
    if (!/^[a-z0-9_-]{1,15}$/.test(apelido)) throw new Error('Apelido: até 15 letras minúsculas, números, - ou _.');
    if (leitor === alvo) throw new Error('Escolha outro aparelho.');
    const {ch} = await this.faz(() => this.aparelho(alvo));
    return this.poe(leitor, 'a', {k:'vinc', id:alvo, ap:apelido, e:b64(ch.e), ...(comandar ? {c:b64(ch.c)} : {})});
  }
  desvincula(leitor, alvo) { return this.poe(leitor, 'a', {k:'desv', id:alvo}); }
  /** forcar: tira da lista mesmo sem resposta (aparelho perdido ou queimado). */
  async remove(id, {forcar = false} = {}) {
    if (!forcar) await this.poe(id, 'a', {k:'esquece'});
    return this.faz(() => {
      for (const x of 'ei') this.m?.publica(`${this.base}/${id}/${x}`, new Uint8Array(0), true);
      const a = this.aparelhos.get(id); for (const c of a?.fila || []) this.termina(a, c, new Error('O aparelho foi removido.'));
      this.aparelhos.delete(id); delete this.d.vistos[id]; this.d.removidos[id] = 1; this.salva(); this.evento({k:'removido', id});
    });
  }

  poe(id, topico, o, validade = 20) {
    return new Promise((ok, erro) => this.faz(async () => {
      if (!this.base) throw new Error('Crie a casa primeiro.');
      const a = await this.aparelho(id), c = {topico, o, ok, erro, n:++this.n};
      c.prazo = setTimeout(() => this.faz(() => { this.termina(a, c, new Error(a.online ? 'O aparelho não respondeu.' : 'O aparelho está desconectado.')); return this.envia(a); }), validade * 1000);
      a.fila.push(c); await this.envia(a);
    }).catch(erro));
  }
  /** Um comando por vez para cada aparelho: assim um atrasado nunca passa na frente. */
  async envia(a, reenvia = false) {
    const c = a.fila[0]; if (!c) return;
    if (!a.online || !this.conectado) { c.s = null; return; }
    if (c.s === a.s && !reenvia) return;
    clearTimeout(c.repete); c.s = a.s;
    const t = `${this.base}/${a.id}/${c.topico}`;
    this.m.publica(t, await fecha(a.ch[c.topico], t, {s:a.s, de:this.de, n:c.n, ...c.o}));
    c.repete = setTimeout(() => this.faz(() => a.fila[0] === c && this.envia(a, true)), 3000);
  }
  termina(a, c, erro, r) {
    clearTimeout(c.prazo); clearTimeout(c.repete);
    const i = a.fila.indexOf(c); if (i < 0) return; a.fila.splice(i, 1);
    if (erro) c.erro(erro); else c.ok(r);
  }
  recebeResposta(a, o) {
    const c = a.fila[0]; if (!c || o.de !== this.de || o.n !== c.n) return;
    this.termina(a, c, o.ok ? null : new Error(o.erro || 'O aparelho recusou o comando.'), o.r || {});
    return this.envia(a);
  }

  /** Aceita quem mostra este código. controlador:true entrega a casa inteira a outro controlador. */
  parear(codigo, {controlador = false, espera = 120} = {}) {
    return new Promise((ok, erro) => this.faz(async () => {
      if (!this.base) throw new Error('Crie a casa primeiro.');
      if (this.pareando) throw new Error('Já há um pareamento em andamento.');
      const c = await doCodigo(codigo), par = await novoPar();
      const p = this.pareando = {c, par, controlador, ok, erro, id:hex(sorte(8))};
      p.prazo = setTimeout(() => this.faz(() => this.fimPareamento(new Error('Ninguém respondeu com esse código.'))), espera * 1000);
      this.m?.pronto && this.m.assina(c.topico);
    }).catch(erro));
  }
  cancelaPareamento() { return this.faz(() => this.fimPareamento(new Error('Cancelado.'))); }
  fimPareamento(erro) {
    const p = this.pareando; if (!p) return;
    this.pareando = null; clearTimeout(p.prazo); this.m?.pronto && this.m.larga(p.c.topico);
    if (erro) p.erro(erro); else p.ok({id:p.controlador ? null : p.id});
  }
  async recebeOla(d) {
    const p = this.pareando, t = p.c.topico, o = await abre(p.c.ola, t, d); if (!o || o.r !== 'a') return;
    if ((o.q === 'c') !== p.controlador) return this.fimPareamento(new Error(p.controlador ? 'Esse código é de um aparelho, não de um controlador.' : 'Esse código pede controle total da casa. Use "Adicionar controlador" se for isso mesmo.'));
    if (!p.dele) { p.dele = o.pk; p.ch = await combina(p.par.secreta, de64(o.pk), de64(o.pk), p.par.publica, p.c.k); }
    else if (p.dele !== o.pk) return; // o código vale para um só
    if (o.x) { if ((await abre(p.ch.a, t, de64(o.x)))?.ok) this.fimPareamento(); return; }
    const cred = p.controlador ? {raiz:this.d.raiz} : {id:p.id, b:this.base, k:b64(await doAparelho(this.raiz, p.id))};
    this.m?.publica(t, await fecha(p.c.ola, t, {r:'c', pk:b64(p.par.publica), x:b64(await fecha(p.ch.c, t, cred))}));
  }

  // cópia de segurança: só a raiz é preciso guardar, o resto volta do servidor
  async copia(senha) {
    if (senha.length < 8) throw new Error('Use uma senha de pelo menos 8 letras.');
    const sal = sorte(16); return JSON.stringify({casaMqtt:1, sal:b64(sal), x:b64(await fecha(await daSenha(senha, sal), 'copia', {raiz:this.d.raiz}))});
  }
  async restaura(texto, senha) {
    if (this.d.raiz) throw new Error('Já existe uma casa neste controlador.');
    let o; try { o = JSON.parse(texto); } catch {} if (o?.casaMqtt !== 1) throw new Error('Este arquivo não é uma cópia da casa.');
    const r = await abre(await daSenha(senha, de64(o.sal)), 'copia', de64(o.x)); if (!r) throw new Error('Senha errada ou arquivo danificado.');
    this.d.raiz = r.raiz; this.salva(); return this.faz(() => this.recomeca());
  }
}
async function daSenha(senha, salt) {
  const k = await S.importKey('raw', utf(senha), 'PBKDF2', false, ['deriveBits']);
  return new Uint8Array(await S.deriveBits({name:'PBKDF2', hash:'SHA-256', salt, iterations:600000}, k, 256));
}

// ------------------------------------------------------------------ aparelho e pedido de entrada

/** Lado que mostra o código: um aparelho novo (q 'a') ou um segundo controlador (q 'c'). */
class Candidato {
  constructor(ponta, q, codigo) { Object.assign(this, {ponta, q, codigo}); }
  async prepara() { this.c ||= await doCodigo(this.codigo); this.par ||= await novoPar(); }
  async ola(x) {
    const t = this.c.topico;
    this.ponta.m?.publica(t, await fecha(this.c.ola, t, {r:'a', q:this.q, pk:b64(this.par.publica), ...(x ? {x} : {})}));
  }
  /** Devolve a credencial, já confirmada ao controlador, ou null. */
  async recebe(d) {
    const t = this.c.topico, o = await abre(this.c.ola, t, d); if (!o || o.r !== 'c') return null;
    const ch = await combina(this.par.secreta, de64(o.pk), this.par.publica, de64(o.pk), this.c.k), cred = await abre(ch.c, t, de64(o.x));
    if (cred) await this.ola(b64(await fecha(ch.a, t, {ok:1})));
    return cred;
  }
}

/** Pede para entrar numa casa que já existe, como mais um controlador. Mostre codigo na tela e espere pronto. */
export class PedidoDeControle extends Ponta {
  constructor(o = {}) {
    super(o); this.cand = new Candidato(this, 'c', novoCodigo()); this.codigo = this.cand.codigo;
    this.pronto = new Promise(ok => this.ok = ok);
  }
  async abriu() { await this.cand.prepara(); this.m.assina(this.cand.c.topico); clearInterval(this.repete); this.repete = setInterval(() => this.faz(() => this.cand.ola()), 3000); await this.cand.ola(); }
  async chegou(t, d) { const c = await this.cand.recebe(d); if (c?.raiz) { this.ok(c.raiz); clearInterval(this.repete); setTimeout(() => this.desliga(), 1000); } }
  desliga() { clearInterval(this.repete); return super.desliga(); }
}

const MAX_CONTROLES = 12;
/** O mesmo papel do ESP, para programas no PC. dados: {id, k, b, s, nome, codigo, vinc}.
 *  comando(d) devolve a resposta (objeto) ou lança erro. recebe(apelido, dados, online) traz os aparelhos vinculados. */
export class Aparelho extends Ponta {
  constructor({nome, tipo, campos = [], comando = () => { throw new Error('Este aparelho não aceita comandos.'); }, recebe = () => {}, intervalo = 1000, ...o}) {
    super(o); Object.assign(this, {nome0:nome, tipo, campos, comando, recebeu:recebe, intervalo, estado:{}, c:0, n:0, controles:new Map(), alvos:new Map()});
    this.d.vinc ||= []; this.d.s = (this.d.s || 0) + 1; if (!this.d.k) this.d.codigo ||= novoCodigo(); this.salva();
  }
  get pareado() { return !!this.d.k; }
  get codigo() { return this.d.codigo || ''; }
  topico(x) { return `${this.d.b}/${this.d.id}/${x}`; }
  async testamento() {
    if (!this.pareado) return null;
    this.ch ||= await chaves(de64(this.d.k)); this.c++; this.n = 0;
    const t = this.topico('e'); return {t, d:await fecha(this.ch.e, t, {s:this.d.s, c:this.c, n:ULTIMO, on:0})};
  }
  async abriu() {
    if (!this.pareado) {
      this.cand ||= new Candidato(this, 'a', this.codigo); await this.cand.prepara();
      this.m.assina(this.cand.c.topico); this.repete = setInterval(() => this.faz(() => this.cand?.ola()), 3000); return this.cand.ola();
    }
    this.m.assina(this.topico('c'), this.topico('a'), ...this.d.vinc.map(v => `${this.d.b}/${v.id}/e`), ...this.d.vinc.filter(v => v.c).map(v => `${this.d.b}/${v.id}/r`));
    await this.apresenta(); await this.publicaEstado();
    this.repete = setInterval(() => this.faz(() => this.publicaEstado()), 300000); // se alguém sujar o tópico, volta ao certo
  }
  caiu() { clearInterval(this.repete); }
  desliga() { clearInterval(this.repete); clearTimeout(this.espera); return this.faz(async () => { if (this.pareado && this.conectado) { const t = this.topico('e'); this.m.publica(t, await fecha(this.ch.e, t, {s:this.d.s, c:this.c, n:ULTIMO, on:0}), true); } }).then(() => super.desliga()); }
  async manda(x, o, retido) { if (!this.conectado) return; const t = this.topico(x); this.m.publica(t, await fecha(this.ch.e, t, o), retido); }
  marca() { return {s:this.d.s, c:this.c, n:++this.n}; }
  apresenta() { return this.manda('i', {...this.marca(), nome:this.d.nome || this.nome0, tipo:this.tipo, campos:this.campos, vinc:this.d.vinc.map(v => ({id:v.id, ap:v.ap, cmd:v.c ? 1 : 0}))}, true); }
  publicaEstado() { this.ultimo = Date.now(); return this.manda('e', {...this.marca(), on:1, d:this.estado}, true); }
  /** Junta o que mudou ao estado e publica, no máximo uma vez por intervalo. */
  muda(d) {
    Object.assign(this.estado, d); if (this.espera) return;
    this.espera = setTimeout(() => { this.espera = null; this.faz(() => this.pareado && this.publicaEstado()); }, Math.max(0, (this.ultimo || 0) + this.intervalo - Date.now()));
  }
  async chegou(t, d) {
    if (this.cand && t === this.cand.c.topico) {
      const c = await this.cand.recebe(d); if (!c?.k) return;
      Object.assign(this.d, {id:c.id, k:c.k, b:c.b}); delete this.d.codigo; this.salva(); this.cand = null; this.caiu(); this.evento({k:'pareado'});
      await new Promise(r => setTimeout(r, 300)); return this.recomeca();
    }
    if (!this.pareado || !d.length) return;
    if (t === this.topico('c')) return this.recebeComando('c', t, d);
    if (t === this.topico('a')) return this.recebeComando('a', t, d);
    const [, , id, x] = t.split('/'), v = this.d.vinc.find(v => v.id === id); if (!v) return;
    const o = await abre(de64(v.e), t, d); if (!o) return;
    let a = this.alvos.get(id); if (!a) this.alvos.set(id, a = {fila:null});
    if (x === 'r') { const c = a.fila; if (c && o.de === this.de && o.n === c.n) { a.fila = null; clearTimeout(c.repete); clearTimeout(c.prazo); if (o.ok) c.ok(o.r || {}); else c.erro(new Error(o.erro || 'Recusado.')); } return; }
    const q = ordem(o); if (!q || a.q && antes(q, a.q)) return;
    a.q = q; a.s = o.s; a.online = !!o.on; if (o.d) a.dados = o.d; this.recebeu(v.ap, a.dados || {}, a.online);
    if (a.fila && a.online && a.fila.s !== a.s) await this.enviaAlvo(v, a);
  }
  async recebeComando(x, t, d) {
    const o = await abre(this.ch[x], t, d); if (!o) return;
    // o número da sessão muda a cada partida, então um comando gravado por terceiros não serve depois
    if (o.s !== this.d.s) { if (!this.avisou || Date.now() - this.avisou > 1000) { this.avisou = Date.now(); await this.publicaEstado(); } return; }
    if (!/^[0-9a-f]{8}$/.test(o.de) || !Number.isInteger(o.n)) return;
    const u = this.controles.get(o.de);
    if (u && o.n <= u.n) { if (o.n === u.n && u.r) await this.manda('r', u.r); return; } // repetido: responde de novo, sem executar
    if (!u && this.controles.size >= MAX_CONTROLES) { this.controles.clear(); this.d.s++; this.c = 1; this.n = 0; this.salva(); return this.recomeca(); }
    const reg = {n:o.n}; this.controles.set(o.de, reg);
    let r; try { r = {ok:1, r:(x === 'a' ? await this.ajuste(o) : o.k === 'cmd' ? await this.comando(o.d || {}) : null) || {}}; } catch (e) { r = {ok:0, erro:String(e.message).slice(0, 80)}; }
    reg.r = {de:o.de, n:o.n, ...r}; await this.manda('r', reg.r);
    if (x === 'a') { if (o.k === 'esquece') return this.esquece(); await this.apresenta(); if (o.k !== 'nome') return this.recomeca(); }
    else await this.publicaEstado();
  }
  ajuste(o) {
    const d = this.d;
    if (o.k === 'nome') d.nome = String(o.nome).slice(0, 30);
    else if (o.k === 'vinc') { d.vinc = d.vinc.filter(v => v.id !== o.id && v.ap !== o.ap); if (d.vinc.length >= 4) throw new Error('Este aparelho já tem 4 vínculos.'); d.vinc.push({id:o.id, ap:o.ap, e:o.e, c:o.c}); }
    else if (o.k === 'desv') d.vinc = d.vinc.filter(v => v.id !== o.id);
    else if (o.k !== 'esquece') throw new Error('Ajuste desconhecido.');
    this.salva();
  }
  esquece() {
    for (const x of 'ei') this.m?.publica(this.topico(x), new Uint8Array(0), true);
    const s = this.d.s; for (const k of Object.keys(this.d)) delete this.d[k];
    Object.assign(this.d, {s, vinc:[], codigo:novoCodigo()}); this.ch = null; this.salva(); this.caiu(); this.evento({k:'esquecido'}); return this.recomeca();
  }
  /** Comanda um aparelho vinculado, pelo apelido. Um por vez para cada um. */
  comandaAlvo(apelido, dados, validade = 20) {
    this.de ||= hex(sorte(4));
    return new Promise((ok, erro) => this.faz(async () => {
      const v = this.d.vinc.find(v => v.ap === apelido); if (!v?.c) throw new Error('Sem permissão para comandar ' + apelido + '.');
      let a = this.alvos.get(v.id); if (!a) this.alvos.set(v.id, a = {fila:null}); if (a.fila) throw new Error('Ainda há um comando em andamento.');
      const c = a.fila = {ok, erro, n:this.nc = (this.nc || 0) + 1, d:dados};
      c.prazo = setTimeout(() => { if (a.fila === c) { a.fila = null; clearTimeout(c.repete); erro(new Error('Sem resposta.')); } }, validade * 1000);
      if (a.online) await this.enviaAlvo(v, a);
    }).catch(erro));
  }
  async enviaAlvo(v, a) {
    const c = a.fila, t = `${this.d.b}/${v.id}/c`; if (!c) return; c.s = a.s;
    this.m?.publica(t, await fecha(de64(v.c), t, {s:a.s, de:this.de, n:c.n, k:'cmd', d:c.d}));
    clearTimeout(c.repete); c.repete = setTimeout(() => this.faz(() => a.fila === c && this.enviaAlvo(v, a)), 3000);
  }
}

/* =====================================================================
   SIMULADOR da Geladeira Web
   - Física simples: freezer, refrigerador, evaporador (metade de cima e de
     baixo, cada uma com gelo), dreno, tanque de degelo.
   - Controle: porte linha a linha do firmware (src/Geladeira_Web.ino). Ao mudar
     a lógica lá, mude aqui também.
   - Expõe window.SIM.api com a mesma interface que a página usa no ESP.
   Roda no navegador e no Node (module.exports) para testes.
   ===================================================================== */
(function (raiz) {
'use strict';

// ------------------------------------------------------------------ parâmetros (iguais ao firmware)
const PARAMS = [
 ['fzSet','Freezer: temperatura alvo','°C',-18,-26,-12,0.5],
 ['fzHist','Freezer: histerese (±)','°C',1.5,0.5,4,0.1],
 ['rfSet','Refrigerador: temperatura alvo','°C',4,1,10,0.5],
 ['rfHist','Refrigerador: histerese (±)','°C',1.5,0.5,4,0.1],
 ['minOff','Compressor: mínimo desligado','min',5,3,15,1],
 ['minOn','Compressor: mínimo ligado','min',3,1,15,1],
 ['dgHoras','Degelo a cada (horas de compressor)','h',8,4,16,0.5],
 ['dgMaxH','Degelo no máximo a cada','h',24,8,48,1],
 ['dgFim','Degelo termina com evaporador a','°C',10,3,20,0.5],
 ['dgExtra','Degelo: tempo extra após a temperatura','min',3,0,15,1],
 ['dgMax','Degelo: duração máxima','min',40,15,60,1],
 ['dgSeg','Degelo: segurança (evaporador)','°C',25,15,35,1],
 ['dgSemSen','Degelo sem NTC do evaporador','min',25,10,45,1],
 ['dgDelta','Degelo por freezer−evaporador (0=desl.)','°C',0,0,30,0.5],
 ['gotej','Gotejamento','min',10,2,20,1],
 ['fanEvap','Ventilador volta com evaporador abaixo de','°C',-5,-15,0,0.5],
 ['fanMax','Ventilador volta no máximo após','min',5,1,15,1],
 ['dmpMax','Damper: tempo máximo girando','s',30,5,120,1],
 ['dmpEsp','Damper: espera entre movimentos','s',20,5,120,1],
 ['dmpInv','Damper: chave fechada = aberto (1) / fechado (0)','',1,0,1,1],
 ['dmpAuto','Damper: descobrir o sentido da chave pela temperatura (1=sim)','',1,0,1,1],
 ['portaFan','Ventilador parado c/ porta aberta','min',2,0,5,0.5],
 ['portaAl','Alerta de porta aberta após','min',2,1,10,1],
 ['r25','NTC: resistência a 25 °C','Ω',2700,1000,50000,10],
 ['beta','NTC: Beta','',3950,2500,5000,1],
 ['rSerie','Resistor do divisor (ao GND)','Ω',5100,1000,47000,10],
 ['vcc','Tensão real do 3V3','mV',3300,3000,3600,1],
 ['offFz','Correção NTC freezer','°C',0,-5,5,0.1],
 ['offRf','Correção NTC refrigerador','°C',0,-5,5,0.1],
 ['offEv','Correção NTC evaporador','°C',0,-5,5,0.1],
 ['filtro','Filtro dos NTCs (0,05 lento … 1 sem filtro)','',0.2,0.05,1,0.05],
 ['portaInv','Porta aberta = contato fechado (1) / aberto (0)','',1,0,1,1],
 ['geloInv','Gelo pronto = contato fechado (1) / aberto (0)','',1,0,1,1],
 ['releHigh','Relés acionam com HIGH (1) / LOW (0)','',1,0,1,1],
 ['espLig','Compressor: espera ao energizar','min',5,0,15,0.5],
 ['portaOn','Ler sensor de porta (1=sim, 0=desligado)','',1,0,1,1],
 ['ambOn','NTC ambiente instalado (1=sim)','',1,0,1,1],
 ['ambAuto','Ambiente: ajuste automático (1=sim)','',1,0,1,1],
 ['ambR25','NTC ambiente: resistência a 25 °C','Ω',2700,1000,100000,10],
 ['ambBeta','NTC ambiente: Beta','',3950,2500,5000,1],
 ['ambRs','NTC ambiente: resistor do divisor','Ω',5100,1000,100000,10],
 ['offAmb','Correção NTC ambiente','°C',0,-5,5,0.1],
 ['apiAb','API de temperaturas aberta, sem senha (1=sim)','',1,0,1,1],
].map(([k,l,u,d,min,max,st]) => ({k,l,u,d,min,max,st,v:d}));
const C = {}; PARAMS.forEach(p => C[p.k] = p.d);

const EMERG_CICLO_S = 1200, RF_FALHA_JANELA_S = 1800, RF_FALHA_ABERTO_S = 600;
const DELTA_TEMPO_S = 1200, DELTA_MIN_ENTRE_S = 4 * 3600;
const DMP_REPETE_MS = 10 * 60000, DMP_OBS_MS = 20 * 60000, DMP_OBS_BOM = 0.5, DMP_OBS_RUIM = 0.2, DMP_OBS_FECH = 1.0;
const DEBOUNCE_MS = 50, LOG_N = 25, HIST_N = 288, HIST_PASSO_S = 300;
const NOME_ESTADO = ['Resfriando','Degelo','Gotejamento','Aguardando ventilador'];
const RESFRIANDO = 0, DEGELO = 1, GOTEJAMENTO = 2, AGUARDA_FAN = 3;

// ------------------------------------------------------------------ relógio simulado
let ms = 0;                       // "millis()" simulado
const t0 = Date.now();
const millis = () => ms;
const dataSim = () => new Date(t0 + ms);
const dd = n => String(n).padStart(2, '0');
const fmtData = (d, seg) => `${dd(d.getDate())}/${dd(d.getMonth()+1)} ${dd(d.getHours())}:${dd(d.getMinutes())}` + (seg ? ':' + dd(d.getSeconds()) : '');

// ------------------------------------------------------------------ FÍSICA
const PHY = {
 amb: 25,           // °C ambiente
 umid: 1,           // multiplicador da formação de gelo
 // ventilação, capacidades e trocas (W/K, J/K)
 C_ev: 2500, C_fz: 25000, C_rf: 35000, C_dr: 300,
};
function novaFisica(quente) {
 const t = quente ? PHY.amb : null;
 return {
  fz: t ?? -18, rf: t ?? 4, evT: t ?? -20, evB: t ?? -20, dr: t ?? -12,
  geloT: 0, geloB: 0, geloDr: 0, agua: 0, tanque: 120, umidAr: 0,
  dmpAng: 270,                  // ângulo do came (0–360); 0–180 = aberto, chave fechada
  dmpChaveRuim: false,
  dmpChaveInv: false,           // (simulação) chave montada ao contrário: fecha com o damper fechado          // (simulação) fio vermelho solto: chave sempre aberta
  portaFz: false, portaRf: false, geloPronto: false,
  falha: { fz:'ok', rf:'ok', ev:'ok', amb:'ok' },
 };
}
let F = novaFisica(false);

// Aplica calor Q (W) por dt num bloco com gelo; devolve [T, gelo, derretido].
function blocoComGelo(T, gelo, Cbase, Q, dt) {
 let derr = 0;
 const Ceff = Cbase + gelo * 2.1;
 let Tn = T + Q * dt / Ceff;
 if (gelo > 0 && Tn > 0) {
  const sobra = Tn * Ceff;      // J acima de 0 °C
  const m = Math.min(gelo, sobra / 334);
  gelo -= m; derr = m;
  Tn = (sobra - m * 334) / (Cbase + gelo * 2.1);
 }
 return [Tn, gelo, derr];
}

function fisica(dt, saidas) {
 const f = F, A = PHY.amb;
 // damper: o motor gira o came (~16 s por volta) enquanto o relé fecha o fio preto.
 if (saidas.dmp) f.dmpAng = (f.dmpAng + 22.5 * dt) % 360;
 const dmpReal = f.dmpAng < 180;
 const fluxo = Math.max(0.05, Math.min(1, 1 - f.geloB / 900 - f.geloT / 2500));
 const fan = saidas.fan, evM = (f.evT + f.evB) / 2;

 // compressor: capacidade cai com a temperatura do evaporador
 const qc = T => saidas.comp ? -85 * Math.max(0, Math.min(1.3, (T + 38) / 25)) : 0;
 const heat = saidas.res ? 270 : 0;

 const uaAr = fan ? 10 * fluxo : 0.6;
 const uaDmp = dmpReal ? (fan ? 6 * fluxo : 0.4) : 0.12;
 const qT = qc(f.evT) + heat * 0.41 + uaAr * (f.fz - f.evT) + uaDmp / 2 * (f.rf - f.evT) + 1.2 * (f.evB - f.evT);
 const qB = qc(f.evB) + heat * 0.33 + uaAr * (f.fz - f.evB) + uaDmp / 2 * (f.rf - f.evB) + 1.2 * (f.evT - f.evB) + 2.0 * (f.dr - f.evB);
 const qFz = heat * 0.08 + (0.9 + (f.portaFz ? 10 : 0)) * (A - f.fz) + uaAr * (f.evT - f.fz) + uaAr * (f.evB - f.fz) + 0.15 * (f.rf - f.fz) + 0.4 * (f.dr - f.fz);
 const qRf = (1.1 + (f.portaRf ? 12 : 0)) * (A - f.rf) + uaDmp / 2 * (f.evT - f.rf) + uaDmp / 2 * (f.evB - f.rf) + 0.15 * (f.fz - f.rf);
 const qDr = heat * 0.06 + 2.0 * (f.evB - f.dr) + 0.4 * (f.fz - f.dr) + 0.3 * (A - f.dr);

 let d1, d2, d3;
 [f.evT, f.geloT, d1] = blocoComGelo(f.evT, f.geloT, PHY.C_ev, qT, dt);
 [f.evB, f.geloB, d2] = blocoComGelo(f.evB, f.geloB, PHY.C_ev, qB, dt);
 [f.dr, f.geloDr, d3] = blocoComGelo(f.dr, f.geloDr, PHY.C_dr, qDr, dt);
 f.fz += qFz * dt / PHY.C_fz;
 f.rf += qRf * dt / PHY.C_rf;
 f.agua += d1 + d2 + d3;

 // umidade → gelo no evaporador (mais embaixo, onde o ar entra)
 f.umidAr += dt / 3600 * PHY.umid * (25 + (f.portaFz ? 150 : 0) + (f.portaRf ? 90 : 0));
 if (evM < -1) {
  const dep = f.umidAr * dt / (fan ? 300 : 3000);
  f.umidAr -= dep; f.geloB += dep * 0.65; f.geloT += dep * 0.35;
 }

 // água do degelo: escoa pelo dreno se ele estiver acima de 0 °C e livre;
 // senão congela no dreno; com o dreno entupido volta a congelar na base.
 if (f.agua > 0) {
  const entupido = f.geloDr > 30;
  if (!entupido && f.dr > 0.3) {
   const sai = Math.min(f.agua, f.agua * dt / 180 + 0.02 * dt); f.agua -= sai; f.tanque += sai;
  } else if (f.dr <= 0 || entupido) {
   const cong = Math.min(f.agua, f.agua * dt / 120 + 0.02 * dt);
   f.agua -= cong;
   if (entupido) { f.geloB += cong; f.evB += cong * 334 / (PHY.C_ev + f.geloB * 2.1) * 0.3; }
   else { f.geloDr += cong; f.dr += cong * 334 / (PHY.C_dr + f.geloDr * 2.1); }
  }
 }
 // tanque sobre o compressor evapora a água
 f.tanque = Math.min(800, f.tanque); f.tanque = Math.max(0, f.tanque - dt / 3600 * (saidas.comp ? 30 : 8));
 return fluxo;
}

// ADC simulado: temperatura real → mV no pino (NTC de 2,7 k, Beta 3950, 5k1)
function adcMv(T, falha, r25 = 2700, rs = 5100) {
 const ruido = (Math.random() - 0.5) * 6;
 if (falha === 'aberto') return Math.max(0, 4 + ruido);
 if (falha === 'curto') return 2950;     // ADC do C3 satura perto de 2,9–3,0 V
 const r = r25 * Math.exp(3950 * (1 / (T + 273.15) - 1 / 298.15));
 return Math.min(2950, 3300 * rs / (r + rs) + ruido);
}

// =====================================================================
//  CONTROLE — porte do firmware
// =====================================================================
const logBuf = [];
function logEvt(msg) {
 logBuf.push({ t: fmtData(dataSim(), true), m: msg });
 if (logBuf.length > LOG_N) logBuf.shift();
}
const f1 = v => v.toFixed(1), f2 = v => v.toFixed(2);

function novoSensor(nome, chave, offKey, rs = 'rSerie', r25 = 'r25', beta = 'beta') { return { nome, chave, offKey, rs, r25, beta, t: NaN, mv: 0, ok: false, validou: false, ruins: 0, bons: 0, falha: 'iniciando' } }
const sFz = novoSensor('freezer', 'fz', 'offFz'), sRf = novoSensor('refrigerador', 'rf', 'offRf'), sEv = novoSensor('evaporador', 'ev', 'offEv');
const sAmb = novoSensor('ambiente', 'amb', 'offAmb', 'ambRs', 'ambR25', 'ambBeta');

function ntcParaC(s, mv) {
 const r = C[s.rs] * (C.vcc - mv) / mv;
 return 1 / (1 / 298.15 + Math.log(r / C[s.r25]) / C[s.beta]) - 273.15;
}
function lerSensor(s, Treal) {
 let soma = 0; for (let i = 0; i < 8; i++) soma += adcMv(Treal, F.falha[s.chave]);
 s.mv = soma / 8;
 let ruim = false, motivo = '', t = NaN;
 if (s.mv < 40) { ruim = true; motivo = 'aberto' }
 else if (s.mv >= 2900) { ruim = true; motivo = 'em curto' }
 else {
  t = ntcParaC(s, s.mv) + C[s.offKey];
  if (t < -45) { ruim = true; motivo = 'aberto' } else if (t > 60) { ruim = true; motivo = 'em curto' }
 }
 if (ruim) {
  s.bons = 0; if (s.ruins < 255) s.ruins++;
  if (s.ruins >= 5) {
   if (s.ok || !s.validou) logEvt(`FALHA: NTC do ${s.nome} ${motivo} (${s.mv.toFixed(0)} mV)`);
   s.ok = false; s.validou = true; s.falha = motivo;
  }
 } else {
  s.ruins = 0;
  if (isNaN(s.t)) s.t = t; else s.t += C.filtro * (t - s.t);
  if (!s.ok && ++s.bons >= 5) {
   if (s.validou) logEvt(`NTC do ${s.nome} normalizado (${f1(s.t)} °C)`);
   s.ok = true; s.validou = true; s.falha = '';
  }
 }
}

function novaEntrada() { return { estavel: false, ultimo: false, mudou: 0 } }
const eGelo = novaEntrada(), ePorta = novaEntrada(), eDmp = novaEntrada();
function lerEntrada(e, fechado, agora) {
 if (fechado !== e.ultimo) { e.ultimo = fechado; e.mudou = agora }
 else if (fechado !== e.estavel && agora - e.mudou >= DEBOUNCE_MS) e.estavel = fechado;
}

// estado
let estado = RESFRIANDO, estadoDesde = 0;
let comp = false, fan = false, res = false, luz = false;
let compMudou = 0, compLigouEm = 0, fzPede = false, rfPede = false, emergencia = false;
let compSegTotal = 0, compSegDesdeDg = 0, segDesdeDg = 0, segUp = 0, deltaSeg = 0;
let dgPendente = false, dgPendMotivo = '', dgFase = 0, dgAtingiuEm = 0, dgTmax = -99, dgMotivoIni = '';
let ultDur = 0, ultAte = 0, ultTmax = NaN, ultMotivo = '—', ultInicio = '—';
let dmpAberto = false, dmpAlvo = false, dmpGirando = false, dmpMeta = false, dmpIni = 0, dmpUltMov = 0, dmpTeste = false, dmpFalha = false;
let dmpObsAberto = false, dmpObs = false, dmpObsIni = 0, dmpObsRf = 0, dmpRuins = 0, dmpConfirmado = false, dmpTrocou = false, dmpAlerta = false;
let porta = false, gelo = false, portaDesde = 0, alertaPorta = false;   // porta = qualquer uma das duas
const hist = []; let histFlags = 0;
const degelos = [];   // só no simulador: resultado de cada degelo e o gelo que sobrou

function aplicarSaidas() {
 if (res) { comp = false; fan = false }
}
const compTempoNoEstado = agora => agora - compMudou;
let bootEsperaAte = 0;
const esperandoBoot = agora => bootEsperaAte - agora > 0;
const ambUsado = () => C.ambOn > 0.5 && sAmb.ok;
const ambAjusta = () => C.ambAuto > 0.5 && ambUsado();
const fatorDegelo = () => ambAjusta() ? Math.min(1.2, Math.max(0.8, 1.2 - 0.04 * (sAmb.t - 20))) : 1;
const dgHorasEf = () => C.dgHoras * fatorDegelo();
const minOffEf = () => ambAjusta() ? C.minOff + Math.min(2, Math.max(0, (sAmb.t - 28) * 0.5)) : C.minOff;
let alertaAmb = false;
function pedirCompressor(quer, agora) {
 if (quer === comp) return comp;
 const dt = compTempoNoEstado(agora);
 if (quer && dt < minOffEf() * 60000) return comp;
 if (quer && esperandoBoot(agora)) return comp;
 if (!quer && dt < C.minOn * 60000) return comp;
 comp = quer; compMudou = agora; if (comp) compLigouEm = agora;
 return comp;
}
function irPara(e, agora) { logEvt(`Estado: ${NOME_ESTADO[estado]} → ${NOME_ESTADO[e]}`); estado = e; estadoDesde = agora }
const agoraTexto = () => fmtData(dataSim(), false);

function pedirDegelo(motivo) {
 if (estado !== RESFRIANDO || dgPendente) return;
 dgPendente = true; dgPendMotivo = motivo; logEvt(`Degelo solicitado (${motivo})`);
}
function iniciarDegelo(agora) {
 dgPendente = false; dgMotivoIni = dgPendMotivo; dgFase = 0;
 dgTmax = sEv.ok ? sEv.t : -99; dgAtingiuEm = 0;
 comp = false; compMudou = agora; fan = false; res = true;
 ultInicio = agoraTexto();
 degelos.push({ ini: ultInicio, geloAntes: F.geloT + F.geloB, geloBAntes: F.geloB });
 irPara(DEGELO, agora);
 logEvt(`Degelo iniciado: ${dgMotivoIni}, evaporador ${sEv.ok ? f1(sEv.t) : 'sem sensor'}`);
}
function terminarDegelo(motivo, agora) {
 res = false;
 ultDur = Math.floor((agora - estadoDesde) / 1000);
 ultAte = dgAtingiuEm ? Math.floor((dgAtingiuEm - estadoDesde) / 1000) : 0;
 ultTmax = dgTmax > -99 ? dgTmax : NaN;
 ultMotivo = motivo;
 compSegDesdeDg = 0; segDesdeDg = 0; deltaSeg = 0;
 const d = degelos[degelos.length - 1];
 if (d) Object.assign(d, { dur: ultDur, mot: motivo, sobraB: F.geloB, sobraT: F.geloT });
 logEvt(`Degelo terminado por ${motivo} em ${Math.floor(ultDur / 60)} min ${dd(ultDur % 60)} s`);
 irPara(GOTEJAMENTO, agora);
}
function pararDegelo(agora) {
 if (estado === DEGELO) terminarDegelo('manual', agora);
 else if (dgPendente) { dgPendente = false; logEvt('Degelo pendente cancelado') }
}

function controle(agora) {
 segUp++; segDesdeDg++;
 if (comp) { compSegTotal++; compSegDesdeDg++ }

 if (sFz.ok) { if (sFz.t > C.fzSet + C.fzHist) fzPede = true; else if (sFz.t < C.fzSet - C.fzHist) fzPede = false }
 if (sRf.ok) { if (sRf.t > C.rfSet + C.rfHist) rfPede = true; else if (sRf.t < C.rfSet - C.rfHist) rfPede = false }
 const cicloEmerg = Math.floor(segUp / EMERG_CICLO_S) % 2 === 0;
 const cicloRf = (segUp % RF_FALHA_JANELA_S) < RF_FALHA_ABERTO_S;
 const fzPedeEf = sFz.ok ? fzPede : cicloEmerg;
 const rfPedeEf = sRf.ok ? rfPede : cicloRf;
 const novaEmerg = !sFz.ok && !sRf.ok && sFz.validou && sRf.validou;
 if (novaEmerg !== emergencia) {
  emergencia = novaEmerg;
  logEvt(emergencia ? 'EMERGÊNCIA: sem NTC do freezer e do refrigerador — ciclo 20/20 min' : 'Saindo do modo de emergência');
 }
 const querComp = emergencia ? cicloEmerg : (fzPedeEf || rfPedeEf);
 const pausaFan = porta && (agora - portaDesde) < C.portaFan * 60000;
 const noEstado = agora - estadoDesde;

 switch (estado) {
  case RESFRIANDO:
   res = false;
   pedirCompressor(querComp, agora);
   fan = comp && !pausaFan;
   dmpAlvo = rfPedeEf;
   if (compSegDesdeDg >= dgHorasEf() * 3600) pedirDegelo('horas de compressor');
   else if (segDesdeDg >= C.dgMaxH * 3600) pedirDegelo('limite de tempo');
   if (C.dgDelta > 0 && sFz.ok && sEv.ok && comp && fan && (sFz.t - sEv.t) > C.dgDelta) deltaSeg++; else deltaSeg = 0;
   if (deltaSeg >= DELTA_TEMPO_S && segDesdeDg >= DELTA_MIN_ENTRE_S) { deltaSeg = 0; pedirDegelo('freezer−evaporador alta') }
   if (dgPendente && (!comp || compTempoNoEstado(agora) >= C.minOn * 60000)) iniciarDegelo(agora);
   break;
  case DEGELO:
   comp = false; fan = false; res = true; dmpAlvo = false;
   if (sEv.ok && sEv.t > dgTmax) dgTmax = sEv.t;
   if (sEv.ok && sEv.t >= C.dgSeg) { terminarDegelo('SEGURANÇA', agora); break }
   if (noEstado >= C.dgMax * 60000) { terminarDegelo('TEMPO MÁXIMO', agora); break }
   if (sEv.ok) {
    if (dgFase === 0 && sEv.t >= C.dgFim) {
     dgFase = 1; dgAtingiuEm = agora;
     logEvt(`Degelo: evaporador a ${f1(sEv.t)} °C em ${Math.floor(noEstado / 60000)} min, +${C.dgExtra} min extras`);
    }
    if (dgFase === 1 && agora - dgAtingiuEm >= C.dgExtra * 60000) { terminarDegelo('temperatura', agora); break }
   } else if (noEstado >= C.dgSemSen * 60000) { terminarDegelo('tempo (sem NTC do evaporador)', agora); break }
   break;
  case GOTEJAMENTO:
   comp = false; fan = false; res = false; dmpAlvo = false;
   if (noEstado >= C.gotej * 60000) irPara(AGUARDA_FAN, agora);
   break;
  case AGUARDA_FAN:
   res = false;
   pedirCompressor(true, agora);
   fan = false; dmpAlvo = rfPedeEf;
   if (comp) {
    const frio = sEv.ok && sEv.t < C.fanEvap, tempo = agora - compLigouEm >= C.fanMax * 60000;
    if (frio || tempo) { logEvt(`Ventilador liberado (${frio ? 'evaporador frio' : 'tempo'})`); irPara(RESFRIANDO, agora); fan = !pausaFan }
   }
   break;
 }
 if (res && sEv.ok && sEv.t >= C.dgSeg + 5) res = false;

 dmpAprender(agora);
 const quente = ambUsado() && sAmb.t > (alertaAmb ? 41 : 43);
 if (quente !== alertaAmb) { alertaAmb = quente; logEvt(quente ? `ALERTA: ambiente a ${f1(sAmb.t)} °C (acima de 43 °C)` : `Ambiente voltou a ${f1(sAmb.t)} °C`) }
 aplicarSaidas();

 histFlags |= (comp ? 1 : 0) | (fan ? 2 : 0) | (res ? 4 : 0) | (dmpAberto ? 8 : 0) | (porta ? 16 : 0);
 if (segUp % HIST_PASSO_S === 0) {
  const q = s => s.ok ? Math.round(s.t * 10) / 10 : null;
  hist.push({ fz: q(sFz), rf: q(sRf), ev: q(sEv), f: histFlags }); histFlags = 0;
  if (hist.length > HIST_N) hist.shift();
 }
}

// Descobre o sentido da chave pela temperatura do refrigerador (igual ao ESP).
function dmpAprender(agora) {
 const base = C.dmpAuto > 0.5 && estado === RESFRIANDO && sRf.ok && !dmpGirando && !dmpFalha && comp && fan && !porta &&
  (!sEv.ok || sEv.t < -10) && agora - dmpUltMov > 60000;
 if (!base || (dmpObs && dmpAberto !== dmpObsAberto)) {
  if (dmpObs && dmpObsAberto && sRf.ok && dmpObsRf - sRf.t >= DMP_OBS_BOM) dmpResultado(true, dmpObsRf - sRf.t);
  dmpObs = false;
  if (!base) return;
 }
 if (!dmpObs) { dmpObs = true; dmpObsAberto = dmpAberto; dmpObsIni = agora; dmpObsRf = sRf.t; return }
 const queda = dmpObsRf - sRf.t;
 if (dmpObsAberto) {
  if (queda >= DMP_OBS_BOM) { dmpResultado(true, queda); dmpObs = false; return }
  if (agora - dmpObsIni < DMP_OBS_MS) return;
  dmpObs = false;
  if (queda < DMP_OBS_RUIM) dmpResultado(false, queda);
 } else {
  if (agora - dmpObsIni < DMP_OBS_MS) return;
  dmpObs = false;
  if (queda >= DMP_OBS_FECH && sRf.t < C.rfSet - C.rfHist) dmpResultado(false, queda);
 }
}
function dmpResultado(esfriou, queda) {
 if (esfriou) {
  dmpRuins = 0; dmpTrocou = false;
  if (dmpAlerta) logEvt('Damper: refrigerador voltou a esfriar');
  dmpAlerta = false;
  if (!dmpConfirmado) logEvt(`Damper: sentido da chave confirmado (refrigerador caiu ${queda.toFixed(1)} °C)`);
  dmpConfirmado = true; return;
 }
 logEvt(dmpObsAberto ? `Damper "aberto" há 20 min e o refrigerador caiu só ${f2(queda)} °C` : `Damper "fechado" e o refrigerador caiu ${queda.toFixed(1)} °C em 20 min abaixo do alvo`);
 if (++dmpRuins < 2) return;
 dmpRuins = 0;
 if (!dmpTrocou) {
  C.dmpInv = C.dmpInv > 0.5 ? 0 : 1; dmpTrocou = true; dmpConfirmado = false;
  logEvt(`Damper: sentido da chave invertido automaticamente (chave fechada = ${C.dmpInv > 0.5 ? 'aberto' : 'fechado'})`);
 } else if (!dmpAlerta) {
  dmpAlerta = true;
  logEvt('ALERTA: refrigerador não esfria com o damper em nenhum sentido (damper travado ou duto com gelo?)');
 }
}

function damperTick(agora) {
 // chave do came: fechada de 0 a 180° (fio vermelho com fase → GPIO4 em LOW)
 lerEntrada(eDmp, !F.dmpChaveRuim && (F.dmpAng < 180) !== F.dmpChaveInv, agora);
 dmpAberto = eDmp.estavel === (C.dmpInv > 0.5);
 if (dmpGirando) {
  if (dmpAberto === dmpMeta) {
   dmpGirando = false; dmpFalha = false; aplicarSaidas();
   logEvt(`Damper ${dmpAberto ? 'aberto' : 'fechado'} (${((agora - dmpIni) / 1000).toFixed(1)} s)`);
  } else if (agora - dmpIni >= C.dmpMax * 1000) {
   dmpGirando = false; dmpFalha = true; aplicarSaidas();
   logEvt(`FALHA: damper não chegou a ${dmpMeta ? 'aberto' : 'fechado'} em ${C.dmpMax} s (chave/fio vermelho?)`);
  }
  return;
 }
 if (agora - dmpUltMov < C.dmpEsp * 1000) return;
 if (dmpFalha && !dmpTeste && agora - dmpUltMov < DMP_REPETE_MS) return;
 if (!dmpTeste && dmpAberto === dmpAlvo) return;
 dmpMeta = dmpTeste ? !dmpAberto : dmpAlvo;
 dmpTeste = false;
 dmpGirando = true; dmpIni = dmpUltMov = agora;
 logEvt(`Damper: motor ligado → ${dmpMeta ? 'abrir' : 'fechar'}`);
 aplicarSaidas();
}

function portasTick(agora) {
 // Um interruptor para as duas portas, em série com a lâmpada de 127 V do
 // refrigerador; o optoacoplador em paralelo com a lâmpada põe o GPIO21 em LOW
 // (contato "fechado") com qualquer porta aberta. portaInv = 1: LOW = aberta.
 const inv = C.portaInv > 0.5;
 const lampada = F.portaFz || F.portaRf;          // a lâmpada acende pelo interruptor
 lerEntrada(ePorta, lampada === inv, agora);
 lerEntrada(eGelo, F.geloPronto === (C.geloInv > 0.5), agora);
 const p = C.portaOn > 0.5 && ePorta.estavel === inv, g = eGelo.estavel === (C.geloInv > 0.5);
 if (p !== porta) {
  porta = p;
  if (p) { portaDesde = agora; alertaPorta = false }
  else if (alertaPorta) logEvt(`Porta fechada após ${Math.floor((agora - portaDesde) / 60000)} min`);
 }
 if (porta && !alertaPorta && agora - portaDesde >= C.portaAl * 60000) { alertaPorta = true; logEvt(`ALERTA: porta aberta há ${C.portaAl} min`) }
 if (g !== gelo) { gelo = g; if (g) logEvt('Gelo pronto') }
 luz = lampada;   // só para a animação: a lâmpada não passa pelo controlador
}

// ------------------------------------------------------------------ boot
function boot() {
 ms = 0; estado = RESFRIANDO; estadoDesde = 0; compMudou = -C.minOff * 60000; bootEsperaAte = C.espLig * 60000;
 dmpUltMov = 0 - C.dmpEsp * 1000 + 5000;
 logEvt('Controlador iniciado (simulação)');
 for (let i = 0; i < 6; i++) { lerSensor(sFz, F.fz); lerSensor(sRf, F.rf); lerSensor(sEv, (F.evT)); lerSensor(sAmb, PHY.amb) }
 logEvt('Simulação: Wi-Fi não usado');
}
boot();

// ------------------------------------------------------------------ passo da simulação
const PASSO_MS = 500;
let fluxoAtual = 1;
function passo() {
 ms += PASSO_MS;
 const agora = ms;
 portasTick(agora);
 damperTick(agora);
 lerSensor(sFz, F.fz); lerSensor(sRf, F.rf); lerSensor(sEv, F.evT);  // NTC preso na parte de cima
 if (C.ambOn > 0.5) lerSensor(sAmb, PHY.amb);
 if (agora % 1000 === 0) controle(agora);
 fluxoAtual = fisica(PASSO_MS / 1000, { comp, fan, res, dmp: dmpGirando });
}
function avancar(segundos) { const n = Math.round(segundos * 1000 / PASSO_MS); for (let i = 0; i < n; i++) passo() }

// ------------------------------------------------------------------ API igual à do ESP
function estadoJson() {
 const agora = ms;
 let espera = 0; if (!comp) espera = Math.round(Math.max(minOffEf() * 60 - (agora - compMudou) / 1000, esperandoBoot(agora) ? (bootEsperaAte - agora) / 1000 : 0));
 const faltaComp = dgHorasEf() * 3600 - compSegDesdeDg, faltaTempo = C.dgMaxH * 3600 - segDesdeDg;
 let duty = segDesdeDg > 1800 ? compSegDesdeDg / segDesdeDg : 0.5; if (duty < 0.05) duty = 0.05;
 const estComp = faltaComp / duty, porComp = estComp < faltaTempo, prox = porComp ? estComp : faltaTempo;
 const v = s => s.ok ? s.t : null;
 return {
  fz: v(sFz), rf: v(sRf), ev: v(sEv), fzErr: sFz.ok ? '' : sFz.falha, rfErr: sRf.ok ? '' : sRf.falha, evErr: sEv.ok ? '' : sEv.falha,
  mv: [sFz.mv, sRf.mv, sEv.mv, sAmb.mv], amb: ambUsado() ? sAmb.t : null,
  ambErr: C.ambOn < 0.5 ? 'desligado' : sAmb.ok ? '' : sAmb.falha, ambAuto: ambAjusta(), fatorDg: fatorDegelo(), minOffAd: minOffEf() - C.minOff, alertaAmb, fzPede, rfPede, estado: NOME_ESTADO[estado], estadoSeg: Math.floor((agora - estadoDesde) / 1000),
  emerg: emergencia, dgPend: dgPendente, compEspera: Math.max(0, espera), comp, fan, res, dmp: dmpAberto, dmpMov: dmpGirando, dmpFalha, dmpAlerta, dmpConf: dmpConfirmado,
  luz, gelo, porta, portaSeg: porta ? (agora - portaDesde) / 1000 : 0,
  alertaPorta: alertaPorta && porta, delta: sFz.ok && sEv.ok ? sFz.t - sEv.t : null,
  compSegTot: compSegTotal, compSegDg: compSegDesdeDg, segDg: segDesdeDg, dgHoras: dgHorasEf(), dgMaxH: C.dgMaxH,
  fzSet: C.fzSet, rfSet: C.rfSet, dgFim: C.dgFim, dgMax: C.dgMax, gotej: C.gotej, ver: 'simulação',
  proxSeg: Math.max(0, prox), proxMot: porComp ? 'por compressor' : 'limite de tempo',
  ultDur, ultAte, ultTmax: isNaN(ultTmax) ? null : ultTmax, ultMot: ultMotivo, ultIni: ultInicio,
  hora: agoraTexto(), up: agora / 1000, ip: '—', rssi: 0, log: logBuf.slice(),
  sim: { geloTopo: F.geloT, geloBase: F.geloB, geloDreno: F.geloDr, agua: F.agua, tanque: F.tanque, fluxo: fluxoAtual,
         dmpReal: F.dmpAng < 180, dmpAng: F.dmpAng, dmpChaveRuim: F.dmpChaveRuim, dmpChaveInv: F.dmpChaveInv, portaFz: F.portaFz, portaRf: F.portaRf, fzReal: F.fz, rfReal: F.rf, evT: F.evT, evB: F.evB, dreno: F.dr },
 };
}
function cmd(c) {
 const agora = ms;
 if (c === 'degelo') { if (estado === RESFRIANDO) { pedirDegelo('manual'); return 'Degelo solicitado' } return 'Já em degelo/gotejamento' }
 if (c === 'parar') { pararDegelo(agora); return 'ok' }
 if (c === 'testarDamper') { dmpTeste = true; logEvt('Teste do damper solicitado'); return 'ok' }
 if (c === 'reiniciar') { reiniciarControlador(); return 'Reiniciado (simulação)' }
 return 'comando desconhecido';
}
function reiniciarControlador() {
 // como no ESP: estado volta a Resfriando, mínimo desligado conta de novo; memória (Preferences) mantida
 comp = fan = res = false; dmpGirando = false; dmpFalha = false; dgPendente = false; emergencia = false; segUp = 0; deltaSeg = 0;
 [sFz, sRf, sEv, sAmb].forEach(s => Object.assign(s, { t: NaN, ok: false, validou: false, ruins: 0, bons: 0, falha: 'iniciando' }));
 const base = ms; estado = RESFRIANDO; estadoDesde = base; compMudou = base - C.minOff * 60000; bootEsperaAte = base + C.espLig * 60000; dmpUltMov = base - C.dmpEsp * 1000 + 5000;
 logEvt('Controlador reiniciado (simulação)');
}
function configJson() { return { p: PARAMS.map(p => ({ k: p.k, l: p.l, u: p.u, v: C[p.k], min: p.min, max: p.max, st: p.st })), ssid: '', wuser: 'admin', wmodo: 1 } }
function salvarCfg(b) {
 let mudou = 0, fora = 0;
 for (const p of PARAMS) {
  if (!b.has(p.k)) continue;
  let v = parseFloat(String(b.get(p.k)).replace(',', '.')); if (isNaN(v)) continue;
  if (v < p.min) { v = p.min; fora++ } if (v > p.max) { v = p.max; fora++ }
  if (Math.abs(v - C[p.k]) > 1e-4) { logEvt(`Config: ${p.k} ${f2(C[p.k])} → ${f2(v)}`); C[p.k] = v; mudou++ }
 }
 return `${mudou} alteração(ões) salva(s)` + (fora ? `, ${fora} valor(es) fora do limite (ajustado/ignorado)` : '');
}
function histJson() {
 return { passo: HIST_PASSO_S, max: HIST_N, fz: hist.map(h => h.fz), rf: hist.map(h => h.rf), ev: hist.map(h => h.ev), f: hist.map(h => h.f) };
}

const SIM = {
 PHY, C, PARAMS, degelos, avancar, passo,
 get F() { return F },
 get ms() { return ms },
 estado: estadoJson,
 aplicarPreset(nome) {
  const P = nome === 'original' ? { dgFim: 7, dgExtra: 0, gotej: 2 } : { dgFim: 10, dgExtra: 3, gotej: 10 };
  for (const k in P) { if (C[k] !== P[k]) logEvt(`Config: ${k} ${f2(C[k])} → ${f2(P[k])}`); C[k] = P[k] }
 },
 comecarQuente() { const f = novaFisica(true); f.falha = F.falha; F = f; logEvt('Simulação: geladeira recém-ligada, tudo a ' + PHY.amb + ' °C') },
 api: {
  estado: async () => estadoJson(),
  hist: async () => histJson(),
  cmd: async c => cmd(c),
  config: async () => configJson(),
  salvar: async b => salvarCfg(b),
 },
};
if (typeof module !== 'undefined') module.exports = SIM; else raiz.SIM = SIM;
})(typeof window !== 'undefined' ? window : globalThis);

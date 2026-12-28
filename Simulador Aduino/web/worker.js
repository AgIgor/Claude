import { Simulacao, F } from '../motor/placa.js';
let s = null, vel = 1, pausa = false, base = 0, simBase = 0, ultQ = 0, simQ = 0, eeVer = '';
const rebase = () => { base = performance.now(); simBase = s ? s.ciclos() : 0; };
const erro = e => { s = null; postMessage({ tipo: 'erro', msg: e.message }); };
function quadro() {
  const agora = performance.now();
  if (agora - ultQ < 33) return;
  const q = s.quadro();
  q.vel = (s.ciclos() - simQ) / F / ((agora - ultQ) / 1000);
  simQ = s.ciclos(); ultQ = agora;
  postMessage({ tipo: 'quadro', q });
}
function salvarEeprom() {
  if (!s) return;
  const v = s.ee.memory.join();
  if (v !== eeVer) { eeVer = v; postMessage({ tipo: 'eeprom', dados: Array.from(s.ee.memory) }); }
}
setInterval(salvarEeprom, 1000);
function laco() {
  if (!s || pausa) return;
  try {
    const t0 = performance.now();
    let deve = simBase + ((t0 - base) / 1000) * F * vel - s.ciclos();
    if (deve > 0.15 * F * vel) { rebase(); deve = 0.02 * F * vel; }      // PC não acompanhou: roda mais devagar
    while (deve > 0 && performance.now() - t0 < 25) { const n = Math.min(deve, 32000); s.executar(n); deve -= n; }
    quadro();
  } catch (e) { return erro(e); }
  setTimeout(laco, 2);
}
const cmds = {
  iniciar(m) { s = new Simulacao(m); s.baud = m.baud; pausa = false; eeVer = s.ee.memory.join(); rebase(); ultQ = base - 1; simQ = 0; if (m.osc.length) s.osciloscopio(m.osc); laco(); },
  parar() { salvarEeprom(); s = null; },
  pausar(m) { pausa = m.on; if (!pausa) { rebase(); ultQ = performance.now() - 1; laco(); } },
  velocidade(m) { vel = m.v; if (s) rebase(); },
  reset(m) { s?.reset(m.preso); },
  entrada(m) { s?.entrada(m.id, m.v); }, mudar(m) { s?.mudar(m.id, m.props); },
  serial(m) { s?.enviarSerial(m.bytes); }, baud(m) { if (s) s.baud = m.v; }, osc(m) { s?.osciloscopio(m.canais); },
};
onmessage = ({ data }) => { try { cmds[data.cmd](data); } catch (e) { erro(e); } };

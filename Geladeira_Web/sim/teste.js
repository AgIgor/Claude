// Teste do simulador no Node: node sim/teste.js [original]
const SIM = require('./sim.js');
if (process.argv[2] === 'original') SIM.aplicarPreset('original');
SIM.PHY.umid = +(process.argv[3] || 1);
const dias = 4;
let compOn = 0, n = 0, maxRf = -99, minRf = 99, maxFz = -99, minFz = 99;
for (let h = 0; h < dias * 24; h++) {
  for (let s = 0; s < 3600; s += 60) {
    SIM.avancar(60);
    const e = SIM.estado();
    if (h > 12) { n++; if (e.comp) compOn++; const f = SIM.F;
      if (e.estado === 'Resfriando') { maxRf = Math.max(maxRf, f.rf); minRf = Math.min(minRf, f.rf); maxFz = Math.max(maxFz, f.fz); minFz = Math.min(minFz, f.fz); } }
  }
  if (h % 12 === 11) { const f = SIM.F, e = SIM.estado();
    console.log(`${String(h + 1).padStart(3)} h | fz ${f.fz.toFixed(1)} rf ${f.rf.toFixed(1)} evT ${f.evT.toFixed(1)} | gelo T ${f.geloT.toFixed(0)} B ${f.geloB.toFixed(0)} dreno ${f.geloDr.toFixed(0)} | fluxo ${(e.sim.fluxo*100).toFixed(0)}% tanque ${f.tanque.toFixed(0)} | ${e.estado}`); }
}
console.log(`duty ${(compOn / n * 100).toFixed(0)}% | rf ${minRf.toFixed(1)}..${maxRf.toFixed(1)} | fz ${minFz.toFixed(1)}..${maxFz.toFixed(1)}`);
for (const d of SIM.degelos) console.log(`degelo ${d.ini}: ${d.dur}s ${d.mot} gelo antes ${d.geloAntes.toFixed(0)} (base ${d.geloBAntes.toFixed(0)}) sobra base ${d.sobraB?.toFixed(0)} topo ${d.sobraT?.toFixed(0)}`);

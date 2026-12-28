// Painel do simulador: laço de tempo e botões da física.
(function () {
 const $ = id => document.getElementById(id);
 let vel = 60, rodando = true, ultimo = performance.now(), acum = 0;

 function laco(t) {
  const dt = Math.min(0.25, (t - ultimo) / 1000); ultimo = t;
  if (rodando) {
   acum += dt * vel;
   const s = Math.floor(acum * 2) / 2;          // passos de 0,5 s
   if (s > 0) { SIM.avancar(s); acum -= s }
  }
  requestAnimationFrame(laco);
 }
 const q = new URLSearchParams(location.search);
 if (q.get('avancar')) SIM.avancar(+q.get('avancar') * 3600);
 requestAnimationFrame(laco);

 $('sPlay').onclick = () => { rodando = !rodando; $('sPlay').textContent = rodando ? '⏸ Pausar' : '▶ Continuar'; $('sPlay').classList.toggle('on', !rodando) };
 $('sVel').onclick = e => { const b = e.target.closest('button'); if (!b) return; vel = +b.dataset.v;
  [...$('sVel').children].forEach(x => x.classList.toggle('on', x === b)) };
 document.querySelectorAll('[data-pula]').forEach(b => b.onclick = () => { SIM.avancar(+b.dataset.pula) });

 const alterna = (id, campo) => $(id).onclick = () => { SIM.F[campo] = !SIM.F[campo]; $(id).classList.toggle('on', SIM.F[campo]) };
 alterna('sPRf', 'portaRf'); alterna('sPFz', 'portaFz'); alterna('sGelo', 'geloPronto');
 alterna('sDmp', 'dmpChaveRuim'); alterna('sDmpInv', 'dmpChaveInv');
 document.querySelectorAll('[data-ntc]').forEach(s => s.onchange = () => { SIM.F.falha[s.dataset.ntc] = s.value; s.style.color = s.value == 'ok' ? '' : '#ff5d73' });
 $('sAmb').oninput = e => { SIM.PHY.amb = +e.target.value; $('sAmbV').textContent = e.target.value + ' °C' };
 $('sUmid').oninput = e => { SIM.PHY.umid = +e.target.value; $('sUmidV').textContent = (+e.target.value).toFixed(1).replace('.', ',') + '×' };
 $('sNovo').onclick = () => SIM.aplicarPreset('novo');
 $('sOrig').onclick = () => SIM.aplicarPreset('original');
 $('sQuente').onclick = () => SIM.comecarQuente();

 const g = v => v.toFixed(0) + ' g';
 const bar = (id, v, max) => $(id).style.width = Math.min(100, v / max * 100) + '%';
 setInterval(() => {
  const e = SIM.estado(), s = e.sim, f = SIM.F;
  $('sRelogio').textContent = 'Tempo simulado: ' + (SIM.ms / 3600000).toFixed(2) + ' h';
  $('sGT').textContent = g(s.geloTopo); bar('sGTb', s.geloTopo, 400);
  $('sGB').textContent = g(s.geloBase); bar('sGBb', s.geloBase, 400);
  $('sGD').textContent = g(s.geloDreno) + (s.geloDreno > 30 ? ' — ENTUPIDO' : ''); bar('sGDb', s.geloDreno, 30);
  $('sFl').textContent = (s.fluxo * 100).toFixed(0) + '%'; bar('sFlb', s.fluxo, 1);
  $('sAg').textContent = g(s.agua);
  $('sTq').textContent = g(s.tanque);
  $('sEv').textContent = s.evT.toFixed(1) + ' / ' + s.evB.toFixed(1) + ' °C';
  $('sDr').textContent = s.dreno.toFixed(1) + ' °C';
  $('sDm').innerHTML = (s.dmpReal ? 'aberto' : 'fechado') + ' (' + s.dmpAng.toFixed(0) + '°) / ' + (e.dmp ? 'aberto' : 'fechado') + (e.dmpFalha ? ' <span class="ruim">FALHA</span>' : '');
  ['sPRf', 'sPFz', 'sGelo'].forEach((id, i) => $(id).classList.toggle('on', !!f[['portaRf', 'portaFz', 'geloPronto'][i]]));
  const dg = SIM.degelos.slice(-8).reverse();
  if (dg.length) $('sDg').innerHTML = dg.map(d => `<tr><td>${d.ini}</td><td>${d.dur ? Math.floor(d.dur / 60) + ' min ' + String(d.dur % 60).padStart(2, '0') + ' s' : 'em andamento'}</td>` +
   `<td class="${d.mot && d.mot !== 'temperatura' && d.mot !== 'manual' ? 'ruim' : ''}">${d.mot || '—'}</td><td>${g(d.geloAntes)}</td>` +
   `<td class="${d.sobraB == null ? '' : d.sobraB > 20 ? 'ruim' : 'bom'}">${d.sobraB == null ? '—' : g(d.sobraB)}</td></tr>`).join('');
 }, 300);
})();

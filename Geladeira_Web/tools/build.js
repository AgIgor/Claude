// Gera, a partir de web/index.html:
//   src/pagina.h  → página em gzip embutida no firmware
//   simulador/index.html             → mesma página + simulador (sim/*.js)
// Uso: node tools/build.js
const fs = require('fs'), path = require('path'), zlib = require('zlib');
const raiz = path.join(__dirname, '..');
const ler = f => fs.readFileSync(path.join(raiz, f), 'utf8').replace(/\r\n/g, '\n');

const html = ler('web/index.html');

// ---------- pagina.h
const gz = zlib.gzipSync(Buffer.from(html, 'utf8'), { level: 9 });
const linhas = [];
for (let i = 0; i < gz.length; i += 20) linhas.push('  ' + [...gz.subarray(i, i + 20)].map(b => '0x' + b.toString(16).padStart(2, '0')).join(','));
const h = `// GERADO por tools/build.js a partir de web/index.html — não edite à mão.
// ${html.length} bytes → ${gz.length} bytes (gzip)
#pragma once
#include <Arduino.h>
const size_t PAGINA_GZ_LEN = ${gz.length};
const uint8_t PAGINA_GZ[] PROGMEM = {
${linhas.join(',\n')}
};
`;
fs.writeFileSync(path.join(raiz, 'src/pagina.h'), h);
console.log(`pagina.h: ${html.length} → ${gz.length} bytes`);

// ---------- simulador
const marcaMain = '<main id="main">';
const marcaScript = '<script>\n/* ===== acesso à API';
if (!html.includes(marcaMain) || !html.includes(marcaScript)) throw new Error('marcadores não encontrados em web/index.html');
let sim = html
 .replace('<title>Geladeira</title>', '<title>Simulador — Geladeira Web</title>\n<meta name="claude:search" content="Simulador interativo de uma geladeira frost free controlada por ESP32: mostra temperaturas, compressor, ventilador, damper, degelo e o acúmulo de gelo no evaporador, com velocidade ajustável. Dá para abrir portas, simular gelo pronto, falhas de sensor NTC e comparar ajustes de degelo. Visual escuro com geladeira animada, medidores circulares e gráfico de 24 horas.">')
 .replace(marcaMain, marcaMain + '\n' + ler('sim/painel.html'))
 .replace(marcaScript, '<script>\n' + ler('sim/sim.js') + '\n</script>\n<script>\n' + ler('sim/painel.js') + '\n</script>\n' + marcaScript);
fs.mkdirSync(path.join(raiz, 'simulador'), { recursive: true });
fs.writeFileSync(path.join(raiz, 'simulador/index.html'), sim);
console.log(`simulador/index.html: ${sim.length} bytes`);

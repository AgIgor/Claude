// Compila com o PlatformIO já instalado, sem escrever nada dentro do projeto do usuário.
import { spawn } from 'node:child_process';
import { mkdir, writeFile, readFile, readdir, rm } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const RAIZ = path.dirname(fileURLToPath(import.meta.url));
const BUILD = path.join(RAIZ, '.build');
export const BOARDS = { uno: 'uno', nano: 'nanoatmega328new', nano_old: 'nanoatmega328' };
const ACEITAS = { uno: 'uno', nanoatmega328new: 'nano', nanoatmega328: 'nano_old', pro16MHzatmega328: 'nano_old', ATmega328P: 'uno' };

function pio(args, env, aoLog) {
  return new Promise((ok, erro) => {
    const p = spawn('python', ['-m', 'platformio', ...args], { env: { ...process.env, PYTHONIOENCODING: 'utf-8', PLATFORMIO_NO_ANSI: 'true', ...env }, windowsHide: true });
    let s = '';
    const f = d => { s += d; aoLog?.(String(d)); };
    p.stdout.on('data', f); p.stderr.on('data', f);
    p.on('error', erro); p.on('close', c => ok({ codigo: c, log: s }));
  });
}
async function resultado(r, hex) {
  if (r.codigo !== 0) return { ok: false, log: r.log };
  const uso = n => { const m = r.log.match(new RegExp(n + ':.*?used (\\d+) bytes from (\\d+)')); return m ? { usado: +m[1], total: +m[2] } : null; };
  return { ok: true, log: r.log, hex: await readFile(hex, 'utf8'), ram: uso('RAM'), flash: uso('Flash') };
}

export async function compilarSketch({ codigo, placa, libs = [], nome = 'sketch' }) {
  const board = BOARDS[placa];
  if (!board) throw new Error('Placa desconhecida');
  const dir = path.join(BUILD, nome);
  await mkdir(path.join(dir, 'src'), { recursive: true });
  const deps = libs.map(l => l.trim()).filter(Boolean);
  if (deps.some(l => /[\r\n;[\]]/.test(l))) throw new Error('Nome de biblioteca inválido');
  await writeFile(path.join(dir, 'platformio.ini'), `[env:${placa}]\nplatform = atmelavr\nboard = ${board}\nframework = arduino\n${deps.length ? 'lib_deps =\n' + deps.map(l => '  ' + l).join('\n') + '\n' : ''}`);
  await writeFile(path.join(dir, 'src', 'sketch.ino'), codigo);
  const r = await pio(['run', '-d', dir, '-e', placa], {});
  return resultado(r, path.join(dir, '.pio', 'build', placa, 'firmware.hex'));
}

export async function lerAmbientes(dir) {
  const ini = await readFile(path.join(dir, 'platformio.ini'), 'utf8');
  const sec = {}; let at = null;
  for (const l of ini.split(/\r?\n/)) {
    const s = l.match(/^\[(.+?)\]/);
    if (s) { sec[at = s[1]] = {}; continue; }
    const m = l.match(/^(\w+)\s*=\s*([^;]*)/);
    if (m && at) sec[at][m[1]] = m[2].trim();
  }
  const board = (n, k = 0) => sec[n]?.board ?? (k < 5 && sec[n]?.extends ? board(sec[n].extends.split(',')[0].trim(), k + 1) : sec.env?.board);
  return Object.keys(sec).filter(n => n.startsWith('env:')).map(n => ({ env: n.slice(4), placa: ACEITAS[board(n)] })).filter(e => e.placa);
}
export async function compilarProjeto({ dir, env }) {
  const amb = (await lerAmbientes(dir)).find(e => e.env === env);
  if (!amb) throw new Error('Este projeto não tem um ambiente Uno/Nano com esse nome');
  const ws = path.join(BUILD, 'proj-' + createHash('sha1').update(dir.toLowerCase()).digest('hex').slice(0, 10));
  await mkdir(ws, { recursive: true });
  const r = await pio(['run', '-d', dir, '-e', env], { PLATFORMIO_WORKSPACE_DIR: ws });
  return { ...(await resultado(r, path.join(ws, 'build', env, 'firmware.hex'))), placa: amb.placa };
}
export async function acharProjetos(raiz, nivel = 3) {
  const out = [];
  const anda = async (d, n) => {
    let it; try { it = await readdir(d, { withFileTypes: true }); } catch { return; }
    if (it.some(x => x.name === 'platformio.ini')) {
      const envs = await lerAmbientes(d).catch(() => []);
      if (envs.length) out.push({ dir: d, nome: path.relative(raiz, d), envs });
      return;
    }
    if (n > 0) await Promise.all(it.filter(x => x.isDirectory() && !/^(\.|node_modules)/.test(x.name) && path.join(d, x.name) !== RAIZ).map(x => anda(path.join(d, x.name), n - 1)));
  };
  await anda(raiz, nivel);
  return out.sort((a, b) => a.nome.localeCompare(b.nome));
}

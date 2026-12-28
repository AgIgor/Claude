import { build } from 'esbuild';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const R = path.dirname(fileURLToPath(import.meta.url));
await build({ absWorkingDir: R, entryPoints: { app: 'web/app.js', worker: 'web/worker.js' }, outdir: 'web/dist', bundle: true, format: 'esm', minify: true, target: 'chrome120', logLevel: 'warning' });
console.log('web/dist pronto');

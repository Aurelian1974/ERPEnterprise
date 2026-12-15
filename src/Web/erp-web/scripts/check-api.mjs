// UI-03b: contractul din depozit (openapi/erp-api.json, src/api/schema.d.ts) este cel generat de la Host-ul pornit, nu unul completat de mana.
// Ia documentul OpenAPI (ERP_OPENAPI_URL, implicit Host-ul de dezvoltare), genereaza tipurile intr-un folder temporar si le compara cu
// fisierele din depozit. Nu scrie nimic in depozit; la diferenta iese cu 1. Rulat de build/test-e2e.ps1 inaintea testelor.
import { execFileSync } from 'node:child_process';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
const folder = await mkdtemp(join(tmpdir(), 'erp-api-'));
const lines = (text) => text.replaceAll('\r\n', '\n').split('\n');

/** Prima linie diferita (numarata de la 1) sau 0 cand fisierele sunt la fel, fara a tine seama de sfarsitul de linie. */
function firstDifference(expected, actual) {
  const a = lines(expected);
  const b = lines(actual);
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    if (a[i] !== b[i]) return i + 1;
  }
  return 0;
}

let failed = false;
try {
  const json = join(folder, 'erp-api.json');
  const types = join(folder, 'schema.d.ts');
  execFileSync(process.execPath, [join(root, 'scripts', 'fetch-openapi.mjs')], { cwd: root, stdio: 'inherit', env: { ...process.env, ERP_OPENAPI_OUT: json } });
  execFileSync(process.execPath, [join(root, 'node_modules', 'openapi-typescript', 'bin', 'cli.js'), json, '-o', types], { cwd: root, stdio: 'inherit' });

  for (const [committed, generated] of [
    ['openapi/erp-api.json', json],
    ['src/api/schema.d.ts', types],
  ]) {
    const line = firstDifference(await readFile(generated, 'utf8'), await readFile(join(root, committed), 'utf8'));
    if (line > 0) {
      failed = true;
      console.error(
        `check:api: ${committed} diferă de contractul generat de la Host (prima linie diferită: ${line}). Rulați „npm run api” și puneți fișierele în același commit (UI-03b).`,
      );
    }
  }
} finally {
  await rm(folder, { recursive: true, force: true });
}

if (failed) process.exit(1);
console.log('check:api: openapi/erp-api.json și src/api/schema.d.ts sunt cele generate de la Host.');

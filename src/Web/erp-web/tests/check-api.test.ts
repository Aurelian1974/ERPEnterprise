import { spawn } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, describe, expect, it } from 'vitest';

/**
 * UI-03b: scriptul `npm run check:api`, cu un server local care raspunde in locul Host-ului. Primul test serveste chiar contractul din
 * depozit, deci prinde si un schema.d.ts care nu e generat din openapi/erp-api.json, fara Host pornit. Compararea cu Host-ul real ramane
 * in build/test-e2e.ps1.
 */
const web = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const committed = readFileSync(resolve(web, 'openapi', 'erp-api.json'), 'utf8');

let server: Server | undefined;

/** Porneste serverul cu raspunsul dat si ruleaza verificarea; intoarce codul de iesire si tot ce a scris. */
async function checkApi(status: number, body: string): Promise<{ code: number | null; output: string }> {
  const started = createServer((_, response) => {
    response.writeHead(status, { 'Content-Type': 'application/json' }).end(body);
  });
  server = started;
  await new Promise<void>((done) => started.listen(0, '127.0.0.1', done));
  const { port } = started.address() as AddressInfo;
  return new Promise((done, fail) => {
    const child = spawn(process.execPath, [resolve(web, 'scripts', 'check-api.mjs')], {
      cwd: web,
      env: { ...process.env, ERP_OPENAPI_URL: `http://127.0.0.1:${String(port)}/openapi/v1.json` },
    });
    let output = '';
    child.stdout.on('data', (chunk: Buffer) => (output += chunk.toString('utf8')));
    child.stderr.on('data', (chunk: Buffer) => (output += chunk.toString('utf8')));
    child.on('error', fail);
    child.on('close', (code) => done({ code, output }));
  });
}

describe('check:api', { timeout: 60_000 }, () => {
  afterEach(() => {
    server?.close();
    server = undefined;
  });

  it('trece când contractul și tipurile din depozit sunt cele generate', async () => {
    const result = await checkApi(200, committed);
    expect(result.output).toContain('sunt cele generate de la Host');
    expect(result.code).toBe(0);
  });

  it('pică la un contract diferit și numește ambele fișiere rămase în urmă', async () => {
    const document = JSON.parse(committed) as { paths: Record<string, unknown> };
    document.paths['/api/proba/check-api'] = { get: { responses: { 200: { description: 'OK' } } } };
    const result = await checkApi(200, JSON.stringify(document));
    expect(result.output).toContain('openapi/erp-api.json diferă');
    expect(result.output).toContain('src/api/schema.d.ts diferă');
    expect(result.output).toContain('npm run api');
    expect(result.code).toBe(1);
  });

  it('pică atunci când Host-ul răspunde cu eroare', async () => {
    const result = await checkApi(503, '{}');
    expect(result.output).toContain('a răspuns 503');
    expect(result.code).not.toBe(0);
  });
});

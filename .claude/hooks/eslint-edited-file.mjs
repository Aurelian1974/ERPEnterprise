// Hook PostToolUse (Edit|Write) pentru Claude Code: dupa modificarea unui .ts/.tsx din src/Web/erp-web, ruleaza ESLint pe fisierul acela
// cu regulile fara informatii de tip (eslint.fast.config.js: circa 2 secunde pe fisier; decizia DS27). Regulile cu tipuri din `npm run lint`
// se verifica la commit, la revizuirea pasului si in ci-web.yml. Fara probleme: tacut. Cu probleme: codul 2 si iesirea ESLint pe stderr, pe care Claude o
// primeste si o corecteaza imediat, nu abia la hook-ul pre-commit sau in CI.
import { spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const web = path.join(root, 'src', 'Web', 'erp-web');

let input = '';
for await (const chunk of process.stdin) input += chunk;

let file;
try {
  const payload = JSON.parse(input);
  file = payload.tool_input?.file_path ?? payload.tool_response?.filePath;
} catch {
  process.exit(0);
}
if (typeof file !== 'string') process.exit(0);

const absolute = path.resolve(file);
const relative = path.relative(web, absolute);
if (relative.startsWith('..') || path.isAbsolute(relative) || !/\.(ts|tsx)$/.test(relative) || !existsSync(absolute)) process.exit(0);

const eslint = path.join(web, 'node_modules', 'eslint', 'bin', 'eslint.js');
if (!existsSync(eslint)) process.exit(0);

const result = spawnSync(process.execPath, [eslint, '--config', 'eslint.fast.config.js', '--no-warn-ignored', relative], { cwd: web, encoding: 'utf8' });
if (result.status === 1) {
  process.stderr.write(`ESLint a găsit probleme în ${relative}:\n${result.stdout}${result.stderr}`);
  process.exit(2);
}
process.exit(0);

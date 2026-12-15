// O regulă ESLint se dezactivează numai pe rândul următor, cu regula numită și cu motiv (UI-01):
//   // eslint-disable-next-line <regulă> -- <motiv>
// Verificarea refuză dezactivările pe tot fișierul, cele pe același rând (eslint-disable-line), cele fără regulă și cele
// fără motiv. Caută în src, tests și e2e. Rulare: npm run check:disable.
import fs from 'node:fs';
import path from 'node:path';
import process from 'node:process';

const allowed = /eslint-disable-next-line\s+[@\w/-]+(\s*,\s*[@\w/-]+)*\s+--\s+\S.{9,}/;

/** Rândurile cu o dezactivare care nu are forma cerută: [numărul rândului, textul]. */
export function badDisables(text) {
  return text
    .split(/\r?\n/)
    .map((line, index) => [index + 1, line.trim()])
    .filter(([, line]) => /eslint-(disable|enable)/.test(line) && !allowed.test(line));
}

function* sources(dir) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      yield* sources(full);
    } else if (/\.(ts|tsx)$/.test(entry.name) && entry.name !== 'schema.d.ts') {
      yield full;
    }
  }
}

if (process.argv[1] !== undefined && path.resolve(process.argv[1]) === path.resolve(import.meta.dirname, 'check-eslint-disable.mjs')) {
  const root = process.cwd();
  let count = 0;
  for (const dir of ['src', 'tests', 'e2e'].map((d) => path.join(root, d)).filter((d) => fs.existsSync(d))) {
    for (const file of sources(dir)) {
      for (const [line, text] of badDisables(fs.readFileSync(file, 'utf8'))) {
        count += 1;
        console.error(`${path.relative(root, file).replaceAll('\\', '/')}:${line}  ${text}`);
      }
    }
  }
  if (count > 0) {
    console.error(`check-eslint-disable: ${count} dezactivări fără forma „// eslint-disable-next-line <regulă> -- <motiv>”.`);
    process.exit(1);
  }
  console.log('check-eslint-disable: în regulă.');
}

import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, it } from 'vitest';

/**
 * Clasa `grid` e a formularelor (`display: grid`): pusa pe un <table>, capul si randurile nu se mai aliniaza
 * pe coloane (R143). Testul citeste sursele ca text, fiindca jsdom nu aplica foaia de stil.
 */
const src = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'src');

function sources(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);
    if (entry.isDirectory()) return sources(path);
    return entry.name.endsWith('.tsx') ? [path] : [];
  });
}

/** Etichetele <table ...> dintr-o sursa, pana la sfarsitul lor real: un `>` dintr-o expresie (`=>`) sau dintr-un text nu le incheie. */
function tableTags(text: string): string[] {
  const tags: string[] = [];
  for (const match of text.matchAll(/<table\b/g)) {
    let depth = 0;
    let quote = '';
    let end = match.index + match[0].length;
    for (; end < text.length; end += 1) {
      const char = text[end] ?? '';
      if (quote !== '') {
        if (char === quote) quote = '';
      } else if (char === '"' || char === "'" || char === '`') quote = char;
      else if (char === '{') depth += 1;
      else if (char === '}') depth -= 1;
      else if (char === '>' && depth === 0) break;
    }
    tags.push(text.slice(match.index, end + 1));
  }
  return tags;
}

/** De ce e refuzata o eticheta: are clasa `grid` sau clasa ei nu e un text simplu, deci nu se poate verifica aici. */
function problem(tag: string): string | null {
  if (!/\bclassName=/.test(tag)) return null;
  const literal = /\bclassName="([^"]*)"/.exec(tag)?.[1];
  if (literal === undefined) return 'clasa nu e un text simplu';
  return literal.split(/\s+/).includes('grid') ? 'clasa grid' : null;
}

it('niciun tabel nu foloseste clasa de asezare a formularelor', () => {
  const found = sources(src).flatMap((path) =>
    tableTags(readFileSync(path, 'utf8')).flatMap((tag) => {
      const why = problem(tag);
      return why === null ? [] : [`${relative(src, path)}: ${why}: ${tag}`];
    }),
  );
  expect(found).toEqual([]);
});

it('verificarea vede clasa si dupa un atribut cu sageata si refuza clasa calculata', () => {
  const [arrow] = tableTags('<div><table onClick={() => go(1 > 0)} className="grid compact"><tr /></table></div>');
  expect(problem(arrow ?? '')).toBe('clasa grid');
  expect(problem("<table className={wide ? 'grid' : 'simple'}>")).toBe('clasa nu e un text simplu');
  expect(problem('<table className="simple compact">')).toBeNull();
  expect(problem('<table>')).toBeNull();
});

import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';

// Un câmp numeric nemarcat (`inputMode="decimal"`, clasa `num`, `numeric` la TextField, `num` la câmpurile locale) scapă explicației și opririi
// comune a scrierilor ambigue (`components/ambiguousFields`, R239): „4.975” ar primi alt mesaj sau niciunul. Se caută după numele valorii.

const SRC = path.resolve(import.meta.dirname, '../src');
// `invoiceSplitDays` („10,20”) e o listă de zile, nu un număr.
const NUMERIC_NAME = /(?:qty|quantity|price|amount|balance|(?<!split)days|percent|pct|rate|weightKg|volumeM3|factor|factorToBase|limit|cost)$/i;
const MARKED = /inputMode="decimal"|inputMode=\{[^}]*'decimal'|\bnum\b|\bnumeric\b|type="(?:number|checkbox|radio|date|file)"/;
/** La `TextField`, `className` ajunge pe cadrul câmpului, nu pe `input`: numai `numeric` îl marchează. */
const isMarked = (tag: string) => MARKED.test(tag.startsWith('<TextField') ? tag.replace(/\bclassName="[^"]*"/, '') : tag);

/** Etichetele de deschidere ale câmpurilor de text, până la `>` din afara acoladelor. */
function* textFields(source: string): Generator<string> {
  for (const start of source.matchAll(/<(?:input|TextField|LabeledInput)\b/g)) {
    let depth = 0;
    for (let at = start.index; at < source.length; at += 1) {
      const char = source[at];
      if (char === '{') depth += 1;
      else if (char === '}') depth -= 1;
      else if (char === '>' && depth === 0) {
        yield source.slice(start.index, at);
        break;
      }
    }
  }
}

/** Numele valorii câmpului: `name="amount"`, ``name={`lines.${index}.amount`}`` sau un nume numeric din `value={drafts[l.id]?.qty ?? ''}`. */
function nameOf(tag: string): string {
  const name = /\bname="([\w.]+)"/.exec(tag)?.[1] ?? /\bname=\{`[^`]*?(\w+)`\}/.exec(tag)?.[1];
  const value = /\bvalue=\{([^}]*)\}/.exec(tag)?.[1] ?? '';
  return name ?? value.match(/\w+/g)?.find((word) => NUMERIC_NAME.test(word)) ?? '';
}

const unmarked = (source: string) => [...textFields(source)].filter((tag) => NUMERIC_NAME.test(nameOf(tag)) && !isMarked(tag)).map(nameOf);

/** Poziția parantezei care o închide pe cea de la `start`. */
function closing(source: string, start: number, open: string, close: string): number {
  let depth = 0;
  for (let at = start; at < source.length; at += 1) {
    if (source[at] === open) depth += 1;
    else if (source[at] === close && --depth === 0) return at;
  }
  return source.length;
}

/** O verificare a câmpurilor, după numele ei: `hasErrors(errors)`, `badAmount`, `checked.problems`, `Number.isNaN(qty)`. */
const CHECK = /\b(?:\w*[eE]rrors?|\w*[iI]nvalid\w*|(?:is)?[bB]ad(?:[A-Z]\w*)?|is(?:Wrong|Unreadable)|\w*[pP]roblems?|isNaN)\b/;

/**
 * Ieșirea timpurie a unui formular care își verifică singur câmpurile: `if (errors…) return;`, pe un rând sau pe mai multe, cu sau fără
 * acolade, fără `useErrorStop`. În `exclusive(…)` și în `catch` numărul ambiguu a fost oprit deja, înaintea funcției.
 */
function silentStops(source: string): string[] {
  const guarded = [...source.matchAll(/\bexclusive\(|\bcatch \(\w+\) \{/g)].map(({ 0: text, index }) => {
    const start = index + text.length - 1;
    return [start, text.endsWith('{') ? closing(source, start, '{', '}') : closing(source, start, '(', ')')] as const;
  });
  return [...source.matchAll(/\bif \(/g)].flatMap(({ index }) => {
    const end = closing(source, index + 3, '(', ')');
    const condition = source.slice(index + 4, end);
    if (!CHECK.test(condition.replace(/\berrors === undefined/g, '')) || condition.includes('stopped(')) return [];
    if (guarded.some(([from, to]) => from < index && index < to)) return [];
    const rest = source.slice(end + 1).trimStart();
    const body = rest.startsWith('{') ? rest.slice(1, closing(rest, 0, '{', '}')) : rest.slice(0, rest.indexOf(';') + 1);
    return /\breturn;\s*$/.test(body) ? [condition.replace(/\s+/g, ' ').trim()] : [];
  });
}

/** Refuzuri fără formular de oprit: scanarea unui cod și cantitatea salvată la ieșirea din câmp, care își spune singură refuzul. */
const NOT_FORMS = ["fixedAssets/TransfersPage.tsx 'error' in found", 'purchasing/NeedsPages.tsx Number.isNaN(qty)'];

describe('formularele care își verifică singure câmpurile', () => {
  it('se opresc prin `useErrorStop`, care arată numărul ambiguu și îi dă focusul', () => {
    const found = readdirSync(SRC, { recursive: true, encoding: 'utf8' })
      .filter((file) => file.endsWith('.tsx') && !file.includes('.test.'))
      .flatMap((file) => silentStops(readFileSync(path.join(SRC, file), 'utf8')).map((line) => `${file.replaceAll('\\', '/')} ${line}`));
    expect(found.sort()).toEqual(NOT_FORMS);
  });

  it('proba: oprirea tăcută e găsită, cea comună nu', () => {
    expect(silentStops('    if (hasErrors(errors)) return;')).toHaveLength(1);
    expect(silentStops('if (partner === undefined || badAmount) return;')).toHaveLength(1);
    expect(silentStops('if (\n  partner === undefined ||\n  lines.some((l) => badQty(l))\n)\n  return;')).toHaveLength(1);
    expect(silentStops("if (Number.isNaN(value)) {\n  setError(t('x'));\n  return;\n}")).toHaveLength(1);
    expect(silentStops('    if (stopped(hasErrors(errors))) return;\n    if (detail.data === undefined) return;')).toEqual([]);
    expect(silentStops('const save = exclusive(async () => {\n  if (invalid) return;\n});\nif (!isLoading) return;')).toEqual([]);
  });
});

describe('câmpurile numerice', () => {
  it('sunt marcate, ca scrierea ambiguă să fie explicată și oprită', () => {
    const found = readdirSync(SRC, { recursive: true, encoding: 'utf8' })
      .filter((file) => file.endsWith('.tsx') && !file.includes('.test.'))
      .flatMap((file) => unmarked(readFileSync(path.join(SRC, file), 'utf8')).map((name) => `${file.replaceAll('\\', '/')} ${name}`));
    expect(found).toEqual([]);
  });

  it('proba: un câmp nemarcat e găsit, unul marcat nu', () => {
    expect(unmarked('<LabeledInput label={t(`a`)} value={draft.ratePct} onChange={(x) => set({ x })} />')).toEqual(['ratePct']);
    expect(unmarked('<LabeledInput num value={draft.ratePct} /><input inputMode="decimal" value={qty} /><TextField name="code" />')).toEqual([]);
    expect(unmarked('<TextField name={`lines.${index}.amount`} label="x" className="compact num" />')).toEqual(['amount']);
    expect(unmarked('<TextField name={`lines.${index}.amount`} numeric className="compact num" /><input className="num" value={qty} />')).toEqual([]);
  });
});

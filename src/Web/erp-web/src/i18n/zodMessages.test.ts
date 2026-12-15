import { describe, expect, it } from 'vitest';
import { z } from 'zod';
import { characters } from './zodMessages';

describe('mesajele implicite zod', () => {
  it('folosește pluralul românesc', () => {
    expect([1, 5, 19, 20, 100, 101, 119, 120].map(characters)).toEqual([
      '1 caracter',
      '5 caractere',
      '19 caractere',
      '20 de caractere',
      '100 de caractere',
      '101 caractere',
      '119 caractere',
      '120 de caractere',
    ]);
  });

  it('dă mesaje în română unde schema nu are mesaj și păstrează mesajul schemei', () => {
    const issue = (schema: z.ZodType, value: unknown) => schema.safeParse(value).error?.issues[0]?.message;
    expect(issue(z.string().max(100), 'x'.repeat(101))).toBe('Cel mult 100 de caractere.');
    expect(issue(z.string().min(1), '')).toBe('Câmpul este obligatoriu.');
    expect(issue(z.number().max(4), 5)).toBe('Valoarea este cel mult 4.');
    expect(issue(z.string(), undefined)).toBe('Câmpul este obligatoriu.');
    expect(issue(z.string().max(3, 'Propriu.'), 'abcd')).toBe('Propriu.');
  });
});

import { describe, expect, it } from 'vitest';
import { bucketsError } from './stockConfigApi';
import { num, toCsv } from './stockReportsApi';

describe('rapoartele de stoc', () => {
  it('exportă CSV cu BOM, „;” și ghilimele dublate unde e nevoie', () => {
    const csv = toCsv(
      ['Cod', 'Denumire'],
      [
        ['A1', 'Șurub; M8'],
        ['B2', 'Cui "mic"'],
        ['C3', null],
      ],
    );

    expect(csv).toBe('\uFEFFCod;Denumire\r\nA1;"Șurub; M8"\r\nB2;"Cui ""mic"""\r\nC3;');
  });

  it('afișează sumele în format românesc și lipsa valorii ca linie', () => {
    expect(num('1234.5', 2)).toBe('1.234,50');
    expect(num(null)).toBe('—');
  });
});

describe('intervalele de vechime', () => {
  it('cer primul interval de la 0, fără repetări, cel mult 10, procente 0–100', () => {
    expect(
      bucketsError([
        { fromDays: 0, depreciationPct: '0' },
        { fromDays: 181, depreciationPct: '20' },
      ]),
    ).toBeUndefined();
    expect(bucketsError([{ fromDays: 30, depreciationPct: '0' }])).toBe('first');
    expect(
      bucketsError([
        { fromDays: 0, depreciationPct: '0' },
        { fromDays: 0, depreciationPct: '5' },
      ]),
    ).toBe('duplicate');
    expect(bucketsError([{ fromDays: 0, depreciationPct: '120' }])).toBe('pct');
    expect(bucketsError([])).toBe('count');
  });
});

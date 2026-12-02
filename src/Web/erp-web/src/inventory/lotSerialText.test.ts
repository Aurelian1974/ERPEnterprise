import { describe, expect, it } from 'vitest';
import { lotSerialText } from './StockBalancePages';

describe('lotSerialText (fișa de magazie)', () => {
  it('arată lotul și seria împreună când articolul are ambele', () => {
    expect(lotSerialText('Lot 1', 'ALPHA 2')).toBe('Lot 1 · ALPHA 2');
  });

  it('arată doar ce există', () => {
    expect(lotSerialText('Lot 1', null)).toBe('Lot 1');
    expect(lotSerialText(null, 'ALPHA 2')).toBe('ALPHA 2');
    expect(lotSerialText(undefined, '')).toBe('');
  });
});

import { describe, expect, it } from 'vitest';
import { isBarcode, isGtin } from './barcodes';

// Aceleași cazuri ca pe server (`Barcodes.IsValid`): lungimea și cifra de control GS1.
describe('codul de bare', () => {
  it.each(['5941234500018', '96385074', '15941234500015'])('%s e GTIN valid', (code) => {
    expect(isGtin(code)).toBe(true);
    expect(isBarcode(code)).toBe(true);
  });

  it.each(['5941234500019', '96385075', '15941234500016'])('%s are cifra de control greșită', (code) => {
    expect(isGtin(code)).toBe(false);
    expect(isBarcode(code)).toBe(false);
  });

  it.each(['123456789012', 'INT-01', '7', 'INTERN-1', 'INTERN-123456'])('%s e cod intern, nu GTIN', (code) => {
    expect(isGtin(code)).toBe(false);
    expect(isBarcode(code)).toBe(true);
  });

  it.each(['', 'cu spațiu', 'x'.repeat(51)])('„%s” nu e cod de bare', (code) => {
    expect(isBarcode(code)).toBe(false);
  });
});

import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { UomSelect } from './UomSelect';

// Articolul din captura de ecran: setul „Fructe” (kg, buc), iar fisa articolului nu are exceptii de la set (Uoms gol).
vi.mock('../items/itemApi', () => ({
  useItem: (id: number | undefined) => ({ data: id === undefined ? undefined : { uomSetId: 6, baseUomId: 5, uoms: [] } }),
  useItemLookups: () => ({
    data: {
      units: [{ id: 1, code: 'buc', isActive: true }, { id: 5, code: 'kg', isActive: true }, { id: 9, code: 'cm', isActive: true }],
      uomSets: [{ id: 6, lines: [{ uomId: 5 }, { uomId: 1 }] }],
    },
  }),
}));

const options = () => screen.getAllByRole('option').map((o) => o.textContent);

describe('UomSelect', () => {
  it('arată unitățile setului articolului chiar dacă fișa nu are excepții', () => {
    render(<UomSelect itemId={10} value={null} onChange={() => undefined} label="UM" />);
    expect(options()).toEqual(['', 'buc', 'kg']);
  });

  it('fără articol cunoscut arată toate unitățile active', () => {
    render(<UomSelect itemId={null} value={null} onChange={() => undefined} label="UM" />);
    expect(options()).toEqual(['', 'buc', 'kg', 'cm']);
  });
});

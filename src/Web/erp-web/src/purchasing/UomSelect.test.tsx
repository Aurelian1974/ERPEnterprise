import { render, screen } from '@testing-library/react';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { UomSelect } from './UomSelect';

// Articolul din captura de ecran: setul „Fructe” (kg, buc), iar fisa articolului nu are exceptii de la set (Uoms gol).
vi.mock('../items/itemApi', () => ({
  useItem: (id: number | undefined) => ({ data: id === undefined ? undefined : { uomSetId: 6, baseUomId: 5, uoms: [] } }),
  useItemLookups: () => ({
    data: {
      units: [
        { id: 1, code: 'buc', isActive: true },
        { id: 5, code: 'kg', isActive: true },
        { id: 9, code: 'cm', isActive: true },
      ],
      uomSets: [{ id: 6, lines: [{ uomId: 5 }, { uomId: 1 }] }],
    },
  }),
}));

const options = () => screen.getAllByRole('option').map((o) => o.textContent);

describe('UomSelect', () => {
  it('arată unitățile setului articolului chiar dacă fișa nu are excepții', () => {
    render(<UomSelect itemId={10} value={null} onChange={() => undefined} label="UM" />);
    expect(options()).toEqual(['kg', 'buc']);
  });

  it('preia UM de bază al articolului când nu e aleasă nicio unitate, fără linie goală', () => {
    const onChange = vi.fn();
    render(<UomSelect itemId={10} value={null} onChange={onChange} label="UM" />);
    expect(onChange).toHaveBeenCalledWith(5);
    expect(screen.getByRole<HTMLSelectElement>('combobox').value).toBe('5');
  });

  it('UM-ul preluat se poate anunța separat de cel ales, iar cu alegere obligatorie nu se preia nimic', () => {
    const onChange = vi.fn();
    const onSuggest = vi.fn();
    const { rerender } = render(<UomSelect itemId={10} value={null} onChange={onChange} onSuggest={onSuggest} label="UM" />);
    expect(onSuggest).toHaveBeenCalledWith(5);
    onSuggest.mockClear();
    rerender(<UomSelect itemId={10} value={null} onChange={onChange} onSuggest={onSuggest} mustChoose label="UM" />);
    expect(onSuggest).not.toHaveBeenCalled();
    expect(onChange).not.toHaveBeenCalled();
    expect(options()).toEqual(['', 'kg', 'buc']);
    expect(screen.getByRole<HTMLSelectElement>('combobox').value).toBe('');
  });

  it('două linii fără UM îl primesc amândouă, deși fiecare își scrie propunerea peste aceeași ciornă', () => {
    const Lines = () => {
      const [draft, setDraft] = useState<{ readonly a: number | null; readonly b: number | null }>({ a: null, b: null });
      return (
        <>
          <UomSelect itemId={10} value={draft.a} onChange={(id) => setDraft({ ...draft, a: id })} label="UM 1" />
          <UomSelect itemId={10} value={draft.b} onChange={(id) => setDraft({ ...draft, b: id })} label="UM 2" />
          <output>{JSON.stringify(draft)}</output>
        </>
      );
    };
    render(<Lines />);
    expect(screen.getByRole('status')).toHaveTextContent('{"a":5,"b":5}');
  });

  it('nu schimbă unitatea deja aleasă', () => {
    const onChange = vi.fn();
    render(<UomSelect itemId={10} value={1} onChange={onChange} label="UM" />);
    expect(onChange).not.toHaveBeenCalled();
  });

  it('fără articol cunoscut arată toate unitățile active', () => {
    render(<UomSelect itemId={null} value={null} onChange={() => undefined} label="UM" />);
    expect(options()).toEqual(['', 'buc', 'kg', 'cm']);
  });
});

describe('UomSelect cu UM de bază și set de UM', () => {
  it('arată buc (baza), set și cutie, cu baza prima și preselectată', async () => {
    vi.resetModules();
    vi.doMock('../items/itemApi', () => ({
      useItem: () => ({ data: { uomSetId: 7, baseUomId: 1, uoms: [] } }),
      useItemLookups: () => ({
        data: {
          units: [
            { id: 2, code: 'set', isActive: true },
            { id: 3, code: 'cutie', isActive: true },
            { id: 1, code: 'buc', isActive: true },
            { id: 9, code: 'cm', isActive: true },
          ],
          uomSets: [{ id: 7, lines: [{ uomId: 2 }, { uomId: 3 }] }],
        },
      }),
    }));
    const { UomSelect: Select } = await import('./UomSelect');
    const onChange = vi.fn();
    render(<Select itemId={10} value={null} onChange={onChange} label="UM" />);
    expect(screen.getAllByRole('option').map((o) => o.textContent)).toEqual(['buc', 'set', 'cutie']);
    expect(onChange).toHaveBeenCalledWith(1);
  });
});

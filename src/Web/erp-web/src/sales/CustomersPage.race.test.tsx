import { act, fireEvent, render, screen } from '@testing-library/react';
import { useLayoutEffect, useState, useSyncExternalStore } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { CustomersPage } from './CustomersPage';

// Lista clienților ținută într-un depozit pe care testul îl schimbă sincron, ca schimbarea ei și prima tastă din fișă să
// ajungă în aceeași randare (R202 b).
const list = vi.hoisted(() => {
  let rows: unknown[] = [];
  const listeners = new Set<() => void>();
  return {
    get: () => rows,
    set: (next: unknown[]) => {
      rows = next;
      for (const listener of listeners) listener();
    },
    subscribe: (listener: () => void) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
  };
});

/** Fișele deschise (montate), în ordine. */
const opened = vi.hoisted(() => ({ ids: [] as number[] }));

/** Cheile de text cerute la randare, în ordine. */
const texts = vi.hoisted(() => ({ keys: [] as string[] }));
vi.mock('../i18n', async (original) => {
  const actual = await original<typeof import('../i18n')>();
  return {
    ...actual,
    t: ((key, values) => {
      texts.keys.push(key);
      return actual.t(key, values);
    }) as typeof actual.t,
  };
});

vi.mock('../api/session', () => ({ useCurrentUser: () => ({ data: { permissions: [], modules: ['Sales'] } }) }));
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null }));
vi.mock('./salesApi', async (original) => ({
  ...(await original<typeof import('./salesApi')>()),
  useCustomers: () => ({ data: useSyncExternalStore(list.subscribe, list.get), isError: false, isFetching: false }),
  useFormerCreditLimits: () => ({ data: [], isError: false }),
}));
vi.mock('./CustomerTermsPanel', () => ({
  CustomerTermsPanel: ({ partnerId }: { readonly partnerId: number }) => {
    const [value, setValue] = useState('');
    useLayoutEffect(() => {
      opened.ids.push(partnerId);
    }, [partnerId]);
    useUnsavedChanges(value !== '');
    return <input aria-label="limita" value={value} onChange={(e) => setValue(e.target.value)} />;
  },
}));

const customer = (id: number, name: string) => ({
  partnerId: id,
  partnerCode: `C${id}`,
  partnerName: name,
  creditLimitAmount: null,
  isBlocked: false,
  cashOnly: false,
});
const heading = () => screen.getByRole('heading', { level: 2 }).textContent;
const limit = () => screen.getByLabelText<HTMLInputElement>('limita').value;

describe('Vânzări › Clienți: fișa deschisă implicit (R202)', () => {
  afterEach(() => unsavedChanges.clear());

  it('prima tastă sosită în aceeași randare cu lista din care clientul deschis a dispărut păstrează fișa și textul (UI-18)', async () => {
    list.set([customer(1, 'Alfa SRL'), customer(2, 'Beta SRL')]);
    render(<CustomersPage />);
    await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });

    act(() => {
      list.set([customer(2, 'Beta SRL')]);
      fireEvent.change(screen.getByLabelText('limita'), { target: { value: '7500' } });
    });
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);

    // Fișa ieșită din listă cu modificări rămâne aleasă și după ce modificările dispar (salvare sau ștergerea textului),
    // ca în ecranele cu useGuardedSelection: nu sare singură pe primul rând.
    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '' } });
    act(() => list.set([customer(2, 'Beta SRL'), customer(3, 'Gama SRL')]));
    expect([heading(), limit()]).toEqual(['Alfa SRL', '']);
  });

  it('fișa primului client apare din prima randare, fără cadrul „alegeți un client” (UI-12)', async () => {
    list.set([customer(1, 'Alfa SRL'), customer(2, 'Beta SRL')]);
    texts.keys.length = 0;
    render(<CustomersPage />);
    await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });
    // Textul „alegeți un client” nu e cerut în nicio randare: pagina nu trece printr-un cadru fără fișă.
    expect(texts.keys).toContain('sales.cust.subtitle');
    expect(texts.keys).not.toContain('sales.cust.pick');
  });

  it('la renunțare se deschide direct clientul ales, nu întâi primul rând al listei', async () => {
    list.set([customer(1, 'Alfa SRL'), customer(2, 'Beta SRL'), customer(3, 'Gama SRL')]);
    render(<CustomersPage />);
    await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });
    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '7500' } });
    act(() => list.set([customer(2, 'Beta SRL'), customer(3, 'Gama SRL')]));
    opened.ids.length = 0;

    fireEvent.click(screen.getByText('Gama SRL', { selector: 'button' }));
    await act(async () => {
      unsavedChanges.answer(true);
      await Promise.resolve();
    });
    await screen.findByRole('heading', { level: 2, name: 'Gama SRL' });
    expect(opened.ids).toEqual([3]);
  });

  it('alt client ajuns pe primul rând nu mută fișa deschisă implicit, nici fără modificări nesalvate (UI-12)', async () => {
    list.set([customer(1, 'Alfa SRL'), customer(2, 'Beta SRL')]);
    render(<CustomersPage />);
    await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });

    act(() => list.set([customer(5, 'Aaa Nou SRL'), customer(1, 'Alfa Redenumit SRL')]));
    expect(heading()).toBe('Alfa Redenumit SRL');

    // Clientul deschis iese din listă: fără modificări nesalvate, fișa trece pe primul rând.
    act(() => list.set([customer(5, 'Aaa Nou SRL')]));
    await screen.findByRole('heading', { level: 2, name: 'Aaa Nou SRL' });
  });
});

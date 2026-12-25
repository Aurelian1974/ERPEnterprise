import { act, renderHook } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { settleList, useListPage } from './useListPage';

describe('useListPage', () => {
  it('orice schimbare a filtrului începe de la prima pagină, și la revenirea la un filtru folosit înainte', () => {
    const { result, rerender } = renderHook(({ filter }) => useListPage(filter), { initialProps: { filter: 'toate' } });
    act(() => result.current.setPage(3));
    expect(result.current.page).toBe(3);
    // Aceeași valoare a filtrului nu mișcă pagina.
    rerender({ filter: 'toate' });
    expect(result.current.page).toBe(3);

    rerender({ filter: 'validate' });
    expect(result.current.page).toBe(1);
    rerender({ filter: 'toate' });
    expect(result.current.page).toBe(1);
  });

  it('nu cere nicio clipă pagina veche pentru filtrul nou', () => {
    const seen: string[] = [];
    const { result, rerender } = renderHook(
      ({ filter }) => {
        const paging = useListPage(filter);
        seen.push(`${filter} ${paging.page}`);
        return paging;
      },
      { initialProps: { filter: 'toate' } },
    );
    act(() => result.current.setPage(3));
    rerender({ filter: 'validate' });
    expect(seen).not.toContain('validate 3');
  });
});

describe('settleList', () => {
  const fresh = { isFetching: false, isPlaceholderData: false };

  // Pagina cerută, totalul din răspuns și pagina la care se revine (nimic = rămâne pe ea).
  it.each([
    { page: 1, total: 0, back: undefined },
    { page: 1, total: 50, back: undefined },
    { page: 3, total: 101, back: undefined },
    { page: 3, total: 100, back: 2 },
    { page: 7, total: 60, back: 2 },
    { page: 7, total: 0, back: 1 },
  ])('pagina $page la un total de $total: revine la $back', ({ page, total, back }) => {
    const setPage = vi.fn();
    expect(settleList({ data: { total }, ...fresh }, { page, setPage }, 50)).toBe(total === 0);
    expect(setPage.mock.calls).toEqual(back === undefined ? [] : [[back]]);
  });

  it('un răspuns vechi, cu recitirea pe drum, nu mișcă pagina, iar textul de listă goală al filtrului rămâne', () => {
    const setPage = vi.fn();
    expect(settleList({ data: { total: 50 }, isFetching: true, isPlaceholderData: false }, { page: 2, setPage }, 50)).toBe(false);
    expect(settleList({ data: { total: 0 }, isFetching: true, isPlaceholderData: false }, { page: 1, setPage }, 50)).toBe(true);
    expect(setPage).not.toHaveBeenCalled();
  });

  it('fără răspunsul filtrului ales nu spune că lista e goală', () => {
    const setPage = vi.fn();
    expect(settleList({ data: undefined, isFetching: true, isPlaceholderData: false }, { page: 1, setPage }, 50)).toBe(false);
    expect(settleList({ data: { total: 0 }, isFetching: true, isPlaceholderData: true }, { page: 1, setPage }, 50)).toBe(false);
    expect(setPage).not.toHaveBeenCalled();
  });
});

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { usePreview } from './usePreview';

const setup = (load: (body: { qty: string }) => Promise<string>, qty: string | null) => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { readonly children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return renderHook((p: { qty: string | null }) => usePreview(['test'], p.qty === null ? null : { qty: p.qty }, load), {
    wrapper,
    initialProps: { qty },
  });
};

// Estimarile formularelor vin de la server, cu o singura cerere dupa pauza (R10, UI-12).
describe('usePreview', () => {
  it('păstrează valoarea de dinainte până vine cea nouă și nu cere pentru fiecare tastă', async () => {
    const load = vi.fn((body: { qty: string }) => Promise.resolve(`val ${body.qty}`));
    const view = setup(load, '1');
    await waitFor(() => expect(view.result.current).toBe('val 1'));
    view.rerender({ qty: '12' });
    view.rerender({ qty: '123' });
    expect(view.result.current).toBe('val 1');
    await waitFor(() => expect(view.result.current).toBe('val 123'));
    expect(load.mock.calls.map(([body]) => body.qty)).toEqual(['1', '123']);
  });

  it('nu estimează un formular incomplet și nu arată o valoare veche după eroare', async () => {
    const load = vi.fn((body: { qty: string }) => (body.qty === 'x' ? Promise.reject(new Error('400')) : Promise.resolve('ok')));
    const view = setup(load, null);
    expect(view.result.current).toBeUndefined();
    expect(load).not.toHaveBeenCalled();
    view.rerender({ qty: '1' });
    await waitFor(() => expect(view.result.current).toBe('ok'));
    view.rerender({ qty: 'x' });
    await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(view.result.current).toBeNull());
  });
});

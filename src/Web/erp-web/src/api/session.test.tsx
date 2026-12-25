import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { browser } from '../app/browser';
import { companyStore } from '../app/company';
import { trackWrite } from './pendingWrites';
import { useCurrentUser } from './session';

const get = vi.fn();

vi.mock('./client', () => ({ api: { GET: (path: string) => get(path) as unknown } }));

const me = (companyId: number) => ({ data: { companyId }, response: new Response(null, { status: 200 }) });
const storedCompany = () => localStorage.getItem('erp.companyId');

function renderUser() {
  const client = new QueryClient();
  const wrapper = ({ children }: { readonly children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, ...renderHook(useCurrentUser, { wrapper }) };
}

let reload: ReturnType<typeof vi.spyOn>;

beforeEach(() => {
  get.mockReset();
  reload = vi.spyOn(browser, 'reload').mockImplementation(() => undefined);
});

afterEach(() => {
  vi.restoreAllMocks();
  companyStore.set(undefined);
  localStorage.clear();
});

describe('firma hotărâtă de server în /me', () => {
  it('fără firmă aleasă, rămâne cea a serverului, fără reîncărcare', async () => {
    companyStore.set(undefined);
    get.mockResolvedValueOnce(me(2));
    const { result } = renderUser();
    await waitFor(() => expect(result.current.data?.companyId).toBe(2));
    expect(companyStore.get()).toBe(2);
    expect(storedCompany()).toBe('2');
    expect(reload).not.toHaveBeenCalled();
  });

  it('un răspuns pentru firma paginii nu acoperă firma tocmai aleasă pentru reîncărcare', async () => {
    companyStore.set(1);
    companyStore.rememberForReload(2);
    get.mockResolvedValueOnce(me(1));
    const { result } = renderUser();
    await waitFor(() => expect(result.current.data?.companyId).toBe(1));
    expect(storedCompany()).toBe('2');
  });

  it('fără rol pe nicio firmă, nu se reîncarcă la nesfârșit', async () => {
    companyStore.set(undefined);
    get.mockResolvedValueOnce(me(0));
    const { result } = renderUser();
    await waitFor(() => expect(result.current.data?.companyId).toBe(0));
    expect(reload).not.toHaveBeenCalled();
  });

  it('rolul pe firma paginii a fost retras: aplicația se reîncarcă fără ea, iar ecranul și cererile lui rămân pe firma veche', async () => {
    companyStore.set(1);
    get.mockResolvedValueOnce(me(1)).mockResolvedValueOnce(me(0));
    const { client, result } = renderUser();
    await waitFor(() => expect(result.current.data?.companyId).toBe(1));
    expect(reload).not.toHaveBeenCalled();

    act(() => void client.invalidateQueries({ queryKey: ['core', 'me'] }));
    await waitFor(() => expect(reload).toHaveBeenCalledOnce());
    expect(storedCompany()).toBeNull();
    expect(companyStore.get()).toBe(1);
    expect(result.current.data?.companyId).toBe(1);
    // Plecarea anulată de utilizator: citirea se încheie, cu datele dinainte pe ecran.
    await waitFor(() => expect(result.current.isFetching).toBe(false));
    expect(result.current.data?.companyId).toBe(1);
  });

  it('salvarea aflată pe drum se așteaptă înainte de reîncărcare', async () => {
    let answer: (response: Response) => void = () => undefined;
    void trackWrite(new Request('https://erp/api/x', { method: 'PUT' }), new Promise((resolve) => (answer = resolve)));
    companyStore.set(1);
    get.mockResolvedValueOnce(me(0));
    renderUser();
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(reload).not.toHaveBeenCalled();
    answer(new Response(null, { status: 200 }));
    await waitFor(() => expect(reload).toHaveBeenCalledOnce());
  });
});

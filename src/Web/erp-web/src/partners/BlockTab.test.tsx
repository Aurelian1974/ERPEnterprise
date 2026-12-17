import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { PartnerBlockTab } from './BlockTab';

const get = vi.hoisted(() => vi.fn());

vi.mock('../api/client', () => ({ api: { GET: get } }));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

let limit: string | null = null;

function show(props: { credit: boolean; onOpenSales?: () => void }) {
  return render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <PartnerBlockTab partnerId={7} active canManage credit={props.credit} onOpenSales={props.onOpenSales} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}

describe('„Blocare și credit”: limita din condițiile clientului, doar de citit', () => {
  beforeEach(() => {
    get.mockReset();
    get.mockImplementation((path: string) =>
      Promise.resolve({
        response: new Response(null, { status: 200 }),
        data: path.includes('/block') ? { blockedFor: 0, reason: null, blockRowVersion: null } : { creditLimitAmount: limit, effectiveCreditCheckMode: 2 },
      }),
    );
  });

  it('arată limita și ce se întâmplă la depășire și trimite la fila Vânzări', async () => {
    limit = '7500';
    const onOpenSales = vi.fn();
    show({ credit: true, onOpenSales });
    expect(await screen.findByText('7.500,00')).toBeTruthy();
    expect(screen.getByText('Blocare', { selector: 'dd' })).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Modifică în fila Vânzări' }));
    expect(onOpenSales).toHaveBeenCalledOnce();
  });

  it('clientul fără limită apare ca atare', async () => {
    limit = null;
    show({ credit: true, onOpenSales: vi.fn() });
    expect(await screen.findByText('fără limită')).toBeTruthy();
  });

  it('fără dreptul de a vedea condițiile spune unde se stabilește limita și nu o cere de la server', async () => {
    show({ credit: true });
    expect(await screen.findByText(/nu aveți dreptul să le vedeți/)).toBeTruthy();
    expect(get.mock.calls.map((c) => c[0] as string)).toEqual(['/api/core/partners/{id}/block']);
  });

  it('fără modulul Vânzări sau la un furnizor secțiunea nu apare', async () => {
    show({ credit: false });
    expect(await screen.findByText('Neblocat')).toBeTruthy();
    expect(screen.queryByText('Limita de credit')).toBeNull();
  });
});

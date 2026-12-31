import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { SupplierTermsPanel } from './SupplierTermsPanel';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

vi.mock('../inventory/LotPickers', () => ({
  VariantPicker: ({ value, onChange, disabled, kind }: PickerProps) => (
    <button type="button" data-kind={kind} disabled={disabled} onClick={() => onChange(value === undefined ? { id: 9, label: 'NOU', itemId: 90 } : undefined)}>
      articol {value?.label ?? 'neales'}
    </button>
  ),
}));
interface PickerProps {
  readonly value: { id: number; label: string } | undefined;
  readonly onChange: (v: { id: number; label: string; itemId?: number } | undefined) => void;
  readonly disabled?: boolean;
  readonly kind?: string;
}

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const terms = {
  partnerId: 5,
  partnerName: 'COS 2000',
  currencyCode: 'EUR',
  paymentTermDays: 30,
  paymentMethodId: null,
  leadTimeDays: 7,
  minOrderAmount: null,
  incoterm: null,
  incotermPlace: null,
  transportModeCode: null,
  transactionNatureCode: null,
  defaultWarehouseId: null,
  buyerUserId: 4,
  defaultOrderTransactionTypeId: 11,
  defaultReceiptTransactionTypeId: null,
  defaultInvoiceTransactionTypeId: null,
  orderChannel: 1,
  orderEmail: null,
  requiresOrder: null,
  receiptTolerancePct: null,
  receiptMinShelfLifePct: null,
  isBlocked: false,
  blockReason: null,
  isCritical: false,
  rating: null,
  notes: null,
  rowVersion: 'AAAA',
  confirmationRequired: null,
  autoEmailSupplier: true,
  partnerEmail: 'oferte@cos.ro',
  defaultItemVariantId: 8 as number | null,
  defaultItemLabel: 'SRV · Servicii' as string | null,
};

const lookups: Record<string, unknown> = {
  '/api/purchasing/supplier-terms/{partnerId}': terms,
  '/api/core/currencies': [
    { code: 'RON', name: 'Leu românesc', isActive: true },
    { code: 'EUR', name: 'Euro', isActive: true },
  ],
  '/api/core/payment-methods': { methods: [{ id: 2, code: 'OP', name: 'Ordin de plată', isActive: true }], meansCodes: [] },
  '/api/inventory/warehouses': { warehouses: [] },
  '/api/core/trade-nomenclatures': { deliveryTerms: [], transactionNatures: [], transportModes: [] },
};

function renderPanel(permissions: string[]) {
  const user = { permissions, modules: ['Purchasing'] } as unknown as CurrentUser;
  const router = createMemoryRouter([{ path: '/', element: <SupplierTermsPanel partnerId={5} user={user} /> }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

describe('fișa partenerului › Achiziții', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    get.mockImplementation((path: string) => Promise.resolve(ok(lookups[path] ?? [])));
    put.mockResolvedValue(ok({ id: 5, rowVersion: 'AAAB' }));
  });

  it('arată moneda și termenul de plată ale furnizorului și le salvează, păstrând câmpurile fără listă', async () => {
    renderPanel(['Purch.SupplierTerms.View', 'Purch.SupplierTerms.Manage']);
    const currency = await screen.findByLabelText('Moneda implicită');
    await waitFor(() => expect(currency).toHaveValue('EUR'));
    const term = screen.getByLabelText(/Termen de plată \(zile\)/);
    expect(term).toHaveValue('30');

    await userEvent.selectOptions(currency, 'RON');
    await userEvent.clear(term);
    await userEvent.type(term, '45');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));

    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      params: { path: { partnerId: 5 } },
      body: { currencyCode: 'RON', paymentTermDays: 45, leadTimeDays: 7, buyerUserId: 4, defaultOrderTransactionTypeId: 11, rowVersion: 'AAAA' },
    });
  });

  it('articolul implicit al facturilor se arată, se schimbă și se poate goli', async () => {
    renderPanel(['Purch.SupplierTerms.View', 'Purch.SupplierTerms.Manage']);
    // Lista dă numai articole care nu țin stoc: pe altele serverul le refuză.
    expect(await screen.findByText('articol SRV · Servicii')).toHaveAttribute('data-kind', 'expense');
    await userEvent.click(screen.getByText('articol SRV · Servicii'));
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({ body: { defaultItemVariantId: null } });
    await userEvent.click(await screen.findByText('articol neales'));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Salvează' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(2));
    expect(put.mock.calls[1]?.[1]).toMatchObject({ body: { defaultItemVariantId: 9 } });
  });

  it('un termen invalid nu se salvează, iar fără drept de modificare câmpurile sunt doar de citit', async () => {
    renderPanel(['Purch.SupplierTerms.View', 'Purch.SupplierTerms.Manage']);
    const term = await screen.findByLabelText(/Termen de plată \(zile\)/);
    await userEvent.clear(term);
    await userEvent.type(term, '3,5');
    expect(screen.getByText('Numărul de zile este un întreg între 0 și 9999.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  });

  it('fără dreptul de modificare nu oferă salvarea', async () => {
    renderPanel(['Purch.SupplierTerms.View']);
    expect(await screen.findByLabelText(/Termen de plată \(zile\)/)).toBeDisabled();
    expect(screen.getByText('articol SRV · Servicii')).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Salvează' })).toBeNull();
  });
});

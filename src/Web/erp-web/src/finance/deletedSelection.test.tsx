import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactElement } from 'react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { CompensationsPage } from './CompensationsPage';
import { PaymentOrdersPage } from './PaymentOrdersPage';
import { PaymentProposalsPage } from './PaymentProposalsPage';

// Documentul ales explicit și apoi șters nu rămâne ales: fișa trece pe primul rând, iar detaliul celui șters nu mai e cerut (R202).
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));

type Init = { readonly params?: { readonly path?: { readonly id?: number } } } | undefined;
const ok = <T,>(value: T) => ({ data: value, response: new Response(null, { status: 200 }) });
/** Răspunsurile GET, pe cale; detaliul primește identificatorul cerut. */
const answers = new Map<string, (id: number) => unknown>();
const asked: string[] = [];
const state = { deleted: false, deletedFirst: false };
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: Init) => {
      const id = init?.params?.path?.id ?? 0;
      asked.push(`${path}#${String(id)}`);
      return Promise.resolve(ok(answers.get(path)?.(id) ?? []));
    },
    POST: () => {
      state.deleted = true;
      return Promise.resolve(ok({}));
    },
  },
}));

function show(ui: ReactElement, permissions: string[]) {
  const user = { permissions, modules: [], companies: [] };
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: ui }] }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const heading = (name: RegExp) => screen.findByRole('heading', { level: 2, name });
/** Șterge documentul al doilea, ales explicit, și verifică fișa primului, fără nicio cerere nouă pentru cel șters. */
async function deleteSecond(row: string, first: RegExp, second: RegExp, button: string, detailPath: string) {
  await heading(first);
  fireEvent.click(screen.getByText(row));
  await heading(second);
  asked.length = 0;
  fireEvent.click(screen.getByRole('button', { name: button }));
  await heading(first);
  await waitFor(() => expect(screen.queryByText(row)).toBeNull());
  expect(asked).not.toContain(`${detailPath}#2`);

  // La fel pentru documentul deschis implicit (primul rând), rămas singur: nici el nu mai e cerut după ștergere.
  state.deletedFirst = true;
  asked.length = 0;
  fireEvent.click(screen.getByRole('button', { name: button }));
  await waitFor(() => expect(screen.queryByRole('heading', { level: 2, name: first })).toBeNull());
  expect(asked).not.toContain(`${detailPath}#1`);
}

describe('documentul șters nu rămâne ales', () => {
  beforeEach(() => {
    answers.clear();
    asked.length = 0;
    state.deleted = false;
    state.deletedFirst = false;
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });
  afterEach(() => {
    unsavedChanges.clear();
    vi.restoreAllMocks();
  });

  it('Compensări: ciorna ștearsă lasă fișa pe primul PV', async () => {
    // Starea PV-ului: 1 ciornă.
    const pv = (id: number) => ({
      id,
      number: `CMP-${String(id)}`,
      status: 1,
      kind: 1,
      documentDate: '2026-12-01',
      currencyCode: 'RON',
      totalAmount: '100.00',
    });
    answers.set('/api/finance/compensations', () =>
      [pv(1), pv(2)].filter((c) => !(state.deleted && c.id === 2) && !state.deletedFirst).map((c) => ({ ...c, partners: 'Alfa SRL' })),
    );
    answers.set('/api/finance/compensations/{id}', (id) => ({
      ...pv(id),
      createdAt: '2026-12-01T10:00:00Z',
      createdByName: 'Ana',
      rowVersion: 'AA',
      lines: [],
    }));
    show(<CompensationsPage />, ['Fin.Compensation.Create']);
    await deleteSecond('CMP-2 · Bilaterală', /CMP-1/, /CMP-2/, 'Șterge', '/api/finance/compensations/{id}');
  });

  it('Ordine de plată: ciorna ștearsă lasă fișa pe primul ordin', async () => {
    // Starea ordinului: 1 ciornă.
    const order = (id: number) => ({
      id,
      number: `OP-${String(id)}`,
      status: 1,
      beneficiaryName: 'Furnizor SRL',
      documentDate: '2026-12-01',
      requestedExecutionDate: '2026-12-01',
      amount: '100.00',
      currencyCode: 'RON',
      purpose: 1,
      accountCode: 'BT-RON',
      isUrgent: false,
      lines: [],
      rowVersion: 'AA',
    });
    answers.set('/api/finance/bank-accounts', () => [{ id: 1, code: 'BT-RON', name: 'Banca Transilvania', kind: 1 }]);
    answers.set('/api/finance/payment-orders', () => [order(1), order(2)].filter((o) => !(state.deleted && o.id === 2) && !state.deletedFirst));
    answers.set('/api/finance/payment-orders/{id}', order);
    show(<PaymentOrdersPage />, ['Fin.PaymentOrder.Create']);
    await deleteSecond('OP-2', /OP-1/, /OP-2/, 'Șterge ciorna', '/api/finance/payment-orders/{id}');
  });

  it('Propuneri de plată: ciorna ștearsă lasă fișa pe prima propunere', async () => {
    // Starea propunerii: 1 ciornă.
    const proposal = (id: number) => ({
      id,
      number: `PP-${String(id)}`,
      name: null,
      proposalDate: '2026-12-01',
      plannedPaymentDate: '2026-12-05',
      dueDateUntil: '2026-12-05',
      totalAmountRon: '100.00',
      status: 1,
      requiredApprovalLevel: 1,
      currentApprovalLevel: 0,
      createdByName: 'Ana',
      defaultTreasuryAccountId: 1,
      defaultTreasuryAccountCode: 'BT-RON',
      returnReason: null,
      lineCount: 0,
      partnerCount: 0,
      lines: [],
      approvals: [],
      rowVersion: 'AA',
    });
    answers.set('/api/finance/payment-proposals', () => [proposal(1), proposal(2)].filter((p) => !(state.deleted && p.id === 2) && !state.deletedFirst));
    answers.set('/api/finance/payment-proposals/{id}', proposal);
    show(<PaymentProposalsPage />, ['Fin.PaymentProposal.View', 'Fin.PaymentProposal.Create']);
    await deleteSecond('PP-2', /PP-1/, /PP-2/, 'Șterge', '/api/finance/payment-proposals/{id}');
  });
});

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { PaymentApprovalsPage, PaymentProposalsPage } from './PaymentProposalsPage';
import type { ProposalDetail, ProposalLine } from './paymentProposalApi';

// Toast-ul Syncfusion manipuleaza DOM-ul direct (animatii); in jsdom nu se monteaza.
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
    PUT: vi.fn(),
  },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
const line = (id: number, partnerId: number, doc: string, amount: string, status = 1): ProposalLine => ({
  id,
  lineNumber: id,
  openItemId: 100 + id,
  documentNo: doc,
  partnerId,
  partnerName: `Furnizor ${String(partnerId)}`,
  dueDate: '2026-11-19',
  currencyCode: 'RON',
  openAmount: amount,
  proposedAmount: amount,
  proposedAmountRon: amount,
  treasuryAccountId: 1,
  treasuryAccountCode: 'BCR-RON',
  treasuryCurrencyCode: 'RON',
  priority: 3,
  warnings: [],
  lineStatus: status,
  rejectReason: null,
  paymentOrderId: null,
  paymentOrderNumber: null,
});
const proposal = (status: number, over: Partial<ProposalDetail> = {}): ProposalDetail => ({
  id: 47,
  number: 'PP 0047',
  name: 'Plăți 19–20.11',
  proposalDate: '2026-11-13',
  plannedPaymentDate: '2026-11-19',
  dueDateUntil: '2026-11-20',
  defaultTreasuryAccountId: 1,
  defaultTreasuryAccountCode: 'BCR-RON',
  totalAmountRon: '186430.00',
  maxLineRon: '22600.00',
  requiredApprovalLevel: 2,
  currentApprovalLevel: 1,
  submissionNo: 1,
  status: status,
  lastApproverId: null,
  returnReason: null,
  submittedAt: null,
  approvedAt: null,
  generatedAt: null,
  createdBy: 9,
  createdByName: 'Ana Ionescu',
  lines: [line(1, 1, 'FF FA 3409', '18450.00'), line(2, 1, 'FF FA 3415', '22600.00'), line(3, 2, 'FF EXH 0412', '8500.00')],
  approvals: [],
  rowVersion: 'AAAA',
  ...over,
});
const item = (status: number) => ({
  id: 47,
  number: 'PP 0047',
  name: 'Plăți 19–20.11',
  proposalDate: '2026-11-13',
  plannedPaymentDate: '2026-11-19',
  totalAmountRon: '186430.00',
  status,
  requiredApprovalLevel: 2,
  currentApprovalLevel: 1,
  createdByName: 'Ana Ionescu',
  lineCount: 3,
  partnerCount: 2,
});

function renderPage(permissions: string[], status: number, pending = false) {
  const user = { permissions } as unknown as CurrentUser;
  const router = createMemoryRouter([
    {
      path: '/',
      Component: () => <Outlet context={user} />,
      children: [{ index: true, element: pending ? <PaymentApprovalsPage /> : <PaymentProposalsPage /> }],
    },
  ]);
  get.mockImplementation((path: string) =>
    Promise.resolve(
      path === '/api/finance/payment-proposals'
        ? ok([item(status)])
        : path === '/api/finance/payment-proposals/{id}'
          ? ok(proposal(status))
          : ok({ accounts: [{ id: 1, code: 'BCR-RON', currencyCode: 'RON', isActive: true }], lookups: {} }),
    ),
  );
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}

describe('propuneri de plată', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    post.mockResolvedValue(ok({ id: 47, rowVersion: 'BBBB' }));
  });

  it('o ciornă arată liniile grupate pe furnizor și se trimite la aprobare', async () => {
    renderPage(['Fin.PaymentProposal.View', 'Fin.PaymentProposal.Create'], 1);
    expect(await screen.findByText('FF FA 3409')).toBeInTheDocument();
    expect(screen.getByText('Furnizor 1')).toBeInTheDocument();
    expect(screen.getByText('Furnizor 2')).toBeInTheDocument();
    // UI-18: trimiterea duce numai versiunea salvată; cu o bifă mutată și nesalvată cere întâi salvarea.
    const submit = screen.getByRole('button', { name: 'Trimite la aprobare' });
    const firstLine = screen.getAllByRole('checkbox', { name: 'Inclusă' }).at(0) as HTMLElement;
    await userEvent.click(firstLine);
    expect(submit).toBeDisabled();
    await userEvent.click(firstLine);
    expect(submit).toBeEnabled();
    await userEvent.click(submit);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post.mock.calls[0]?.[0]).toBe('/api/finance/payment-proposals/{id}/submit');
    expect(post.mock.calls[0]?.[1]).toMatchObject({ body: { id: 47, rowVersion: 'AAAA' } });
  });

  it('aprobatorul debifează o linie: aprobarea cere comentariu și trimite linia respinsă', async () => {
    renderPage(['Fin.PaymentProposal.View', 'Fin.PaymentProposal.Approve'], 2, true);
    await screen.findByText('FF FA 3409');
    const approve = screen.getByRole('button', { name: 'Aprobă' });
    expect(approve).toBeEnabled();
    // UI-18: bifa mutată și comentariul sunt modificări nesalvate până la decizia reușită.
    expect(unsavedChanges.any()).toBe(false);
    await userEvent.click(screen.getAllByRole('checkbox', { name: 'Inclusă' }).at(2) as HTMLElement);
    expect(unsavedChanges.any()).toBe(true);
    expect(approve).toBeDisabled();
    await userEvent.type(screen.getByLabelText(/Comentariu/), 'Furnizorul e blocat');
    await userEvent.click(approve);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(unsavedChanges.any()).toBe(false));
    expect(post.mock.calls[0]?.[1]).toMatchObject({ body: { id: 47, decision: 1, comment: 'Furnizorul e blocat', rejectedLineIds: [3] } });
  });

  it('respingerea și returnarea cer comentariu', async () => {
    renderPage(['Fin.PaymentProposal.View', 'Fin.PaymentProposal.Approve'], 2);
    await screen.findByText('FF FA 3409');
    expect(screen.getByRole('button', { name: 'Respinge' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Returnează la ciornă' })).toBeDisabled();
  });

  it('fără drepturile de creare și aprobare nu oferă acțiuni', async () => {
    renderPage(['Fin.PaymentProposal.View'], 1);
    await screen.findByText('FF FA 3409');
    expect(screen.queryByRole('button', { name: 'Trimite la aprobare' })).toBeNull();
    expect(screen.queryByRole('button', { name: '+ Propunere nouă' })).toBeNull();
  });
});

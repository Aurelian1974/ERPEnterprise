import { fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { showScreen, writes } from '../testing/formHarness';
import { AllocationPage } from './AllocationPage';
import { CashKind, CashStatus } from './cashApi';
import { CashDocumentPage } from './CashDocumentPage';
import { CommercialPapersPage } from './CommercialPapersPage';
import { PaymentOrdersPage } from './PaymentOrdersPage';

// Avertizările unei plăți pe o factură indicată (F3 3.8, 4.2): orice ecran care o stinge le poate confirma, cu aceleași întrebări.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const openItem = (openItemId: number, documentNo: string, openAmount: string) => ({
  openItemId,
  role: 1,
  kind: 1,
  documentNo,
  supplierDocNo: null,
  documentDate: '2026-12-01',
  dueDate: '2026-12-20',
  nextDueDate: '2026-12-20',
  currencyCode: 'RON',
  amount: openAmount,
  openAmount,
  isDisputed: false,
  rowVersion: 'A',
});

const line = {
  id: 1,
  lineNumber: 1,
  operationTypeId: 4,
  operationTypeCode: 'ALT',
  operationTypeName: 'Plată',
  direction: 1,
  amount: '100.00',
  amountRon: '100.00',
};
const order = {
  id: 1,
  number: 'OP-1',
  status: 1,
  documentDate: '2026-12-10',
  requestedExecutionDate: '2026-12-10',
  beneficiaryName: 'Furnizor 1',
  amount: '100.00',
  currencyCode: 'RON',
  purpose: 1,
  partnerId: 5,
  isUrgent: false,
  lines: [line],
  rowVersion: 'A',
};
const paper = {
  id: 1,
  partnerName: 'Client 1',
  direction: 1,
  kind: 1,
  series: 'A',
  number: '100',
  amount: '100.00',
  currencyCode: 'RON',
  issueDate: '2026-12-01',
  maturityDate: '2026-12-30',
  status: 1,
  events: [],
  invoices: [],
  rowVersion: 'A',
};

type Writes = Readonly<Record<string, unknown>>;
type Screen = { readonly path: string; readonly start: (writes: Writes) => Promise<void> };
const screens = {
  'ordinul de plată': {
    path: '/api/finance/payment-orders/{id}/validate',
    start: async (answers) => {
      showScreen(<PaymentOrdersPage />, {
        reads: {
          '/api/finance/bank-accounts': [{ id: 1, code: 'BCR', name: 'BCR', kind: 1, currencyCode: 'RON', isActive: true }],
          '/api/finance/payment-orders': [order],
          '/api/finance/payment-orders/{id}': order,
        },
        permissions: ['Fin.PaymentOrder.Validate'],
        writes: answers,
      });
      await screen.findByRole('button', { name: t('order.validate') });
      press(t('order.validate'));
    },
  },
  'documentul de casă': {
    path: '/api/finance/cash-documents/{id}/validate',
    start: async (answers) => {
      showScreen(<CashDocumentPage />, {
        reads: {
          '/api/finance/cash-desk': {
            day: { treasuryAccountId: 2, day: '2026-12-27', code: 'CASA', currencyCode: 'RON' },
            lookups: { accounts: [], operationTypes: [], counterAccounts: [], employees: [], dimensions: [] },
            documents: [],
          },
          '/api/finance/cash-documents/{id}': {
            id: 1,
            treasuryAccountId: 2,
            kind: CashKind.CashIn,
            number: null,
            documentDate: '2026-12-27',
            status: CashStatus.Draft,
            currencyCode: 'RON',
            totalAmount: '100.00',
            description: null,
            lines: [line],
            rowVersion: 'V1',
          },
        },
        at: '/?id=1',
        permissions: ['Fin.Cash.Create', 'Fin.Cash.Validate'],
        writes: answers,
      });
      fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${t('cash.validate')}`) }));
    },
  },
  alocarea: {
    path: '/api/finance/allocations',
    start: async (answers) => {
      showScreen(<AllocationPage />, {
        reads: {
          '/api/core/partners/{id}': { id: 7, name: 'Client' },
          '/api/finance/partners/{partnerId}/open-items': [openItem(1, 'FF-1', '100.00'), openItem(2, 'INC-1', '-100.00')],
        },
        at: '/?partener=7',
        permissions: ['Fin.Allocation.Manage'],
        writes: answers,
      });
      fireEvent.click(await screen.findByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) }));
      fireEvent.click(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'INC-1' }) }));
      press(t('settle.alloc.allocate'));
    },
  },
  'girul unui efect': {
    path: '/api/finance/commercial-papers/{id}/status',
    start: async (answers) => {
      showScreen(<CommercialPapersPage />, {
        reads: { '/api/finance/commercial-papers': { totals: undefined, items: [paper] }, '/api/finance/commercial-papers/{id}': paper },
        permissions: ['Fin.CommercialPaper.Manage'],
        writes: answers,
      });
      fireEvent.click(await screen.findByRole('button', { name: t('paper.endorse') }));
      fireEvent.change(screen.getByLabelText(t('paper.endorseTo')), { target: { value: '7' } });
      press(t('paper.confirmEndorse'));
    },
  },
} satisfies Record<string, Screen>;

interface Confirmations {
  readonly confirmWarnings: boolean;
  readonly confirmAnafInactive?: boolean;
}
const sent = () => writes.map((w) => w.body as Confirmations);
const accepted = { id: 1, rowVersion: 'NOU', cashDocumentId: 1, number: 'D-1', dayClosingBalance: '0.00' };

const cases = Object.entries(screens).flatMap(([name, { path, start }]) =>
  ['FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED', 'FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED'].map((code) => ({ name, code, path, start })),
);

describe('avertizările facturii plătite', () => {
  it.each(cases)('$name: $code se confirmă și scrierea se retrimite', async ({ code, path, start }) => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    const answer = () => {
      if (sent().at(-1)?.confirmWarnings !== true) throw new ApiError(409, { detail: 'De confirmat.', code });
      return accepted;
    };
    await start({ [path]: answer });
    await waitFor(() => expect(sent().map((c) => c.confirmWarnings)).toEqual([false, true]));
    expect(writes.map((w) => w.call)).toEqual([`POST ${path}`, `POST ${path}`]);
    expect(confirm.mock.calls).toEqual([[`De confirmat.\n\n${t('cash.confirmWarning')}`]]);
    expect(screen.queryByText('De confirmat.')).toBeNull();
  });

  it('ordinul de plată: furnizorul inactiv la ANAF și factura se confirmă pe rând, fiecare cu întrebarea ei', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    const { path, start } = screens['ordinul de plată'];
    const answer = () => {
      const last = sent().at(-1);
      if (last?.confirmAnafInactive !== true) throw new ApiError(409, { detail: 'Inactiv.', code: 'FIN_PAYMENT_ORDER_ANAF_INACTIVE_UNCONFIRMED' });
      if (!last.confirmWarnings) throw new ApiError(409, { detail: 'În litigiu.', code: 'FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED' });
      return accepted;
    };
    await start({ [path]: answer });
    await waitFor(() =>
      expect(sent().map((c) => [c.confirmAnafInactive, c.confirmWarnings])).toEqual([
        [false, false],
        [true, false],
        [true, true],
      ]),
    );
    expect(confirm.mock.calls).toEqual([[`Inactiv.\n\n${t('order.confirmAnaf')}`], [`În litigiu.\n\n${t('cash.confirmWarning')}`]]);
  });

  it('documentul de casă: limita de numerar se confirmă; neconfirmată, mesajul rămâne și nimic nu se retrimite', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    const { path, start } = screens['documentul de casă'];
    const answer = () => {
      if (sent().at(-1)?.confirmWarnings !== true) throw new ApiError(409, { detail: 'Peste limită.', code: 'FIN_CASH_LIMIT_WARNING_UNCONFIRMED' });
      return accepted;
    };
    await start({ [path]: answer });
    expect(await screen.findByText('Peste limită.')).toBeInTheDocument();
    expect(sent().map((c) => c.confirmWarnings)).toEqual([false]);
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${t('cash.validate')}`) }));
    await waitFor(() => expect(sent().map((c) => c.confirmWarnings)).toEqual([false, false, true]));
    expect(confirm).toHaveBeenCalledTimes(2);
  });
});

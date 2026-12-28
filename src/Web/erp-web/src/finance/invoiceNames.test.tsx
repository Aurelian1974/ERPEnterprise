import { screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { BankReconcilePage } from './BankReconcilePage';
import { CashKind, CashStatus } from './cashApi';
import { CashDocumentPage } from './CashDocumentPage';
import { PaymentOrdersPage } from './PaymentOrdersPage';

// Documentul care și-a stins factura (R251): lista de alegere are numai facturile deschise, iar câmpul arată numărul venit cu linia, nu „OI:9”.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null, VariantPicker: () => null }));

afterEach(() => unsavedChanges.clear());

const settled = { settlementRef: 'OI:9', invoiceText: 'TR 77' };
const line = { id: 1, lineNumber: 1, operationTypeId: 4, operationTypeCode: 'INC', operationTypeName: 'Încasare', amount: '100.00', ...settled };
const items = { '/api/finance/partners/{partnerId}/open-items': [] };
const bank = { '/api/finance/bank-accounts': [{ id: 1, code: 'BCR', name: 'BCR', kind: 1, currencyCode: 'RON', isActive: true }] };

const screens = {
  'documentul de casă': () => {
    showScreen(<CashDocumentPage />, {
      permissions: ['Fin.Cash.Create'],
      at: '/?id=1',
      reads: {
        ...items,
        '/api/finance/cash-desk': {
          day: { treasuryAccountId: 2, day: '2026-12-27', code: 'CASA', currencyCode: 'RON' },
          lookups: {
            accounts: [],
            operationTypes: [{ id: 4, code: 'INC', name: 'Încasare', direction: 1, requiresPartner: true, settlementKind: 1 }],
            counterAccounts: [],
            employees: [],
            dimensions: [],
          },
          documents: [],
        },
        '/api/finance/cash-documents/{id}': {
          id: 1,
          treasuryAccountId: 2,
          kind: CashKind.Receipt,
          number: 'CH-1',
          documentDate: '2026-12-27',
          status: CashStatus.Draft,
          partnerId: 5,
          partnerName: 'Client 1',
          currencyCode: 'RON',
          totalAmount: '100.00',
          description: null,
          lines: [{ ...line, direction: 1, amountRon: '100.00' }],
          rowVersion: 'V1',
        },
      },
    });
    return Promise.resolve(t('cash.line.settlement'));
  },
  'ordinul de plată': async () => {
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
    showScreen(<PaymentOrdersPage />, {
      reads: { ...items, ...bank, '/api/finance/payment-orders': [order], '/api/finance/payment-orders/{id}': order },
      permissions: ['Fin.PaymentOrder.Create'],
    });
    (await screen.findByRole('button', { name: t('order.edit') })).click();
    return t('order.col.invoice');
  },
  'linia de extras': () => {
    const shown = {
      id: 1,
      lineNumber: 1,
      bookingDate: '2026-12-10',
      amount: '100.00',
      currencyCode: 'RON',
      bankReference: 'BR-1',
      matchStatus: 3,
      suggestionCount: 0,
      rowVersion: 'A',
      partnerId: 5,
      partnerName: 'Client 1',
      suggestions: [],
      parts: [{ operationTypeId: 4, amount: '100.00', note: '', ...settled }],
    };
    showScreen(<BankReconcilePage />, {
      reads: {
        ...items,
        ...bank,
        '/api/finance/bank-reconciliation/{accountId}': {
          treasuryAccountId: 1,
          accountCode: 'BCR',
          currencyCode: 'RON',
          statementBalance: '0.00',
          unconfirmedAmount: '0.00',
          bookBalance: '0.00',
          openLineCount: 1,
          lines: [shown],
          unconfirmedOrders: [],
          operationTypes: [{ id: 4, code: 'INC', name: 'Încasare', direction: 1, requiresPartner: true, requiresCounterAccount: false }],
          accounts: [],
        },
        '/api/finance/bank-statement-lines/{id}': shown,
      },
      permissions: ['Fin.BankStatement.Reconcile'],
    });
    return Promise.resolve(t('order.col.invoice'));
  },
} satisfies Record<string, () => Promise<string>>;

describe.each(Object.entries(screens))('factura stinsă, în %s', (_name, open) => {
  it('se vede cu numărul ei, iar referința rămâne cea salvată', async () => {
    const label = await open();
    const field = await screen.findByRole('combobox', { name: label });
    await waitFor(() => expect(field).toHaveDisplayValue('TR 77'));
    expect(field).toHaveValue('OI:9');
  });
});

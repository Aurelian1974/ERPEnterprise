import { fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { explainAmbiguousNumbers } from '../components/ambiguousFields';
import { unsavedChanges } from '../components/UnsavedChanges';
import { ambiguousNumberMessage } from '../format/typedNumber';
import { t } from '../i18n';
import { expectDirty, noQuestion, showScreen, writes } from '../testing/formHarness';
import { CashKind, CashStatus } from './cashApi';
import { CashDocumentPage } from './CashDocumentPage';

// Documentul de casă (02.02, F1 3.3) cu câmpurile lui adevărate: numai ele poartă marcajul numeric după care se caută „1.500” (R239).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

const line = {
  id: 1,
  lineNumber: 1,
  operationTypeId: 5,
  operationTypeCode: 'ALT',
  operationTypeName: 'Alte încasări',
  direction: 1,
  amount: '100.00',
  amountRon: '100.00',
};

const open = async (kind: number, label: string) => {
  showScreen(<CashDocumentPage />, {
    permissions: ['Fin.Cash.Create'],
    at: '/?id=1',
    reads: {
      '/api/finance/cash-desk': {
        day: { treasuryAccountId: 2, day: '2026-12-27', code: 'CASA', currencyCode: 'RON' },
        lookups: { accounts: [], operationTypes: [], counterAccounts: [], employees: [], dimensions: [] },
        documents: [],
      },
      '/api/finance/cash-documents/{id}': {
        id: 1,
        treasuryAccountId: 2,
        kind,
        number: null,
        documentDate: '2026-12-27',
        status: CashStatus.Draft,
        currencyCode: 'RON',
        totalAmount: '100.00',
        description: null,
        lines: kind === CashKind.OpeningBalance ? [] : [line],
        rowVersion: 'V1',
      },
    },
  });
  return screen.findByRole('textbox', { name: label });
};

describe('documentul de casă', () => {
  it.each([
    ['soldul inițial', CashKind.OpeningBalance, `${t('cash.field.openingAmount')} *`],
    ['suma unei linii', CashKind.CashIn, t('cash.line.amount')],
  ])('ciorna se șterge cu tot cu %s scris în două feluri posibile, dar nu se salvează așa', async (_, kind, label) => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const amount = await open(kind, label);
    // Marcajul după care ieșirea din câmp explică scrierea ambiguă.
    expect(amount).toHaveAttribute('inputmode', 'decimal');
    fireEvent.input(amount, { target: { value: '1.500' } });
    await expectDirty();

    fireEvent.click(screen.getByRole('button', { name: t('cash.saveDraft') }));
    await waitFor(() => expect(amount).toHaveAttribute('aria-invalid', 'true'));
    expect(writes).toEqual([]);

    fireEvent.click(screen.getByRole('button', { name: t('cash.delete') }));
    await waitFor(() => expect(writes).toEqual([{ call: 'POST /api/finance/cash-documents/{id}/delete', body: { rowVersion: 'V1' } }]));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('ștergerea la care se renunță lasă ciorna pe ecran și explică numărul scris în două feluri posibile', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false);
    const amount = await open(CashKind.CashIn, t('cash.line.amount'));
    const explained = vi.fn();
    const stop = explainAmbiguousNumbers(explained);
    fireEvent.input(amount, { target: { value: '1.500' } });
    const remove = screen.getByRole('button', { name: t('cash.delete') });
    fireEvent.pointerDown(remove);
    fireEvent.focusOut(amount, { relatedTarget: remove });
    fireEvent.pointerUp(remove);
    fireEvent.click(remove);
    await waitFor(() => expect(explained).toHaveBeenCalledExactlyOnceWith(ambiguousNumberMessage('1.500'), 'error'));
    stop();
    expect(writes).toEqual([]);
    expect(amount).toHaveValue('1.500');
  });
});

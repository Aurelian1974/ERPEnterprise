import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AdvancesPage } from './AdvancesPage';
import { AllocationPage } from './AllocationPage';
import { BalanceConfirmationsPage } from './BalanceConfirmationsPage';
import { BankReconcilePage } from './BankReconcilePage';
import { CommercialPapersPage } from './CommercialPapersPage';
import { CompensationsPage } from './CompensationsPage';
import { DueSchedulePage } from './DueSchedulePage';
import { JournalEntriesPage } from './JournalEntriesPage';
import { ManualEntryPage } from './ManualEntryPage';
import { AllocationTable, PartnerFinancePage } from './PartnerFinancePage';
import { PaymentOrdersPage } from './PaymentOrdersPage';
import { PaymentProposalsPage } from './PaymentProposalsPage';
import { PenaltiesPage } from './PenaltiesPage';
import { PostingQueuePage } from './PostingQueuePage';
import { RecurringEntriesPage } from './RecurringEntriesPage';
import type { PartnerAllocation } from './settlementApi';

// Documentele din Finanțe nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null, VariantPicker: () => null }));
vi.mock('./AltEffectPanel', () => ({ AltEffectPanel: () => null }));
vi.mock('./InvoicePicker', async (original) => ({ ...(await original<object>()), InvoicePicker: () => null, InvoiceSelect: () => null }));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};

/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};

const journals = [{ id: 5, code: 'DV', name: 'Diverse' }];
const accounts = [
  { id: 11, code: '6022', name: 'Combustibil', isPostable: true, isActive: true, level: 4 },
  { id: 12, code: '401', name: 'Furnizori', isPostable: true, isActive: true, level: 3 },
];
const books = { '/api/finance/journals': journals, '/api/finance/gl-accounts': accounts, '/api/core/dimensions': { values: [] } };

const openItem = (id: number, documentNo: string, openAmount: string, role = 1) => ({
  openItemId: id,
  role,
  kind: 1,
  documentNo,
  documentDate: '2026-12-01',
  dueDate: '2026-12-20',
  nextDueDate: '2026-12-24',
  currencyCode: 'RON',
  amount: openAmount,
  openAmount,
  isDisputed: false,
  rowVersion: 'A',
});

const line = (id: number) => ({
  id,
  lineNumber: id,
  bookingDate: '2026-12-10',
  amount: '-100.00',
  counterpartyName: `Beneficiar ${String(id)}`,
  remittanceInfo: `ref ${String(id)}`,
  matchStatus: 3,
  suggestionCount: 0,
  rowVersion: 'A',
});
const bankAccounts = [
  { id: 1, code: 'BCR', name: 'BCR', kind: 1, currencyCode: 'RON', isActive: true },
  { id: 2, code: 'BRD', name: 'BRD', kind: 1, currencyCode: 'RON', isActive: true },
];
const reconciliation = {
  treasuryAccountId: 1,
  accountCode: 'BCR',
  currencyCode: 'RON',
  statementNo: null,
  statementBalance: '0.00',
  unconfirmedAmount: '0.00',
  bookBalance: '0.00',
  openLineCount: 2,
  lines: [line(1), line(2)],
  unconfirmedOrders: [],
  operationTypes: [{ id: 4, code: 'COMISION', name: 'Comision', direction: 2, requiresPartner: false, requiresCounterAccount: false }],
  accounts: [],
};

describe('nota manuală', () => {
  it('ține minte linia scrisă până la salvarea reușită', async () => {
    showScreen(<ManualEntryPage />, { reads: books });
    await screen.findByRole('button', { name: t('manual.saveDraft') });
    await waitFor(() => expect(document.querySelectorAll('datalist option')).toHaveLength(2));
    await expectClean();
    type(screen.getAllByLabelText(t('manual.amount'))[0] as HTMLElement, '100');
    await expectDirty();
    const [debit, credit] = screen.getAllByLabelText(t('entry.account'));
    type(debit as HTMLElement, '6022');
    type(credit as HTMLElement, '401');
    await expectSaveCycle(() => press(t('manual.saveDraft')));
  });

  it('refuzul pe o linie spune numărul ei din ecran, și când liniile goale nu se trimit (R260)', async () => {
    showScreen(<ManualEntryPage />, {
      reads: books,
      writes: {
        '/api/finance/journal-entries': refusedRow({ 'lines[0].amountRon': 'Linia 1: Suma e pozitivă.' }),
      },
    });
    await screen.findByRole('button', { name: t('manual.saveDraft') });
    await waitFor(() => expect(document.querySelectorAll('datalist option')).toHaveLength(2));
    type(screen.getAllByLabelText(t('manual.amount'))[1] as HTMLElement, '100');
    type(screen.getAllByLabelText(t('entry.account'))[1] as HTMLElement, '401');
    press(t('manual.saveDraft'));
    expect(await screen.findByText('Linia 2: Suma e pozitivă.')).toBeInTheDocument();
    await expectDirty();
  });

  it('„Anulează” nu întreabă, altă plecare întreabă', async () => {
    const { router } = showScreen(<ManualEntryPage />, { reads: books });
    type(await screen.findByLabelText(t('manual.description')), 'Corecție');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('manual.description'))).toHaveValue('Corecție');
    press(t('common.cancel'));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });
});

describe('scadențarul', () => {
  const due = (id: number) => ({
    openItemId: id,
    documentNo: `F-${String(id)}`,
    dueDate: '2026-12-27',
    partnerName: 'Furnizor',
    currencyCode: 'RON',
    openAmount: '100.00',
    isDisputed: false,
    isBlockedForPayment: false,
    partnerBlocked: false,
    partnerBankAccountId: 3,
    anafInactive: false,
    eInvoiceStatus: null,
    spvExempt: false,
    isOnDraftOrder: false,
  });
  const day = (date: string) => ({ day: date, receivableCount: 1, receivableRon: '50.00', payableCount: 1, payableRon: '100.00' });
  const show = async () => {
    const shown = showScreen(<DueSchedulePage />, {
      permissions: ['Fin.PaymentOrder.Create', 'Fin.PaymentProposal.Create'],
      reads: {
        '/api/finance/due-schedule': { days: [day('2026-12-27'), day('2026-12-28')] },
        '/api/finance/due-schedule/items': [due(1), due(2)],
        '/api/finance/bank-accounts': bankAccounts,
      },
      writes: { '/api/finance/payment-orders/from-invoices': [71], '/api/finance/payment-proposals': { id: 9 } },
    });
    fireEvent.click(await screen.findByText(/27\.12/));
    await screen.findByText('F-1');
    return shown;
  };
  const tick = (id: number) => screen.getByRole('checkbox', { name: new RegExp(`F-${String(id)}`) });

  it('facturile bifate cer confirmare la altă zi și la încasări; ordinele create le încheie', async () => {
    await show();
    await expectClean();
    fireEvent.click(tick(1));
    await expectDirty();
    fireEvent.click(screen.getByText(/28\.12/));
    await answerLeave(false);
    press(t('due.receipts'));
    await answerLeave(false);
    expect(tick(1)).toBeChecked();
    await expectSaveCycle(() => press(t('due.createOrders', { count: 1 })));
    expect(tick(1)).not.toBeChecked();
    press(t('due.receipts'));
    noQuestion();
    expect(screen.queryByRole('checkbox')).toBeNull();
  });

  it('factura bifată și plătită între timp de altcineva iese din listă și nu mai cere confirmare', async () => {
    const { client } = await show();
    fireEvent.click(tick(1));
    await expectDirty();
    changeReads({ '/api/finance/due-schedule/items': [due(2)] });
    await rereadAll(client);
    await waitFor(() => expect(screen.queryByText('F-1')).toBeNull());
    await expectClean();
    press(t('due.receipts'));
    noQuestion();
  });

  // R245: aceeasi factura nu mai intra pe doua ordine de plata.
  it('după „Creează ordine”, factura nu se mai poate bifa, chiar dacă rămâne cu tot restul în listă', async () => {
    await show();
    fireEvent.click(tick(1));
    changeReads({ '/api/finance/due-schedule/items': [{ ...due(1), isOnDraftOrder: true }, due(2)] });
    press(t('due.createOrders', { count: 1 }));
    expect(await screen.findByText(t('due.note.onDraftOrder'))).toBeInTheDocument();
    expect(tick(1)).toBeDisabled();
    expect(tick(1)).not.toBeChecked();
    expect(tick(2)).toBeEnabled();
  });

  it.each(['due.createOrders', 'due.propose'] as const)('factura pusă de un coleg pe un ordin iese dintre cele alese după refuz (%s)', async (button) => {
    await show();
    fireEvent.click(tick(1));
    fireEvent.click(tick(2));
    failWrites(true);
    changeReads({ '/api/finance/due-schedule/items': [{ ...due(1), isOnDraftOrder: true }, due(2)] });
    press(t(button, { count: 2 }));
    expect(await screen.findByText(t('due.note.onDraftOrder'))).toBeInTheDocument();
    expect(tick(1)).toBeDisabled();
    expect(tick(1)).not.toBeChecked();
    expect(tick(2)).toBeChecked();
    expect(screen.getByRole('button', { name: t(button, { count: 1 }) })).toBeEnabled();
  });

  it.each(['due.createOrders', 'due.propose'] as const)(
    'refuzul se vede și când factura refuzată era singura bifată, cu ambele liste recitite; dispare la bifa următoare (%s)',
    async (button) => {
      await show();
      fireEvent.click(tick(1));
      failWrites(true);
      changeReads({
        '/api/finance/due-schedule': { days: [day('2026-12-27'), { ...day('2026-12-28'), payableRon: '777.00' }] },
        '/api/finance/due-schedule/items': [{ ...due(1), isOnDraftOrder: true }, due(2)],
      });
      press(t(button, { count: 1 }));
      expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
      expect(tick(1)).toBeDisabled();
      expect(screen.getByText(/777,00/)).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: /Creează/ })).toBeNull();
      fireEvent.click(tick(2));
      expect(screen.queryByText('Refuzat de server.')).toBeNull();
    },
  );

  it('refuzul unei facturi de plată nu rămâne deasupra încasărilor', async () => {
    await show();
    fireEvent.click(tick(1));
    failWrites(true);
    changeReads({ '/api/finance/due-schedule/items': [{ ...due(1), isOnDraftOrder: true }, due(2)] });
    press(t('due.createOrders', { count: 1 }));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    press(t('due.receipts'));
    await waitFor(() => expect(screen.queryByText('Refuzat de server.')).toBeNull());
  });

  // R251: din factura in rate pleaca numai ratele bifate, fiecare cu randul ei.
  it.each([
    ['due.createOrders', '/api/finance/payment-orders/from-invoices'],
    ['due.propose', '/api/finance/payment-proposals'],
  ] as const)('ratele aceleiași facturi se bifează separat și pleacă cu rata lor (%s)', async (button, path) => {
    await show();
    const rate = (scheduleId: number, dueDate: string) => ({ ...due(1), scheduleId, dueDate });
    changeReads({ '/api/finance/due-schedule/items': [rate(11, '2026-12-01'), rate(12, '2026-12-15'), rate(13, '2026-12-20'), due(2)] });
    fireEvent.click(screen.getByText(/28\.12/));
    const instalment = (day: string) => screen.getByRole('checkbox', { name: t('due.pickInstalment', { document: 'F-1', due: `${day}.12.2026` }) });
    fireEvent.click(await screen.findByRole('checkbox', { name: t('due.pickInstalment', { document: 'F-1', due: '01.12.2026' }) }));
    expect(instalment('15')).not.toBeChecked();
    fireEvent.click(instalment('20'));
    fireEvent.click(tick(2));
    press(t(button, { count: 2 }));
    await waitFor(() => expect(writes.map((w) => w.call)).toContain(`POST ${path}`));
    expect(writes.at(-1)?.body).toMatchObject({ openItemIds: [1, 2], scheduleIds: [11, 13] });
  });

  it('propunerea de plată creată se deschide fără întrebare', async () => {
    const { router } = await show();
    fireEvent.click(tick(2));
    await expectDirty();
    press(t('due.propose', { count: 1 }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/finante/planificare/propuneri/9'));
    noQuestion();
  });
});

describe('notele contabile', () => {
  const entry = (id: number) => ({
    id,
    displayNumber: `NC-${String(id)}`,
    journalCode: 'DV',
    accountingDate: '2026-12-10',
    description: null,
    sourceKind: 2,
    status: 2,
    totalRon: '100.00',
    lines: [],
    rowVersion: 'A',
  });

  it('stornarea începută cere confirmare la altă notă și la altă lună, apoi se încheie', async () => {
    showScreen(<JournalEntriesPage />, {
      permissions: ['Fin.JournalEntry.Reverse'],
      reads: {
        '/api/finance/journals': journals,
        '/api/finance/journal-entries': { items: [entry(1), entry(2)], total: 2 },
        '/api/finance/journal-entries/{id}': entry(1),
      },
    });
    fireEvent.click(await screen.findByText('NC-1'));
    fireEvent.click(await screen.findByRole('button', { name: t('entry.reverse') }));
    await expectClean();
    type(screen.getByLabelText(t('period.reason')), 'Dublură');
    await expectDirty();
    fireEvent.click(screen.getByText('NC-2'));
    await answerLeave(false);
    type(screen.getByLabelText(t('entry.month')), '2026-11');
    await answerLeave(false);
    expect(screen.getByLabelText(t('period.reason'))).toHaveValue('Dublură');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getAllByRole('button', { name: t('entry.reverse') }).at(-1) as HTMLElement);
    });
  });
});

describe('penalitățile', () => {
  const calculation = (id: number) => ({
    id,
    number: `PEN-${String(id)}`,
    periodFrom: '2026-11-01',
    periodTo: '2026-11-30',
    partnerName: null,
    status: 1,
    totals: [],
    lines: [],
    rowVersion: 'A',
  });

  it('perioada schimbată la un calcul nou cere confirmare la alt calcul, apoi se încheie', async () => {
    showScreen(<PenaltiesPage />, {
      permissions: ['Fin.Penalty.Calculate'],
      reads: {
        '/api/finance/penalties': [calculation(1), calculation(2)],
        '/api/finance/penalties/{id}': calculation(1),
        '/api/finance/reference-rates': [],
      },
      writes: { '/api/finance/penalties': { id: 1 } },
    });
    await screen.findAllByText('PEN-2');
    press(t('pen.new'));
    await expectClean();
    type(screen.getByLabelText(t('pen.from')), '2026-10-01');
    await expectDirty();
    fireEvent.click(screen.getByText('PEN-2'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('pen.from'))).toHaveValue('2026-10-01');
    await expectSaveCycle(() => press(t('pen.calculate')));
  });
});

describe('alocarea', () => {
  const reads = {
    '/api/core/partners/{id}': { id: 7, name: 'Client' },
    '/api/finance/partners/{partnerId}/open-items': [openItem(1, 'FF-1', '100.00'), openItem(2, 'INC-1', '-100.00')],
  };
  const open = async () => {
    const view = showScreen(<AllocationPage />, { reads, at: '/?partener=7', permissions: ['Fin.Allocation.Manage'] });
    fireEvent.click(await screen.findByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) }));
    fireEvent.click(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'INC-1' }) }));
    await expectDirty();
    return view;
  };

  it('refuzul unei perechi nu dă un număr de rând: perechile sunt calculate, nu sunt pe ecran (R260)', async () => {
    showScreen(<AllocationPage />, {
      reads,
      at: '/?partener=7',
      permissions: ['Fin.Allocation.Manage'],
      writes: { '/api/finance/allocations': refusedRow({ 'pairs[0].amount': 'Rândul 1: Suma: mai mare decât 0.' }) },
    });
    fireEvent.click(await screen.findByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) }));
    fireEvent.click(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'INC-1' }) }));
    press(t('settle.alloc.allocate'));
    expect(await screen.findByText('Suma: mai mare decât 0.')).toBeInTheDocument();
  });

  it('bifele se încheie numai cu alocarea reușită', async () => {
    await open();
    await expectSaveCycle(() => press(t('settle.alloc.allocate')));
    expect(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) })).not.toBeChecked();
  });

  it('bifele rămân după reîncărcarea partidelor', async () => {
    const { client } = await open();
    await act(() => client.invalidateQueries());
    expect(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) })).toBeChecked();
    expect(unsavedChanges.any()).toBe(true);
  });

  it('o reîncărcare eșuată nu ia bifele', async () => {
    const { client } = await open();
    changeReads({
      '/api/finance/partners/{partnerId}/open-items': () => {
        throw new Error('Fără rețea');
      },
    });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) })).toBeChecked();
    expect(unsavedChanges.any()).toBe(true);
  });

  it('„Golește” readuce și ajustarea restului mic; propunerile urmează partidele', async () => {
    const { client } = showScreen(<AllocationPage />, {
      reads: {
        ...reads,
        '/api/finance/partners/{partnerId}/open-items': [openItem(1, 'FF-1', '100.50'), openItem(2, 'INC-1', '-100.00'), openItem(3, 'FF-3', '100.00')],
        '/api/finance/write-offs/threshold': '1.00',
      },
      at: '/?partener=7',
      permissions: ['Fin.Allocation.Manage', 'Fin.WriteOff.Create'],
    });
    fireEvent.click(await screen.findByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) }));
    fireEvent.click(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'INC-1' }) }));
    const adjust = await screen.findByRole('checkbox', { name: /Ajustează/ });
    fireEvent.click(adjust);
    await expectDirty();
    press(t('settle.alloc.clear'));
    await expectClean();

    press(t('settle.alloc.suggest'));
    expect(screen.getByRole('button', { name: t('settle.alloc.applyCombination') })).toBeInTheDocument();
    changeReads({ '/api/finance/partners/{partnerId}/open-items': [openItem(1, 'FF-1', '100.50'), openItem(2, 'INC-1', '-100.00')] });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(t('settle.alloc.noCombinations'))).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('settle.alloc.applyCombination') })).toBeNull();
  });

  it('bifele scoase una câte una sting și ajustarea', async () => {
    showScreen(<AllocationPage />, {
      reads: {
        ...reads,
        '/api/finance/partners/{partnerId}/open-items': [openItem(1, 'FF-1', '100.50'), openItem(2, 'INC-1', '-100.00')],
        '/api/finance/write-offs/threshold': '1.00',
      },
      at: '/?partener=7',
      permissions: ['Fin.Allocation.Manage', 'Fin.WriteOff.Create'],
    });
    const tick = (document: string) => fireEvent.click(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document }) }));
    await screen.findByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) });
    tick('FF-1');
    tick('INC-1');
    fireEvent.click(await screen.findByRole('checkbox', { name: /Ajustează/ }));
    type(screen.getByLabelText(t('settle.alloc.writeOffReason')), '3');
    await expectDirty();
    tick('FF-1');
    tick('INC-1');
    await expectClean();
    tick('FF-1');
    tick('INC-1');
    expect(await screen.findByRole('checkbox', { name: /Ajustează/ })).not.toBeChecked();
    expect(screen.getByLabelText(t('settle.alloc.writeOffReason'))).toHaveValue('2');
  });

  it('arată scadența ratei neachitate, nu pe a primei rate', async () => {
    await open();
    expect(screen.getAllByText('24.12.2026')).not.toHaveLength(0);
    expect(screen.queryByText('20.12.2026')).toBeNull();
  });

  it('alt partener sau alt rol întreabă; „Rămân” păstrează partenerul și bifele', async () => {
    await open();
    const partner = () => screen.getByLabelText(t('settle.col.partner'));
    type(partner(), '8');
    await answerLeave(false);
    await waitFor(() => expect(partner()).toHaveValue('7'));
    press(t('settle.alloc.asSupplier'));
    await answerLeave(false);
    expect(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) })).toBeChecked();
    type(partner(), '8');
    await answerLeave(true);
    await waitFor(() => expect(screen.getByRole('checkbox', { name: t('settle.alloc.pickItem', { document: 'FF-1' }) })).not.toBeChecked());
    expect(partner()).toHaveValue('8');
  });

  it('desfacerea unei alocări pleacă o singură dată la dublu clic', async () => {
    const allocation = { id: 31, status: 1, allocationDate: '2026-12-01', amount: '10.00', currencyCode: 'RON', source: 1, debitKind: 1, creditKind: 1 };
    showScreen(<AllocationTable allocations={[allocation as unknown as PartnerAllocation]} partnerId={7} canUndo />, { reads: {} });
    press(t('settle.undo'));
    type(screen.getByLabelText(t('settle.undoReason')), 'Factură greșită');
    const send = screen.getByRole('button', { name: t('settle.undo') });
    fireEvent.click(send);
    fireEvent.click(send);
    await waitFor(() => expect(screen.queryByLabelText(t('settle.undoReason'))).toBeNull());
    expect(writes.map((w) => w.call)).toEqual(['POST /api/finance/allocations/{id}/undo']);
  });
});

describe('extrasul de cont', () => {
  const reads = {
    '/api/finance/bank-accounts': bankAccounts,
    '/api/finance/bank-reconciliation/{accountId}': reconciliation,
    '/api/finance/bank-statement-lines/{id}': {
      ...line(1),
      currencyCode: 'RON',
      bankReference: 'R1',
      parts: [{ operationTypeId: 4, amount: '-100.00', note: '' }],
      suggestions: [],
    },
  };
  const permissions = ['Fin.BankStatement.Reconcile', 'Fin.BankStatement.Validate', 'Fin.PaymentOrder.Create', 'Fin.PaymentOrder.Validate'];

  it('explicația liniei cere confirmare la altă linie și se încheie la salvare', async () => {
    showScreen(<BankReconcilePage />, { reads, permissions });
    type(await screen.findByLabelText(t('bank.note')), 'Comision decembrie');
    await expectDirty();
    fireEvent.click(screen.getByText('Beneficiar 2'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('bank.note'))).toHaveValue('Comision decembrie');
    await expectSaveCycle(() => press(t('bank.saveExplanation')));
  });

  it('bifele pentru validare: altă linie nu întreabă, alt ecran sau alt cont întreabă', async () => {
    const { router } = showScreen(<BankReconcilePage />, { reads, permissions });
    await screen.findByLabelText(t('bank.note'));
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('bank.select') })[0] as HTMLElement);
    await expectDirty();
    fireEvent.click(screen.getByText('Beneficiar 2'));
    await waitFor(() => expect(screen.getByText('Beneficiar 2').closest('tr')).toHaveAttribute('aria-selected', 'true'));
    noQuestion();
    expect(unsavedChanges.any()).toBe(true);
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    type(screen.getByLabelText(t('bank.account')), '2');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.search).toBe('?cont=2'));
    await expectClean();
    noQuestion();
  });

  /** Contul 2 are alte linii, iar lista lui sosește după cea veche (rămasă pe ecran între timp). */
  const twoAccounts = {
    ...reads,
    '/api/finance/bank-reconciliation/{accountId}': (init: { params: { path: { accountId: number } } }) =>
      init.params.path.accountId === 1
        ? reconciliation
        : new Promise((resolve) => setTimeout(() => resolve({ ...reconciliation, treasuryAccountId: 2, lines: [line(21), line(22)] }), 60)),
  };

  it('„Renunț” la alt cont închide explicația contului dinainte', async () => {
    showScreen(<BankReconcilePage />, { reads: twoAccounts, permissions });
    type(await screen.findByLabelText(t('bank.note')), 'De aruncat');
    await expectDirty();
    type(screen.getByLabelText(t('bank.account')), '2');
    await answerLeave(true);
    expect(screen.queryByDisplayValue('De aruncat')).toBeNull();
    expect(await screen.findByText('Beneficiar 21')).toBeInTheDocument();
    await screen.findByLabelText(t('bank.note'));
    expect(screen.queryByDisplayValue('De aruncat')).toBeNull();
    await expectClean();
  });

  it('„Înapoi” între conturi golește bifele, iar cele puse apoi sunt din nou păzite', async () => {
    const { router } = showScreen(<BankReconcilePage />, { reads: twoAccounts, permissions });
    await screen.findByLabelText(t('bank.note'));
    type(screen.getByLabelText(t('bank.account')), '2');
    await screen.findByText('Beneficiar 21');
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('bank.select') })[0] as HTMLElement);
    await expectDirty();
    act(() => void router.navigate(-1));
    await answerLeave(true);
    await screen.findByText('Beneficiar 1');
    await expectClean();
    expect(screen.getAllByRole('checkbox', { name: t('bank.select') })[0]).not.toBeChecked();
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('bank.select') })[0] as HTMLElement);
    await expectDirty();
  });

  it('bifa unei linii care nu mai e explicată nu mai contează', async () => {
    const { client } = showScreen(<BankReconcilePage />, { reads, permissions });
    await screen.findByLabelText(t('bank.note'));
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('bank.select') })[0] as HTMLElement);
    await expectDirty();
    changeReads({ '/api/finance/bank-reconciliation/{accountId}': { ...reconciliation, lines: [{ ...line(1), matchStatus: 1 }, line(2)] } });
    await act(() => client.invalidateQueries());
    await expectClean();
  });

  it.each([
    ['validarea selecției', () => press(/Validează selecția/), 'POST /api/finance/bank-statement-lines/validate'],
    ['F9', () => void fireEvent.keyDown(window, { key: 'F9' }), 'POST /api/finance/bank-statement-lines/validate'],
    ['potrivirea', () => press(t('bank.runMatching')), 'POST /api/finance/bank-statements/auto-match'],
  ])('%s întreabă de explicația nesalvată a liniei deschise', async (_name, start, call) => {
    showScreen(<BankReconcilePage />, {
      reads,
      permissions,
      writes: {
        '/api/finance/bank-statement-lines/validate': [{ id: 1, validated: true }],
        '/api/finance/bank-statements/auto-match': { explained: 0, autoValidated: 0 },
      },
    });
    type(await screen.findByLabelText(t('bank.note')), 'Nesalvat');
    // „1.500”, scriere ambiguă (R239), nu oprește acțiunea: după „Renunț” nu mai pleacă nicăieri.
    type(screen.getByLabelText(t('bank.col.amount')), '1.500');
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('bank.select') })[0] as HTMLElement);
    await expectDirty();
    start();
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(screen.getByLabelText(t('bank.note'))).toHaveValue('Nesalvat');
    start();
    await answerLeave(true);
    await waitFor(() => expect(writes.map((w) => w.call)).toEqual([call]));
  });

  it('„OP nou” din linie întreabă de explicația nesalvată', async () => {
    const supplier = { ...reconciliation.operationTypes[0], id: 8, code: 'PLATA-FURNIZOR', name: 'Plată furnizor' };
    showScreen(<BankReconcilePage />, {
      reads: {
        ...reads,
        '/api/finance/bank-reconciliation/{accountId}': { ...reconciliation, operationTypes: [...reconciliation.operationTypes, supplier] },
        '/api/finance/bank-statement-lines/{id}': { ...reads['/api/finance/bank-statement-lines/{id}'], matchStatus: 1, partnerId: 5 },
      },
      permissions,
    });
    type(await screen.findByLabelText(t('bank.note')), 'Nesalvat');
    type(screen.getByLabelText(t('bank.col.amount')), '1.500');
    await expectDirty();
    press(t('bank.newOrder'));
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    press(t('bank.newOrder'));
    await answerLeave(true);
    type(await screen.findByLabelText(t('bank.newOrder.number')), 'FF-9');
    await expectSaveCycle(() => press(t('bank.newOrder.create')));
  });

  it('refuzul ordinului făcut din linie nu dă un număr de rând: ordinul are o singură linie (R260)', async () => {
    const supplier = { ...reconciliation.operationTypes[0], id: 8, code: 'PLATA-FURNIZOR', name: 'Plată furnizor' };
    showScreen(<BankReconcilePage />, {
      reads: {
        ...reads,
        '/api/finance/bank-reconciliation/{accountId}': { ...reconciliation, operationTypes: [...reconciliation.operationTypes, supplier] },
        '/api/finance/bank-statement-lines/{id}': { ...reads['/api/finance/bank-statement-lines/{id}'], matchStatus: 1, partnerId: 5 },
      },
      permissions,
      writes: { '/api/finance/bank-statement-lines/{id}/payment-order': refusedRow({ 'lines[0].amount': 'Linia 1: Suma: mai mare decât 0.' }) },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('bank.newOrder') }));
    type(await screen.findByLabelText(t('bank.newOrder.number')), 'FF-9');
    press(t('bank.newOrder.create'));
    expect(await screen.findByText('Suma: mai mare decât 0.')).toBeInTheDocument();
  });
});

describe('ordinele de plată', () => {
  const order = {
    id: 1,
    number: 'OP-1',
    status: 1,
    documentDate: '2026-12-10',
    requestedExecutionDate: '2026-12-10',
    beneficiaryName: 'Furnizor 1',
    amount: '100.00',
    currencyCode: 'RON',
    purpose: 2,
    partnerId: null,
    isUrgent: false,
    lines: [{ id: 1, operationTypeId: 4, operationTypeName: 'Comision', amount: '100.00', settlementRef: null }],
    rowVersion: 'A',
  };
  const reads = {
    '/api/finance/bank-accounts': bankAccounts,
    '/api/finance/bank-reconciliation/{accountId}': reconciliation,
    '/api/finance/payment-orders': [order, { ...order, id: 2, beneficiaryName: 'Furnizor 2' }],
    '/api/finance/payment-orders/{id}': order,
  };
  const permissions = ['Fin.PaymentOrder.Create'];

  it('ordinul nou: alt rând și alt cont întreabă, salvarea îl încheie', async () => {
    showScreen(<PaymentOrdersPage />, { reads, permissions });
    await screen.findByRole('button', { name: t('order.edit') });
    press(t('order.new'));
    type(await screen.findByLabelText(t('bank.col.amount')), '250');
    await expectDirty();
    fireEvent.click(screen.getByText(/Furnizor 2/));
    await answerLeave(false);
    type(screen.getByRole('combobox', { name: t('bank.account') }), '2');
    await answerLeave(false);
    expect(screen.getByLabelText(t('bank.col.amount'))).toHaveValue('250');
    await expectSaveCycle(() => press(t('order.saveDraft')));
  });

  it('„Renunț” la alt cont închide ciorna: nu se poate salva pe contul nou', async () => {
    const perAccount = {
      ...reads,
      '/api/finance/payment-orders': (init: { params: { query: Record<string, unknown> } }) =>
        Object.values(init.params.query).includes(2)
          ? new Promise((resolve) => setTimeout(() => resolve([{ ...order, id: 9, beneficiaryName: 'Furnizor 9' }]), 60))
          : reads['/api/finance/payment-orders'],
    };
    showScreen(<PaymentOrdersPage />, { reads: perAccount, permissions });
    fireEvent.click(await screen.findByRole('button', { name: t('order.edit') }));
    type(await screen.findByLabelText(t('bank.col.amount')), '777');
    await expectDirty();
    type(screen.getByRole('combobox', { name: t('bank.account') }), '2');
    await answerLeave(true);
    expect(screen.queryByDisplayValue('777')).toBeNull();
    expect(await screen.findByText(/Furnizor 9/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('order.saveDraft') })).toBeNull();
    await expectClean();
  });

  it('cât se încarcă altă vedere a contului fișa rămâne deschisă; la alt cont se închide, ca să nu se lucreze pe contul nou (R258)', async () => {
    const view = held();
    const account = held();
    showScreen(<PaymentOrdersPage />, {
      reads: {
        ...reads,
        '/api/finance/payment-orders': async (init: { params: { query: { View: number; TreasuryAccountId?: number } } }) => {
          const { View, TreasuryAccountId } = init.params.query;
          if (TreasuryAccountId === 2) await account.gate;
          else if (View === 2) await view.gate;
          return reads['/api/finance/payment-orders'];
        },
      },
      permissions,
    });
    const busy = (value: string) => waitFor(() => expect(document.querySelector('table')).toHaveAttribute('aria-busy', value));
    await screen.findByRole('button', { name: t('order.edit') });
    await busy('false');
    press(t('order.filter.drafts'));
    await busy('true');
    expect(screen.getByRole('button', { name: t('order.edit') })).toBeInTheDocument();
    await view.open();
    await busy('false');
    type(screen.getByRole('combobox', { name: t('bank.account') }), '2');
    await busy('true');
    expect(screen.queryByRole('button', { name: t('order.edit') })).toBeNull();
    await account.open();
    expect(await screen.findByRole('button', { name: t('order.edit') })).toBeInTheDocument();
  });

  it('altă vedere a aceluiași cont se cere serverului și păstrează ciorna în modificare; totalul neconfirmat vine tot de la server (R258)', async () => {
    const views: unknown[] = [];
    const list = held();
    showScreen(<PaymentOrdersPage />, {
      reads: {
        ...reads,
        '/api/finance/payment-orders': async (init: { params: { query: { View: number } } }) => {
          views.push(init.params.query.View);
          if (init.params.query.View === 2) await list.gate;
          return reads['/api/finance/payment-orders'];
        },
        '/api/finance/payment-orders/counters': [
          { view: 4, currencyCode: 'EUR', count: 1, amount: '20.00' },
          { view: 4, currencyCode: 'RON', count: 700, amount: '1234567.50' },
        ],
      },
      permissions,
    });
    expect(await screen.findByText(t('order.unconfirmedTotal', { total: '20,00 EUR + 1.234.567,50 RON' }))).toBeInTheDocument();
    fireEvent.click(await screen.findByRole('button', { name: t('order.edit') }));
    type(await screen.findByLabelText(t('bank.col.amount')), '777');
    press(t('order.filter.drafts'));
    await waitFor(() => expect(views.at(-1)).toBe(2));
    expect(screen.getByLabelText(t('bank.col.amount'))).toHaveValue('777');
    await list.open();
    await waitFor(() => expect(document.querySelector('table')).toHaveAttribute('aria-busy', 'false'));
    expect(screen.getByLabelText(t('bank.col.amount'))).toHaveValue('777');
  });

  it('tipul operațiunii schimbat într-o ciornă e o modificare', async () => {
    const twoTypes = { ...reconciliation, operationTypes: [...reconciliation.operationTypes, { ...reconciliation.operationTypes[0], id: 6, name: 'Alt tip' }] };
    showScreen(<PaymentOrdersPage />, { reads: { ...reads, '/api/finance/bank-reconciliation/{accountId}': twoTypes }, permissions });
    fireEvent.click(await screen.findByRole('button', { name: t('order.edit') }));
    await screen.findByRole('option', { name: 'Alt tip' });
    await expectClean();
    type(screen.getByLabelText(t('bank.col.type')), '6');
    await expectDirty();
  });

  it('detaliile plății se păstrează la aceeași factură și se compun din nou la alta', async () => {
    const paying = { ...order, remittanceInfo: 'Plata fact. TR 5', lines: [{ ...order.lines[0], settlementRef: 'OI:5', invoiceText: 'TR 5' }] };
    showScreen(<PaymentOrdersPage />, { reads: { ...reads, '/api/finance/payment-orders/{id}': paying }, permissions });
    // Fisa arata numarul facturii, nu referinta ei interna.
    expect(await screen.findByRole('cell', { name: 'TR 5' })).toBeInTheDocument();
    expect(screen.queryByText('OI:5')).toBeNull();
    const save = async (label: string, value: string) => {
      fireEvent.click(await screen.findByRole('button', { name: t('order.edit') }));
      type(await screen.findByLabelText(label), value);
      const before = writes.length;
      press(t('order.saveDraft'));
      await waitFor(() => expect(writes).toHaveLength(before + 1));
      return writes.at(-1)?.body;
    };
    expect(await save(t('bank.col.amount'), '90')).toMatchObject({ remittanceInfo: 'Plata fact. TR 5' });
    expect(await save(t('order.col.invoice'), 'OI:6')).toMatchObject({ remittanceInfo: null, lines: [{ settlementRef: 'OI:6' }] });
  });
});

describe('refuzul unei linii a ordinului de plată', () => {
  const line = { id: 1, operationTypeId: 4, operationTypeName: 'Comision', amount: '100.00', settlementRef: null };
  const order = {
    id: 1,
    number: 'OP-1',
    status: 1,
    documentDate: '2026-12-10',
    requestedExecutionDate: '2026-12-10',
    beneficiaryName: 'Furnizor 1',
    amount: '200.00',
    currencyCode: 'RON',
    purpose: 2,
    partnerId: null,
    isUrgent: false,
    lines: [line, { ...line, id: 2 }],
    rowVersion: 'A',
  };

  it('linia din formular nu are număr; celelalte linii ale ordinului îl au (R260)', async () => {
    showScreen(<PaymentOrdersPage />, {
      reads: {
        '/api/finance/bank-accounts': bankAccounts,
        '/api/finance/bank-reconciliation/{accountId}': reconciliation,
        '/api/finance/payment-orders': [order],
        '/api/finance/payment-orders/{id}': order,
      },
      permissions: ['Fin.PaymentOrder.Create'],
      writes: { '/api/finance/payment-orders/{id}': refusedRow({ 'lines[0].amount': 'Linia 1: Suma.', 'lines[1].amount': 'Linia 2: Suma.' }) },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('order.edit') }));
    type(await screen.findByLabelText(t('bank.col.amount')), '90');
    press(t('order.saveDraft'));
    expect(await screen.findByText('Suma. · Linia 2: Suma.')).toBeInTheDocument();
  });
});

describe('ordinul de plată deschis', () => {
  const order = (id: number) => ({
    id,
    number: `OP-${String(id)}`,
    status: 1,
    documentDate: '2026-12-10',
    requestedExecutionDate: '2026-12-10',
    beneficiaryName: `Furnizor ${String(id)}`,
    amount: '100.00',
    currencyCode: 'RON',
    purpose: 2,
    partnerId: null,
    isUrgent: false,
    lines: [{ id: 1, operationTypeId: 4, operationTypeName: 'Comision', amount: '100.00', settlementRef: null }],
    rowVersion: 'A',
  });
  let deleted = false;
  const show = async () => {
    deleted = false;
    const view = showScreen(<PaymentOrdersPage />, {
      reads: {
        '/api/finance/bank-accounts': bankAccounts,
        '/api/finance/bank-reconciliation/{accountId}': reconciliation,
        '/api/finance/payment-orders': () => (deleted ? [order(1)] : [order(1), order(2)]),
        '/api/finance/payment-orders/{id}': (init: { params: { path: { id: number } } }) => {
          if (deleted && init.params.path.id === 2) throw new Error('Nu există');
          return order(init.params.path.id);
        },
      },
      permissions: ['Fin.PaymentOrder.Create'],
    });
    fireEvent.click(await screen.findByText(/Furnizor 2/));
    await waitFor(() => expect(document.querySelector('aside')?.textContent).toContain('Furnizor 2'));
    return view;
  };

  it('ștergerea ciornei alese închide fișa ei', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await show();
    deleted = true;
    press(t('order.delete'));
    await waitFor(() => expect(document.querySelector('aside')?.textContent).toContain('Furnizor 1'));
    expect(screen.queryByText(/Furnizor 2/)).toBeNull();
    expect(screen.queryByText(/Nu există/)).toBeNull();
  });

  it('ștergerea unei ciorne: ecranul e blocat până la recitirea listei, apoi fișa ei se închide', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const { client } = await show();
    changeReads({ '/api/finance/payment-orders': [order(1), order(2), order(3)] });
    await act(() => client.invalidateQueries());
    await screen.findByText(/Furnizor 3/);
    const list = held();
    changeReads({
      '/api/finance/payment-orders': async () => {
        await list.gate;
        return [order(1), order(3)];
      },
    });
    press(t('order.delete'));
    await expectLockedUntil(list.open);
    expect(screen.queryByText(/Furnizor 2/)).toBeNull();
  });

  it('o reîncărcare eșuată păstrează ciorna în modificare și spune eroarea', async () => {
    const { client } = await show();
    press(t('order.edit'));
    type(await screen.findByLabelText(t('bank.col.amount')), '777');
    await expectDirty();
    changeReads({ '/api/finance/payment-orders/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByLabelText(t('bank.col.amount'))).toHaveValue('777');
  });
});

describe('propunerile de plată', () => {
  const proposal = {
    id: 1,
    number: 'PP-1',
    name: null,
    status: 1,
    plannedPaymentDate: '2026-12-20',
    dueDateUntil: '2026-12-20',
    totalAmountRon: '100.00',
    returnReason: null,
    approvals: [],
    lines: [
      {
        id: 31,
        openItemId: 3,
        documentNo: 'FF-1',
        partnerId: 1,
        partnerName: 'Furnizor',
        dueDate: '2026-12-20',
        currencyCode: 'RON',
        proposedAmount: '100.00',
        treasuryAccountCode: 'BCR',
        treasuryCurrencyCode: 'RON',
        warnings: [],
        lineStatus: 1,
        rejectReason: null,
        paymentOrderNumber: null,
      },
    ],
    rowVersion: 'A',
  };
  const show = () =>
    showScreen(<PaymentProposalsPage />, {
      reads: {
        '/api/finance/payment-proposals': [proposal, { ...proposal, id: 2, number: 'PP-2' }],
        '/api/finance/payment-proposals/{id}': proposal,
        '/api/finance/treasury-accounts': { accounts: bankAccounts, lookups: {} },
      },
      permissions: ['Fin.PaymentProposal.Create'],
    });

  it('refuzul unei linii numește documentul: pe ecran liniile stau pe furnizori, fără număr (R260)', async () => {
    showScreen(<PaymentProposalsPage />, {
      reads: {
        '/api/finance/payment-proposals': [proposal],
        '/api/finance/payment-proposals/{id}': proposal,
        '/api/finance/treasury-accounts': { accounts: bankAccounts, lookups: {} },
      },
      permissions: ['Fin.PaymentProposal.Create'],
      writes: { '/api/finance/payment-proposals/{id}': refusedRow({ 'lines[0].proposedAmount': 'Linia 1: Suma e pozitivă.' }) },
    });
    type(await screen.findByRole('textbox', { name: t('pp.col.amount') }), '60');
    press(t('pp.act.save'));
    expect(await screen.findByText('FF-1: Suma e pozitivă.')).toBeInTheDocument();
  });

  it('sumele și bifele nesalvate opresc trimiterea la aprobare și altă propunere', async () => {
    show();
    type(await screen.findByRole('textbox', { name: t('pp.col.amount') }), '60');
    await expectDirty();
    press(t('pp.act.submit'));
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    fireEvent.click(screen.getByText(/PP-2/));
    await answerLeave(false);
    expect(screen.getByRole('textbox', { name: t('pp.col.amount') })).toHaveValue('60');
    await expectSaveCycle(() => press(t('pp.act.save')));
    press(t('pp.act.submit'));
    await waitFor(() => expect(writes.at(-1)?.call).toBe('POST /api/finance/payment-proposals/{id}/submit'));
    noQuestion();
  });

  it('trimiterea la aprobare după „Renunț” nu e oprită de suma ambiguă la care s-a renunțat (R239)', async () => {
    show();
    type(await screen.findByRole('textbox', { name: t('pp.col.amount') }), '1.500');
    await expectDirty();
    press(t('pp.act.submit'));
    await answerLeave(true);
    await waitFor(() => expect(writes.map((w) => w.call)).toEqual(['POST /api/finance/payment-proposals/{id}/submit']));
  });

  it('o reîncărcare eșuată nu scoate fișa cu sume nesalvate', async () => {
    const { client } = show();
    type(await screen.findByRole('textbox', { name: t('pp.col.amount') }), '60');
    changeReads({
      '/api/finance/payment-proposals/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: t('pp.col.amount') })).toHaveValue('60');
  });

  it('ștergerea propunerii alese închide fișa ei', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    let deleted = false;
    const second = { ...proposal, id: 2, number: 'PP-2' };
    show();
    changeReads({
      '/api/finance/payment-proposals': () => (deleted ? [proposal] : [proposal, second]),
      '/api/finance/payment-proposals/{id}': (init: { params: { path: { id: number } } }) => {
        if (init.params.path.id === 1) return proposal;
        if (deleted) throw new Error('Nu există');
        return second;
      },
    });
    fireEvent.click(await screen.findByText(/PP-2/));
    await waitFor(() => expect(document.querySelector('aside')?.textContent).toContain('PP-2'));
    deleted = true;
    type(await screen.findByRole('textbox', { name: t('pp.col.amount') }), '1.500');
    press(t('pp.act.delete'));
    await waitFor(() => expect(document.querySelector('aside')?.textContent).toContain('PP-1'));
    expect(screen.queryByText(/PP-2/)).toBeNull();
    expect(screen.queryByText(/Nu există/)).toBeNull();
  });

  it('ștergerea unei propuneri: ecranul e blocat până la recitirea listei, apoi fișa ei se închide', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const numbered = (id: number) => ({ ...proposal, id, number: `PP-${String(id)}` });
    const { client } = show();
    await screen.findByText(/PP-2/);
    changeReads({
      '/api/finance/payment-proposals': [numbered(1), numbered(2), numbered(3)],
      '/api/finance/payment-proposals/{id}': (init: { params: { path: { id: number } } }) => numbered(init.params.path.id),
    });
    await act(() => client.invalidateQueries());
    await screen.findByText(/PP-3/);
    fireEvent.click(await screen.findByText(/PP-2/));
    await waitFor(() => expect(document.querySelector('aside')?.textContent).toContain('PP-2'));
    const list = held();
    changeReads({
      '/api/finance/payment-proposals': async () => {
        await list.gate;
        return [numbered(1), numbered(3)];
      },
    });
    press(t('pp.act.delete'));
    await expectLockedUntil(list.open);
    expect(screen.queryByText(/PP-2/)).toBeNull();
  });

  it('propunerea nouă în curs de completare', async () => {
    const { router } = show();
    press(await screen.findByRole('button', { name: t('pp.new') }).then(() => t('pp.new')));
    type(await screen.findByLabelText(t('pp.f.name')), 'Plăți decembrie');
    await waitFor(() => expect(screen.getByRole('button', { name: t('pp.build') })).toBeEnabled());
    // Formularul rămâne deschis la altă propunere, deci alegerea nu întreabă; plecarea de pe ecran da.
    fireEvent.click(screen.getByText(/PP-2/));
    await act(async () => Promise.resolve());
    noQuestion();
    expect(screen.getByLabelText(t('pp.f.name'))).toHaveValue('Plăți decembrie');
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    await expectSaveCycle(() => press(t('pp.build')));
  });
});

describe('avansul nou', () => {
  it('suma scrisă e o modificare până la acordarea reușită', async () => {
    showScreen(<AdvancesPage />, {
      reads: {
        '/api/finance/cash-advances': {
          advances: [],
          lookups: {
            employees: [{ id: 3, name: 'Ana', employeeNo: '1' }],
            cashAccounts: [{ id: 9, code: 'CASA', currencyCode: 'RON' }],
            expenseTypes: [],
            dimensions: [],
          },
        },
      },
      permissions: ['Fin.CashAdvance.Create'],
    });
    press(await screen.findByRole('button', { name: t('advance.new') }).then(() => t('advance.new')));
    await expectClean();
    type(screen.getByLabelText(`${t('advance.col.amount')} *`), '300');
    await expectDirty();
    type(screen.getByLabelText(`${t('cash.field.employee')} *`), '3');
    await expectSaveCycle(() => press(t('advance.grant')));
  });

  it('angajatul cu un avans depășit îl primește numai după confirmare', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    showScreen(<AdvancesPage />, {
      reads: {
        '/api/finance/cash-advances': {
          advances: [],
          lookups: {
            employees: [{ id: 3, name: 'Ana', employeeNo: '1' }],
            cashAccounts: [{ id: 9, code: 'CASA', currencyCode: 'RON' }],
            expenseTypes: [],
            dimensions: [],
          },
        },
      },
      permissions: ['Fin.CashAdvance.Create'],
      writes: {
        '/api/finance/cash-advances': () => {
          if ((writes.at(-1)?.body as { confirmOverdue: boolean }).confirmOverdue) return { cashDocumentId: 7, settlementDueDate: '2026-12-31' };
          throw new ApiError(409, { detail: 'Are un avans depășit.', code: 'FIN_ADVANCE_OVERDUE_UNCONFIRMED' });
        },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('advance.new') }));
    type(screen.getByLabelText(`${t('advance.col.amount')} *`), '300');
    type(screen.getByLabelText(`${t('cash.field.employee')} *`), '3');
    press(t('advance.grant'));
    expect(await screen.findByText('Are un avans depășit.')).toBeInTheDocument();
    expect(writes).toHaveLength(1);
    press(t('advance.grant'));
    expect(await screen.findByText(t('advance.createdHint'))).toBeInTheDocument();
    expect(writes.map((w) => (w.body as { confirmOverdue: boolean }).confirmOverdue)).toEqual([false, false, true]);
    confirm.mockRestore();
  });

  it('citirea eșuată a listei pentru alt filtru nu ia formularul', async () => {
    const lookups = { employees: [], cashAccounts: [], expenseTypes: [], dimensions: [] };
    showScreen(<AdvancesPage />, {
      reads: {
        '/api/finance/cash-advances': { advances: [], lookups },
      },
      permissions: ['Fin.CashAdvance.Create'],
    });
    fireEvent.click(await screen.findByRole('button', { name: t('advance.new') }));
    const amount = () => screen.getByLabelText(`${t('advance.col.amount')} *`);
    type(amount(), '300');
    await expectDirty();
    changeReads({ '/api/finance/cash-advances': unreachable });
    press(t('advance.filter.overdue'));
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(amount()).toHaveValue('300');
    expect(unsavedChanges.any()).toBe(true);
    changeReads({ '/api/finance/cash-advances': { advances: [], lookups } });
    press(t('app.retry'));
    expect(await screen.findByText(t('advance.empty'))).toBeInTheDocument();
    expect(amount()).toHaveValue('300');
  });
});

describe('compensările', () => {
  const compensation = {
    id: 1,
    number: 'PV-1',
    kind: 1,
    status: 1,
    documentDate: '2026-12-10',
    currencyCode: 'RON',
    totalAmount: '100.00',
    createdAt: '2026-12-10T10:00:00',
    partners: 'Partener 1',
    lines: [
      { lineNumber: 1, openItemId: 1, partnerName: 'Partener 1', role: 1, documentNo: 'FF-1', openAmount: '100.00', amount: '100.00' },
      { lineNumber: 2, openItemId: 2, partnerName: 'Partener 1', role: 2, documentNo: 'FP-1', openAmount: '-100.00', amount: '-100.00' },
    ],
    rowVersion: 'A',
  };

  it('ciorna din propunere întreabă de liniile nesalvate ale celei deschise', async () => {
    const answer = held();
    showScreen(<CompensationsPage />, {
      reads: {
        '/api/finance/compensations': [compensation],
        '/api/finance/compensations/{id}': compensation,
        '/api/finance/compensations/proposals': [{ partnerId: 5, partnerName: 'Alt partener', currencyCode: 'RON', amount: '10.00' }],
      },
      permissions: ['Fin.Compensation.Create'],
      writes: { '/api/finance/compensations': () => answer.gate },
    });
    // „1.500”, scriere ambiguă (R239), nu oprește acțiunea: după „Renunț” nu mai pleacă nicăieri.
    type((await screen.findAllByLabelText(t('comp.col.settled')))[0] as HTMLElement, '1.500');
    await expectDirty();
    const create = await screen.findByRole('button', { name: t('comp.createDraft') });
    fireEvent.click(create);
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(screen.getAllByLabelText(t('comp.col.settled'))[0]).toHaveValue('1.500');
    changeReads({
      '/api/finance/compensations': [compensation, { ...compensation, id: 900, number: 'PV-900' }],
      '/api/finance/compensations/{id}': (init: { params: { path: { id: number } } }) => ({
        ...compensation,
        id: init.params.path.id,
        number: `PV-${String(init.params.path.id)}`,
      }),
    });
    fireEvent.click(create);
    await answerLeave(true);
    await expectLockedUntil(answer.open);
    expect(writes).toHaveLength(1);
    // Întrebarea s-a pus o dată, înaintea creării: ciorna nouă se deschide direct.
    expect(await screen.findByRole('heading', { level: 2, name: /PV-900/ })).toBeVisible();
    noQuestion();
  });

  it('refuzul unei linii numește documentul: liniile scoase nu pleacă, iar tabelele nu au numere (R260)', async () => {
    const other = { ...compensation.lines[0], lineNumber: 3, openItemId: 3, documentNo: 'FF-3' };
    showScreen(<CompensationsPage />, {
      reads: { '/api/finance/compensations': [compensation], '/api/finance/compensations/{id}': { ...compensation, lines: [...compensation.lines, other] } },
      permissions: ['Fin.Compensation.Create'],
      writes: { '/api/finance/compensations': refusedRow({ 'lines[1].amount': 'Linia 2: Suma: diferită de 0.' }) },
    });
    // Se scoate prima linie: a doua din cerere e FF-3, a treia de pe ecran.
    fireEvent.click(await screen.findByRole('button', { name: t('comp.removeLine', { document: 'FF-1' }) }));
    press(t('comp.saveLines'));
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ openItemId: 2 }, { openItemId: 3 }] });
    expect(await screen.findByText('FF-3: Suma: diferită de 0.')).toBeInTheDocument();
  });

  it('suma schimbată cere confirmare la alt proces-verbal și se încheie la salvare', async () => {
    showScreen(<CompensationsPage />, {
      reads: {
        '/api/finance/compensations': [compensation, { ...compensation, id: 2, number: 'PV-2' }],
        '/api/finance/compensations/{id}': compensation,
      },
      permissions: ['Fin.Compensation.Create'],
    });
    type((await screen.findAllByLabelText(t('comp.col.settled')))[0] as HTMLElement, '60');
    await expectDirty();
    fireEvent.click(screen.getByText(/PV-2/));
    await answerLeave(false);
    expect(screen.getAllByLabelText(t('comp.col.settled'))[0]).toHaveValue('60');
    await expectSaveCycle(() => press(t('comp.saveLines')));
  });

  it('o reîncărcare eșuată păstrează suma și spune eroarea', async () => {
    const { client } = showScreen(<CompensationsPage />, {
      reads: { '/api/finance/compensations': [compensation], '/api/finance/compensations/{id}': compensation },
      permissions: ['Fin.Compensation.Create'],
    });
    type((await screen.findAllByLabelText(t('comp.col.settled')))[0] as HTMLElement, '60');
    changeReads({ '/api/finance/compensations/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getAllByLabelText(t('comp.col.settled'))[0]).toHaveValue('60');
  });

  it('ștergerea ciornei alese închide fișa ei', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    let deleted = false;
    const second = { ...compensation, id: 2, number: 'PV-2' };
    showScreen(<CompensationsPage />, {
      reads: {
        '/api/finance/compensations': () => (deleted ? [compensation] : [compensation, second]),
        '/api/finance/compensations/{id}': (init: { params: { path: { id: number } } }) => {
          if (init.params.path.id === 1) return compensation;
          if (deleted) throw new Error('Nu există');
          return second;
        },
      },
      permissions: ['Fin.Compensation.Create'],
    });
    fireEvent.click(await screen.findByText(/PV-2/));
    expect(await screen.findByRole('heading', { name: /PV-2/ })).toBeInTheDocument();
    deleted = true;
    // Ciorna se șterge cu tot cu suma scrisă în ea, fie și ambiguă (R239).
    type((await screen.findAllByLabelText(t('comp.col.settled')))[0] as HTMLElement, '1.500');
    press(t('comp.delete'));
    expect(await screen.findByRole('heading', { name: /PV-1/ })).toBeInTheDocument();
    expect(screen.queryByText(/PV-2/)).toBeNull();
    expect(screen.queryByText(/Nu există/)).toBeNull();
  });
});

describe('efectele comerciale', () => {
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
  const show = async () => {
    const view = showScreen(<CommercialPapersPage />, {
      reads: {
        '/api/finance/commercial-papers': { totals: undefined, items: [paper, { ...paper, id: 2, partnerName: 'Client 2' }] },
        '/api/finance/commercial-papers/{id}': paper,
      },
      permissions: ['Fin.CommercialPaper.Manage'],
    });
    await screen.findByRole('button', { name: t('paper.endorse') });
    return view;
  };

  it('efectul nou', async () => {
    await show();
    press(t('paper.newReceived'));
    type(await screen.findByLabelText(t('paper.number')), '123');
    await expectDirty();
    fireEvent.click(screen.getByText(/Client 2/));
    await answerLeave(false);
    type(screen.getByLabelText(t('settle.role.customer')), '7');
    type(screen.getByLabelText(t('settle.col.amount')), '100');
    await expectSaveCycle(() => press(t('paper.register')));
  });

  it('o reîncărcare eșuată păstrează girul și spune eroarea', async () => {
    const { client } = await show();
    press(t('paper.endorse'));
    type(screen.getByLabelText(t('paper.endorseTo')), '7');
    await expectDirty();
    changeReads({ '/api/finance/commercial-papers/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByLabelText(t('paper.endorseTo'))).toHaveValue('7');
  });

  it('girul în curs de completare', async () => {
    await show();
    press(t('paper.endorse'));
    type(screen.getByLabelText(t('paper.endorseTo')), '7');
    await expectSaveCycle(() => {
      if (screen.queryByRole('button', { name: t('paper.confirmEndorse') }) !== null) press(t('paper.confirmEndorse'));
    });
  });
});

describe('profilul financiar al partenerului', () => {
  const profile = {
    partnerId: 7,
    role: 1,
    autoAllocationMode: 2,
    penaltyRatePerDay: '0.1',
    penaltyGraceDays: 0,
    penaltyCapAtPrincipal: true,
    applyFixedRecoveryCost: false,
    isPaymentBlocked: false,
    blockReason: null,
    balanceConfirmationEmail: null,
    rowVersion: 'A',
  };

  it('eroarea primei citiri a profilului se vede', async () => {
    showScreen(<PartnerFinancePage />, {
      path: '/partener/:id',
      at: '/partener/7',
      reads: { '/api/core/partners/{id}': { id: 7, name: 'Partener', code: 'P7' }, '/api/finance/partners/{partnerId}/finance-profile/{role}': unreachable },
    });
    fireEvent.click(await screen.findByRole('tab', { name: t('settle.tab.profile') }));
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
  });

  it('alt tab nu pierde ce s-a scris', async () => {
    showScreen(<PartnerFinancePage />, {
      path: '/partener/:id',
      at: '/partener/7',
      reads: { '/api/core/partners/{id}': { id: 7, name: 'Partener', code: 'P7' }, '/api/finance/partners/{partnerId}/finance-profile/{role}': profile },
      permissions: ['Fin.PartnerProfile.Manage'],
    });
    fireEvent.click(await screen.findByRole('tab', { name: t('settle.tab.profile') }));
    const rate = () => screen.getAllByLabelText(t('settle.profile.rate'))[0] as HTMLElement;
    await screen.findAllByLabelText(t('settle.profile.rate'));
    await expectClean();
    type(rate(), '0,2');
    await expectDirty();
    fireEvent.click(screen.getByRole('tab', { name: t('settle.tab.documents') }));
    expect(rate()).not.toBeVisible();
    fireEvent.click(screen.getByRole('tab', { name: t('settle.tab.profile') }));
    expect(rate()).toHaveValue('0,2');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getAllByRole('button', { name: t('common.save') })[0] as HTMLElement);
    });
  });
});

describe('notele recurente', () => {
  it('șablonul deschis, dezactivat din listă, se salvează cu versiunea nouă', async () => {
    let active = true;
    const current = () => ({
      id: 1,
      name: 'Chirie',
      journalId: 5,
      journalCode: 'DV',
      periodicity: 1,
      nextDate: '2027-01-31',
      endDate: null,
      description: null,
      isActive: active,
      lines: [
        { accountId: 11, side: 1, amountRon: '10.00' },
        { accountId: 12, side: 2, amountRon: '10.00' },
      ],
      rowVersion: active ? 'A' : 'B',
    });
    showScreen(<RecurringEntriesPage />, {
      reads: { ...books, '/api/finance/recurring-entries': () => [current()] },
      permissions: ['Fin.ManualEntry.Create'],
    });
    fireEvent.click(await screen.findByText('Chirie'));
    type(await screen.findByLabelText(t('rec.name')), 'Chirie sediu');
    active = false;
    press(t('rec.deactivate'));
    await screen.findByRole('button', { name: t('rec.activate') });
    expect(screen.getByLabelText(t('rec.name'))).toHaveValue('Chirie sediu');
    press(t('common.save'));
    await waitFor(() => expect(writes.at(-1)?.call).toBe('PUT /api/finance/recurring-entries/{id}'));
    expect(writes.at(-1)?.body).toMatchObject({ name: 'Chirie sediu', rowVersion: 'B' });
  });

  it('Enter pe butonul din rând îl activează numai pe el; Enter pe rând deschide șablonul', async () => {
    const template = {
      id: 1,
      name: 'Chirie',
      journalId: 5,
      journalCode: 'DV',
      periodicity: 1,
      nextDate: '2027-01-31',
      endDate: null,
      isActive: true,
      lines: [],
    };
    showScreen(<RecurringEntriesPage />, {
      reads: { ...books, '/api/finance/recurring-entries': [{ ...template, rowVersion: 'A' }] },
      permissions: ['Fin.ManualEntry.Create'],
    });
    const button = await screen.findByRole('button', { name: t('rec.deactivate') });
    fireEvent.keyDown(button, { key: 'Enter' });
    // Deschiderea vine după întrebarea gărzii, deci nu în același pas.
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    // Panoul apare înaintea câmpurilor, care își așteaptă conturile și jurnalele.
    expect(screen.queryByRole('complementary')).toBeNull();
    fireEvent.keyDown(button.closest('tr') as HTMLElement, { key: 'Enter' });
    expect(await screen.findByLabelText(t('rec.name'))).toHaveValue('Chirie');
  });

  it('salvarea unui șablon: ecranul e blocat până la recitirea listei, apoi formularul se închide', async () => {
    const template = (id: number, name: string) => ({
      id,
      name,
      journalId: 5,
      journalCode: 'DV',
      periodicity: 1,
      nextDate: '2027-01-31',
      endDate: null,
      description: null,
      isActive: true,
      lines: [
        { accountId: 11, side: 1, amountRon: '10.00' },
        { accountId: 12, side: 2, amountRon: '10.00' },
      ],
      rowVersion: 'A',
    });
    const templates = [template(1, 'Chirie'), template(2, 'Asigurare')];
    showScreen(<RecurringEntriesPage />, {
      reads: { ...books, '/api/finance/recurring-entries': templates },
      permissions: ['Fin.ManualEntry.Create'],
    });
    fireEvent.click(await screen.findByText('Chirie'));
    type(await screen.findByLabelText(t('rec.name')), 'Chirie sediu');
    const list = held();
    changeReads({
      '/api/finance/recurring-entries': async () => {
        await list.gate;
        return templates;
      },
    });
    press(t('common.save'));
    await expectLockedUntil(list.open);
    expect(screen.queryByLabelText(t('rec.name'))).toBeNull();
    fireEvent.click(screen.getByText('Asigurare'));
    await waitFor(() => expect(screen.getByLabelText(t('rec.name'))).toHaveValue('Asigurare'));
  });

  it('eroarea primei citiri a jurnalelor se vede', async () => {
    showScreen(<RecurringEntriesPage />, { reads: { ...books, '/api/finance/journals': unreachable }, permissions: ['Fin.ManualEntry.Create'] });
    fireEvent.click(await screen.findByRole('button', { name: t('rec.new') }));
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
  });

  it('șablonul în curs de completare cere confirmare la alt șablon', async () => {
    const template = (id: number, name: string) => ({
      id,
      name,
      journalId: 5,
      journalCode: 'DV',
      periodicity: 1,
      nextDate: '2027-01-31',
      endDate: null,
      description: null,
      isActive: true,
      lines: [
        { accountId: 11, side: 1, amountRon: '10.00' },
        { accountId: 12, side: 2, amountRon: '10.00' },
      ],
      rowVersion: 'A',
    });
    const { client } = showScreen(<RecurringEntriesPage />, {
      reads: { ...books, '/api/finance/recurring-entries': [template(1, 'Chirie'), template(2, 'Asigurare')] },
      permissions: ['Fin.ManualEntry.Create'],
    });
    fireEvent.click(await screen.findByText('Chirie'));
    const name = await screen.findByLabelText(t('rec.name'));
    await expectClean();
    type(name, 'Chirie sediu');
    await expectDirty();
    fireEvent.click(screen.getByText('Asigurare'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('rec.name'))).toHaveValue('Chirie sediu');
    changeReads({
      '/api/finance/gl-accounts': () => {
        throw new Error('Fără rețea');
      },
    });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByLabelText(t('rec.name'))).toHaveValue('Chirie sediu');
    await expectSaveCycle(() => press(t('common.save')));
  });
});

describe('confirmările de sold', () => {
  const confirmation = (id: number, partnerName: string) => ({
    id,
    batchId: 1,
    partnerName,
    role: 1,
    number: `CS-${String(id)}`,
    asOfDate: '2026-12-31',
    ourBalance: '100.00',
    status: 1,
    isResolved: false,
    rowVersion: 'A',
  });
  const show = async () => {
    showScreen(<BalanceConfirmationsPage />, {
      reads: {
        '/api/finance/balance-confirmations': (init: { params: { query: { batchId?: number } } }) => {
          const batch = (id: number) => ({
            id,
            number: `L${String(id)}`,
            asOfDate: '2026-12-31',
            minBalance: '1.00',
            total: 2,
            confirmed: 0,
            contested: 0,
            unanswered: 2,
          });
          const batches = [batch(1), batch(2)];
          return init.params.query.batchId === 2
            ? new Promise((resolve) => setTimeout(() => resolve({ batches, items: [{ ...confirmation(8, 'Partener 8'), batchId: 2 }] }), 60))
            : { batches, items: [confirmation(1, 'Partener 1'), confirmation(2, 'Partener 2')] };
        },
      },
      permissions: ['Fin.BalanceConfirmation.Manage'],
      writes: { '/api/finance/balance-confirmations': 1 },
    });
    await screen.findByLabelText(t('conf.note'));
  };

  it('răspunsul în curs de completare cere confirmare la altă confirmare', async () => {
    await show();
    await expectClean();
    type(screen.getByLabelText(t('conf.note')), 'Factură lipsă');
    await expectDirty();
    fireEvent.click(screen.getByText('Partener 2'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('conf.note'))).toHaveValue('Factură lipsă');
    await expectSaveCycle(() => press(t('conf.save')));
  });

  it('alt lot întreabă; „Renunț” închide răspunsul lotului dinainte', async () => {
    await show();
    type(screen.getByLabelText(t('conf.note')), 'Factură lipsă');
    await expectDirty();
    const batch = screen.getByLabelText(t('conf.batch'));
    type(batch, '2');
    await answerLeave(false);
    expect(batch).toHaveValue('1');
    expect(screen.getByLabelText(t('conf.note'))).toHaveValue('Factură lipsă');
    type(batch, '2');
    await answerLeave(true);
    expect(screen.queryByDisplayValue('Factură lipsă')).toBeNull();
    expect((await screen.findAllByText('Partener 8')).length).toBeGreaterThan(0);
    await expectClean();
  });

  it('dublul clic pe „Generează” trimite un singur lot', async () => {
    await show();
    press(t('conf.newBatch'));
    const generate = screen.getByRole('button', { name: t('conf.generate') });
    fireEvent.click(generate);
    fireEvent.click(generate);
    await waitFor(() => expect(screen.queryByRole('button', { name: t('conf.generate') })).toBeNull());
    expect(writes).toHaveLength(1);
  });

  it('lotul nou', async () => {
    await show();
    press(t('conf.newBatch'));
    type(screen.getByLabelText(t('conf.minBalance')), '700');
    // Formularul stă deasupra listei: altă confirmare nu îl închide, deci nu întreabă.
    fireEvent.click(screen.getByText('Partener 2'));
    await act(async () => Promise.resolve());
    noQuestion();
    expect(screen.getByLabelText(t('conf.minBalance'))).toHaveValue('700');
    await expectSaveCycle(() => press(t('conf.generate')));
  });
});

describe('coada de contare', () => {
  const item = (id: number) => ({
    id,
    eventType: 'Sales.Invoice',
    sourceDocumentNumber: `FF-${String(id)}`,
    accountingDate: '2026-12-10',
    reason: 1,
    details: '',
    attempts: 1,
    rowVersion: 'A',
    missingRole: 'CLIENTI',
  });

  it('contul ales pentru rolul lipsă', async () => {
    showScreen(<PostingQueuePage />, {
      reads: { ...books, '/api/finance/posting-queue': [item(1), item(2)], '/api/finance/posting-queue/in-transit': { count: 0, oldestAt: null } },
      permissions: ['Fin.Account.Manage', 'Fin.Posting.Retry'],
      writes: { '/api/finance/posting-queue/retry': { posted: 1, stillQueued: 0 } },
    });
    fireEvent.click(await screen.findByText('FF-1'));
    await waitFor(() => expect(document.querySelectorAll('datalist option')).toHaveLength(2));
    type(screen.getByLabelText(t('entry.account')), '401');
    await expectDirty();
    fireEvent.click(screen.getByText('FF-2'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('entry.account'))).toHaveValue('401');
    await expectSaveCycle(() => press(t('queue.saveRoleRetry', { count: 2 })));
  });
});

import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { changeReads, expectClean, expectDirty, failWrites, showScreen, writes } from '../testing/formHarness';
import { BankReconcilePage } from './BankReconcilePage';

// „OP nou” din linia de extras (F2 4.2a, R245): factura se alege din cele deschise ale furnizorului, ca plata s-o stingă și ca refuzul s-o recunoască.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null, VariantPicker: () => null }));

afterEach(() => unsavedChanges.clear());

const line = {
  id: 1,
  lineNumber: 1,
  bookingDate: '2026-12-10',
  amount: '-100.00',
  currencyCode: 'RON',
  bankReference: 'BR-1',
  counterpartyName: 'Furnizor',
  remittanceInfo: 'plata FF-9',
  matchStatus: 1,
  suggestionCount: 0,
  rowVersion: 'A',
  partnerId: 5,
  partnerName: 'Furnizor',
  suggestions: [],
  parts: [],
};
const invoice = (id: number, documentNo: string, supplierDocNo: string | null = null) => ({
  openItemId: id,
  role: 2,
  kind: 1,
  documentNo,
  supplierDocNo,
  documentDate: '2026-12-01',
  dueDate: '2026-12-20',
  nextDueDate: '2026-12-20',
  currencyCode: 'RON',
  amount: '-100.00',
  openAmount: '-100.00',
  isDisputed: false,
  rowVersion: 'A',
});
const reconciliation = (shown: object) => ({
  treasuryAccountId: 1,
  accountCode: 'BCR',
  currencyCode: 'RON',
  statementBalance: '0.00',
  unconfirmedAmount: '0.00',
  bookBalance: '0.00',
  openLineCount: 1,
  lines: [shown],
  unconfirmedOrders: [],
  operationTypes: [{ id: 8, code: 'PLATA-FURNIZOR', name: 'Plată furnizor', direction: 2, requiresPartner: true, requiresCounterAccount: false }],
  accounts: [],
});
const linePath = '/api/finance/bank-statement-lines/{id}';
const itemsPath = '/api/finance/partners/{partnerId}/open-items';
const rights = ['Fin.BankStatement.Reconcile', 'Fin.BankStatement.Validate', 'Fin.PaymentOrder.Create', 'Fin.PaymentOrder.Validate'];
const accountPath = '/api/finance/bank-reconciliation/{accountId}';
const createPath = '/api/finance/bank-statement-lines/{id}/payment-order';
const show = (items: unknown = [invoice(9, 'FF-9'), invoice(10, 'FF-10')], permissions = rights, answer?: () => unknown) =>
  showScreen(<BankReconcilePage />, {
    reads: {
      '/api/finance/bank-accounts': [{ id: 1, code: 'BCR', name: 'BCR', kind: 1, currencyCode: 'RON', isActive: true }],
      [accountPath]: reconciliation(line),
      [linePath]: line,
      [itemsPath]: items,
    },
    permissions,
    writes: answer === undefined ? {} : { [createPath]: answer },
  });
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const openForm = async () => {
  fireEvent.click(await screen.findByRole('button', { name: t('bank.newOrder') }));
  await screen.findByRole('option', { name: /FF-9/ });
};
const sentRef = () => (writes[0]?.body as { lines: { settlementRef: string }[] }).lines.map((l) => l.settlementRef);

describe('„OP nou” din linia de extras', () => {
  it('trimite factura aleasă din listă, iar după salvare revine la linie', async () => {
    show();
    await openForm();
    await expectClean();
    fireEvent.change(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') }), { target: { value: 'OI:9' } });
    await expectDirty();
    expect(screen.queryByLabelText(t('bank.newOrder.number'))).toBeNull();
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sentRef()).toEqual(['OI:9']);
    expect(await screen.findByRole('button', { name: t('bank.newOrder') })).toBeInTheDocument();
    await expectClean();
  });

  it.each([
    ['numărul scris al unei facturi din listă pleacă drept factura ei', 'ff-9', 'OI:9'],
    ['numărul unei facturi încă neînregistrate pleacă cum s-a scris', ' FF-77 ', 'FF-77'],
    ['mai multe numere de facturi din listă pleacă drept facturile lor, în ordinea scrisă', 'FF 10; ff-9, FF-10,', 'OI:10,OI:9'],
    ['un număr neînregistrat printre celelalte lasă textul cum s-a scris', 'FF-9, FF-77', 'FF-9, FF-77'],
  ])('%s', async (_name, number, sent) => {
    show();
    await openForm();
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: number } });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sentRef()).toEqual([sent]);
  });

  it('numărul furnizorului, altul decât cel intern, se vede în listă și se recunoaște la scriere', async () => {
    show([invoice(9, 'FF-000012', 'TR 77')]);
    fireEvent.click(await screen.findByRole('button', { name: t('bank.newOrder') }));
    expect(await screen.findByRole('option', { name: /^TR 77 \(FF-000012\)/ })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: 'tr-77' } });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sentRef()).toEqual(['OI:9']);
  });

  it('numărul potrivit cu mai multe facturi nu se ghicește: mesajul îl numește numai pe el, iar cel intern îl lămurește', async () => {
    show([invoice(9, 'FF-9', '77'), invoice(10, 'FF-10', '7/7')]);
    await openForm();
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: ' 77 ' } });
    press(t('bank.newOrder.create'));
    expect(await screen.findByText(t('bank.newOrder.ambiguous', { number: '77' }))).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: 'FF-9, 77' } });
    press(t('bank.newOrder.create'));
    // Celalalt numar nu e pomenit: singur nu are nimic nelamurit.
    expect(await screen.findByText(t('bank.newOrder.ambiguous', { number: '77' }))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: 'FF-9, FF-10' } });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sentRef()).toEqual(['OI:9,OI:10']);
  });

  it('mai multe facturi decât încap într-o linie de ordin sunt oprite în ecran, cu ce e de făcut', async () => {
    const many = Array.from({ length: 12 }, (_, index) => invoice(54321 + index, index === 0 ? 'FF-9' : `FF-1${String(index)}`));
    show(many);
    await openForm();
    // 11 referinte de cate 8 caractere, cu virgulele dintre ele, tin 98; a douasprezecea nu mai incape.
    const numbers = many.map((i) => i.documentNo);
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: numbers.join(',') } });
    press(t('bank.newOrder.create'));
    expect(await screen.findByText(t('bank.newOrder.tooMany'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: numbers.slice(0, 11).join(',') } });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sentRef()[0]).toHaveLength(98);
  });

  it.each(rights)('fără dreptul %s, cerut de server, butonul nu apare', async (right) => {
    show(
      undefined,
      rights.filter((r) => r !== right),
    );
    expect(await screen.findByText(/plata FF-9/, { selector: 'p' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('bank.newOrder') })).toBeNull();
  });

  it.each([
    ['neprimită în SPV', 'FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED', 'cash.confirmWarning', { confirmAnafInactive: false, confirmWarnings: true }],
    ['în litigiu', 'FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED', 'cash.confirmWarning', { confirmAnafInactive: false, confirmWarnings: true }],
    [
      'a unui furnizor inactiv la ANAF',
      'FIN_PAYMENT_ORDER_ANAF_INACTIVE_UNCONFIRMED',
      'order.confirmAnaf',
      { confirmAnafInactive: true, confirmWarnings: false },
    ],
  ] as const)('plata unei facturi %s se face după confirmare', async (_name, code, question, sent) => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    show(undefined, rights, () => {
      const body = writes.at(-1)?.body as { confirmAnafInactive: boolean; confirmWarnings: boolean };
      if (!body.confirmAnafInactive && !body.confirmWarnings) throw new ApiError(409, { detail: 'De confirmat.', code });
      return { id: 900, rowVersion: 'NOU' };
    });
    await openForm();
    fireEvent.change(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') }), { target: { value: 'OI:9' } });
    press(t('bank.newOrder.create'));
    // Fara acord ramane refuzul, cu alegerea pe loc.
    expect(await screen.findByText('De confirmat.')).toBeInTheDocument();
    expect(writes).toHaveLength(1);
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(3));
    expect(confirm).toHaveBeenLastCalledWith(`De confirmat.\n\n${t(question)}`);
    expect(writes.at(-1)?.body).toMatchObject(sent);
    expect(await screen.findByRole('button', { name: t('bank.newOrder') })).toBeInTheDocument();
    confirm.mockRestore();
  });

  it('fără factură cere una, iar cât lista nu e citită nu se poate crea nimic', async () => {
    let release: (items: unknown) => void = () => undefined;
    show(() => new Promise((resolve) => (release = resolve)));
    fireEvent.click(await screen.findByRole('button', { name: t('bank.newOrder') }));
    fireEvent.change(await screen.findByLabelText(t('bank.newOrder.number')), { target: { value: 'FF-9' } });
    expect(screen.getByRole('button', { name: t('bank.newOrder.create') })).toBeDisabled();
    await act(async () => {
      release([invoice(9, 'FF-9')]);
      await Promise.resolve();
    });
    await waitFor(() => expect(screen.getByRole('button', { name: t('bank.newOrder.create') })).toBeEnabled());
    fireEvent.change(screen.getByLabelText(t('bank.newOrder.number')), { target: { value: ' ' } });
    press(t('bank.newOrder.create'));
    expect(await screen.findByText(t('bank.newOrder.missing'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('refuzul păstrează alegerea; „Anulează” revine la linie fără să întrebe și fără mesajul vechi', async () => {
    show();
    await openForm();
    fireEvent.change(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') }), { target: { value: 'OI:10' } });
    failWrites(true);
    press(t('bank.newOrder.create'));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') })).toHaveValue('OI:10');
    press(t('common.cancel'));
    expect(await screen.findByRole('button', { name: t('bank.newOrder') })).toBeInTheDocument();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    await expectClean();
  });

  it('factura stinsă între timp de un coleg rămâne aleasă cu numărul ei, nu cu referința internă, iar alta se poate alege', async () => {
    show([invoice(9, 'FF-000012', 'TR 77'), invoice(10, 'FF-10')]);
    fireEvent.click(await screen.findByRole('button', { name: t('bank.newOrder') }));
    await screen.findByRole('option', { name: /^TR 77/ });
    const choice = screen.getByRole('combobox', { name: t('bank.newOrder.invoice') });
    fireEvent.change(choice, { target: { value: 'OI:9' } });
    failWrites(true);
    changeReads({ [itemsPath]: [invoice(10, 'FF-10')] });
    press(t('bank.newOrder.create'));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('option', { name: 'TR 77 (FF-000012)' })).toHaveValue('OI:9'));
    expect(choice).toHaveValue('OI:9');
    await expectDirty();

    failWrites(false);
    fireEvent.change(choice, { target: { value: 'OI:10' } });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect((writes[1]?.body as { lines: { settlementRef: string }[] }).lines[0]?.settlementRef).toBe('OI:10');
  });

  it('refuzul se vede și când linia a fost explicată între timp de altcineva', async () => {
    show();
    await openForm();
    fireEvent.change(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') }), { target: { value: 'OI:10' } });
    failWrites(true);
    const explained = { ...line, matchStatus: 3, rowVersion: 'B', parts: [{ operationTypeId: 8, amount: '-100.00' }] };
    changeReads({ [linePath]: explained, [accountPath]: reconciliation(explained) });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('bank.newOrder.create') })).toBeNull());
    expect(screen.getByText('Refuzat de server.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('bank.newOrder') })).toBeNull();
    // Si lista din stanga o arata explicata: se poate bifa pentru validare.
    expect(screen.getByRole('checkbox', { name: t('bank.select') })).toBeEnabled();
    await expectClean();

    // Partile scoase fac linia din nou nepotrivita: mesajul vechi pleaca la salvarea reusita, iar formularul nu se redeschide singur.
    failWrites(false);
    changeReads({ [linePath]: { ...line, rowVersion: 'C' }, [accountPath]: reconciliation({ ...line, rowVersion: 'C' }) });
    press(t('bank.removePart'));
    press(t('bank.saveExplanation'));
    expect(await screen.findByRole('button', { name: t('bank.newOrder') })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('bank.newOrder.create') })).toBeNull();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
  });

  it('un ordin nou începe fără refuzul celui dinainte', async () => {
    const { client } = show();
    await openForm();
    fireEvent.change(screen.getByRole('combobox', { name: t('bank.newOrder.invoice') }), { target: { value: 'OI:10' } });
    failWrites(true);
    const explained = { ...line, matchStatus: 3, rowVersion: 'B', parts: [{ operationTypeId: 8, amount: '-100.00' }] };
    changeReads({ [linePath]: explained, [accountPath]: reconciliation(explained) });
    press(t('bank.newOrder.create'));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('bank.newOrder.create') })).toBeNull());

    // Tot un coleg scoate partile: linia primeste iar un ordin, fara nicio scriere de aici care sa fi sters mesajul.
    changeReads({ [linePath]: { ...line, rowVersion: 'C' }, [accountPath]: reconciliation({ ...line, rowVersion: 'C' }) });
    await act(() => client.invalidateQueries());
    expect(await screen.findByRole('button', { name: t('bank.newOrder') })).toBeInTheDocument();
    expect(screen.getByText('Refuzat de server.')).toBeInTheDocument();
    await openForm();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
  });
});

describe('părțile unei linii de încasare', () => {
  it('ștergerea unei părți lasă celeilalte factura ei, cu numărul, chiar dacă nu mai e în listă', async () => {
    const incoming = { ...line, amount: '100.00' };
    const customer = (id: number, documentNo: string) => ({ ...invoice(id, documentNo), role: 1, amount: '100.00', openAmount: '100.00' });
    const receipt = { id: 9, code: 'INCASARE-CLIENT', name: 'Încasare client', direction: 1, requiresPartner: true, requiresCounterAccount: false };
    const { client } = showScreen(<BankReconcilePage />, {
      reads: {
        '/api/finance/bank-accounts': [{ id: 1, code: 'BCR', name: 'BCR', kind: 1, currencyCode: 'RON', isActive: true }],
        [accountPath]: { ...reconciliation(incoming), operationTypes: [receipt] },
        [linePath]: incoming,
        [itemsPath]: [customer(9, 'FV-9'), customer(10, 'FV-10')],
      },
      permissions: rights,
    });
    const add = await screen.findByRole('button', { name: t('bank.newPart') });
    fireEvent.click(add);
    fireEvent.click(add);
    await waitFor(() => expect(screen.getAllByRole('option', { name: /^FV-10 · rest/ })).toHaveLength(2));
    const pickers = () => screen.getAllByRole('combobox', { name: t('order.col.invoice') });
    fireEvent.change(pickers()[0] as HTMLElement, { target: { value: 'OI:9' } });
    fireEvent.change(pickers()[1] as HTMLElement, { target: { value: 'OI:10' } });

    // Între timp, facturile se sting; rămâne numai numărul văzut la alegere.
    changeReads({ [itemsPath]: [] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getByRole('option', { name: 'FV-9' })).toHaveValue('OI:9'));
    fireEvent.click(screen.getAllByRole('button', { name: t('bank.removePart') })[0] as HTMLElement);

    expect(pickers()).toHaveLength(1);
    expect(pickers()[0]).toHaveValue('OI:10');
    expect(screen.getByRole('option', { name: 'FV-10' })).toHaveValue('OI:10');
    expect(screen.queryByRole('option', { name: /OI:/ })).toBeNull();

    // O parte adăugată după ștergere începe goală, fără factura celei dinainte.
    fireEvent.click(add);
    expect(pickers()[1]).toHaveValue('');
    expect(screen.queryByRole('option', { name: 'FV-9' })).toBeNull();
  });
});

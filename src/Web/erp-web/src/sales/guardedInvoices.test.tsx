import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { ambiguousNumberMessage } from '../format/typedNumber';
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
  itemReads,
  noQuestion,
  refusedRow,
  notifierMock,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { PriceDifferencePage, ValueCreditPage } from './CreditNotesPages';
import { InvoicePage, NewInvoicePage } from './InvoicesPages';
import { EditProformaPage, NewProformaPage, ProformaPage } from './ProformasPages';

// Facturile, notele de credit și proformele nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../purchasing/DocumentTrailPanel', () => ({ DocumentTrailPanel: () => null }));
vi.mock('../inventory/LotPickers', () => {
  type Pick = { id: number; name: string; label: string; itemId: number } | undefined;
  const picker = (label: string) =>
    function Picker({ value, onChange }: { readonly value: { id: number } | undefined; readonly onChange: (v: Pick) => void }) {
      return (
        <input
          aria-label={label}
          value={value?.id ?? ''}
          onChange={(e) =>
            onChange(
              e.target.value === ''
                ? undefined
                : { id: Number(e.target.value), name: `Client ${e.target.value}`, label: `Articol ${e.target.value}`, itemId: 30 },
            )
          }
        />
      );
    };
  return { PartnerPicker: picker('client'), VariantPicker: picker('articol') };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const button = (name: string, within_: { getByRole: typeof screen.getByRole } = screen) => within_.getByRole('button', { name });
const press = (name: string) => {
  fireEvent.click(button(name));
};
const sent = () => writes.map((w) => w.call);
const heading = () => screen.findByRole('heading', { name: 'Alt ecran' });
/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};

const me = {
  userId: 1,
  companyId: 1,
  modules: [],
  permissions: [
    'Sales.Invoice.Edit',
    'Sales.Invoice.Validate',
    'Sales.Credit.Edit',
    'Sales.EInvoice.View',
    'Sales.EInvoice.Resubmit',
    'Sales.EInvoice.Correct',
    'Sales.Proforma.Edit',
    'Sales.Proforma.Issue',
    'Sales.Proforma.Cancel',
  ],
};
const reasons = [
  { id: 4, code: 'M4', name: 'Preț greșit', isActive: true, reasonKind: 4 },
  { id: 6, code: 'M6', name: 'Excepție de preț', isActive: true, reasonKind: 6 },
];
const invoiceRow = (id: number) => ({
  id,
  number: `FV-${id}`,
  docDate: '2026-12-01',
  partnerId: 7,
  partnerName: 'Client 7',
  status: 3,
  isReversal: false,
  invoiceKind: 1,
  currencyCode: 'RON',
  netAmount: '100.00',
  totalAmount: '121.00',
  amountDue: '121.00',
  eInvoiceStatus: 0,
});
const invoice = (header: object = {}) => ({
  header: {
    ...invoiceRow(1),
    transactionCode: 'FV-MAN',
    rowVersion: 'A',
    vatAmount: '21.00',
    advanceSettledAmount: '0.00',
    creditedAmount: '0.00',
    buyerReference: 'REF',
    emailTo: 'a@b.ro',
    ...header,
  },
  lines: [
    { id: 11, lineNo: 1, qty: '2', qtyBase: '2', unitPrice: '50.00', uomCode: 'BUC', sourceKind: 5, itemVariantId: 3, vatPercent: '21', netAmount: '100' },
  ],
  vat: [],
  dueDates: [],
});
const pricing = {
  state: { priceApprovalLevel: null, rowVersion: 'A' },
  exceptions: [{ lineNo: 1, kind: 1, value: '1', limit: '2', requiredLevel: 0 }],
  discounts: [],
  lines: [],
  canViewCost: false,
};
const base = {
  ...itemReads,
  '/api/core/me': me,
  '/api/sales/nomenclatures/{kind}': reasons,
  '/api/sales/invoices/{id}/pricing': { ...pricing, exceptions: [] },
};

describe('factura nouă', () => {
  const at = '/vanzari/facturi/nou?tx=5';
  const open = () => showScreen(<NewInvoicePage />, { reads: base, path: '/vanzari/facturi/nou', at });

  it('curată la deschidere, păzită după prima editare, liberă după salvare', async () => {
    const { router } = open();
    const qty = await screen.findByLabelText(t('sales.doc.col.qty'));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
    type(qty, '2');
    await expectDirty();
    type(screen.getByLabelText('client'), '7');
    type(screen.getByLabelText('articol'), '3');
    await waitFor(() => expect(screen.getByLabelText('UM')).toHaveValue('1'));
    await expectSaveCycle(() => press(t('common.save')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi/900');
    noQuestion();
  });

  it('linia greșită e explicată cu ce are pe ea: articolul, UM-ul și cantitatea, iar la mijloace fixe fișa și prețul', async () => {
    const { unmount } = open();
    fireEvent.click(await screen.findByRole('button', { name: t('common.save') }));
    expect(screen.getByText(t('sales.dn.err.lines'))).toBeInTheDocument();
    unmount();
    showScreen(<NewInvoicePage />, { reads: base, path: '/vanzari/facturi/nou', at: `${at}&mf=1` });
    fireEvent.click(await screen.findByRole('button', { name: t('common.save') }));
    expect(screen.getByText(t('sales.inv.err.assetLines'))).toBeInTheDocument();
    expect(screen.queryByText(t('sales.dn.err.lines'))).toBeNull();
    expect(writes).toEqual([]);
  });

  it('„Anulează” pleacă fără întrebare, altă plecare întreabă', async () => {
    const { router } = open();
    type(await screen.findByLabelText(t('sales.doc.col.qty')), '2');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(screen.getByLabelText(t('sales.doc.col.qty'))).toHaveValue('2');
    press(t('common.cancel'));
    await heading();
    noQuestion();
    expect(router.state.location.pathname).toBe('/vanzari/facturi');
  });

  it('recitirea eșuată a gestiunilor nu ia formularul', async () => {
    const { client } = showScreen(<NewInvoicePage />, {
      reads: { ...base, '/api/inventory/warehouses': { warehouses: [{ id: 2, code: 'G1', name: 'Depozit', isActive: true, isBlocked: false, kind: 1 }] } },
      path: '/vanzari/facturi/nou',
      at: `${at}&livrare=1`,
    });
    type(await screen.findByLabelText(t('sales.doc.col.qty')), '2');
    changeReads({ '/api/inventory/warehouses': unreachable });
    await act(() => client.invalidateQueries());
    expect(screen.getByLabelText(t('sales.doc.col.qty'))).toHaveValue('2');
    await expectDirty();
  });
});

describe('factura în ciornă', () => {
  const advances = [{ advanceInvoiceId: 21, number: 'AV-21', docDate: '2026-11-01', currencyCode: 'RON', openBase: '50.00', base: '50.00', vatPercent: '21' }];
  const reads = {
    ...base,
    '/api/sales/invoices/{id}': invoice({ status: 1 }),
    '/api/sales/partners/{partnerId}/open-advances': advances,
    '/api/sales/invoices/{id}/pricing': pricing,
  };
  const settle = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<InvoicePage />, { reads, writes: answers, path: '/vanzari/facturi/:id', at: '/vanzari/facturi/1' });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.inv.settle') }));
    await screen.findByRole('checkbox', { name: 'AV-21' });
    return view;
  };
  const save = () => {
    const [, submit] = screen.getAllByRole('button', { name: t('sales.inv.settle') });
    fireEvent.click(submit as HTMLElement);
  };

  it('avansurile bifate rămân nesalvate până la regularizarea reușită', async () => {
    await settle();
    await expectClean();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectSaveCycle(save);
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'AV-21' })).toBeNull());
    expect(writes.at(-1)?.body).toMatchObject({ advances: [{ advanceInvoiceId: 21 }], rowVersion: 'A' });
  });

  it('validarea și ștergerea întreabă; „Rămân” nu trimite nimic, „Renunț” continuă', async () => {
    await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectDirty();
    press(t('sales.doc.delete'));
    await answerLeave(false);
    press(t('sales.inv.validate'));
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(screen.getByRole('checkbox', { name: 'AV-21' })).toBeChecked();
    press(t('sales.inv.validate'));
    await answerLeave(true);
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/invoices/{id}/validate']));
  });

  it('ștergerea acceptată cu „Renunț” duce la listă', async () => {
    const { router } = await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectDirty();
    press(t('sales.doc.delete'));
    await answerLeave(true);
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi');
    expect(sent()).toEqual(['POST /api/sales/invoices/{id}/delete']);
  });

  it('ștergerea cu răspuns întârziat duce la listă fără a doua întrebare: factura nu mai există', async () => {
    const { gate, open } = held();
    const { router } = await settle({ '/api/sales/invoices/{id}/delete': () => gate });
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectDirty();
    press(t('sales.doc.delete'));
    await answerLeave(true);
    await expectLockedUntil(open);
    noQuestion();
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi');
  });

  it('regularizarea nu întreabă: justificarea începută rămâne pe ecran și e tot păzită', async () => {
    await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    type(await screen.findByLabelText(t('field.notes')), 'discount de campanie');
    await expectDirty();
    changeReads({ '/api/sales/invoices/{id}': invoice({ status: 1, rowVersion: 'B' }) });
    save();
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/invoices/{id}/settle-advances']));
    noQuestion();
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'AV-21' })).toBeNull());
    expect(screen.getByLabelText(t('field.notes'))).toHaveValue('discount de campanie');
    await expectDirty();
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ note: 'discount de campanie', rowVersion: 'B' }));
  });

  it('după o justificare nerecitită, nota scrisă rămâne la recitirea reușită; acțiunile pleacă cu versiunea nouă', async () => {
    const { client } = await settle();
    const note = () => screen.getByLabelText(t('field.notes'));
    type(await screen.findByLabelText(t('field.notes')), 'prima');
    changeReads({ '/api/sales/invoices/{id}': unreachable, '/api/sales/invoices/{id}/pricing': unreachable });
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(note()).toHaveValue(''));
    await expectClean();
    type(note(), 'a doua');
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => w.body)).toMatchObject([
      { note: 'prima', rowVersion: 'A' },
      { note: 'a doua', rowVersion: 'NOU' },
    ]);
    await waitFor(() => expect(note()).toHaveValue(''));
    type(note(), 'a treia');
    changeReads({ '/api/sales/invoices/{id}': invoice({ status: 1, rowVersion: 'B' }), '/api/sales/invoices/{id}/pricing': pricing });
    await rereadAll(client);
    expect(note()).toHaveValue('a treia');
    await expectDirty();
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ note: 'a treia', rowVersion: 'B' }));
  });

  it('după o justificare nerecitită, validarea pleacă cu versiunea întoarsă de ea', async () => {
    await settle({ '/api/sales/invoices/{id}/validate': { id: 1, rowVersion: 'NOU2', warnings: [] } });
    type(await screen.findByLabelText(t('field.notes')), 'prima');
    changeReads({ '/api/sales/invoices/{id}': unreachable });
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(screen.getByLabelText(t('field.notes'))).toHaveValue(''));
    await waitFor(() => expect(screen.getByRole('button', { name: t('sales.inv.validate') })).toBeEnabled());
    press(t('sales.inv.validate'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { rowVersion: 'NOU' }]);
  });

  it('justificarea salvată schimbă versiunea facturii și lasă avansurile bifate, încă păzite', async () => {
    await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    type(await screen.findByLabelText(t('field.notes')), 'discount');
    changeReads({ '/api/sales/invoices/{id}': invoice({ status: 1, rowVersion: 'B' }) });
    press(t('sales.px.saveJustify'));
    await waitFor(() => expect(screen.getByLabelText(t('field.notes'))).toHaveValue(''));
    expect(screen.getByRole('checkbox', { name: 'AV-21' })).toBeChecked();
    await expectDirty();
    save();
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'B' });
  });

  it('validarea refuzată după „Renunț”: ce s-a scris nu mai apare ca nesalvat', async () => {
    await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    type(await screen.findByLabelText(t('field.notes')), 'campanie');
    failWrites(true);
    press(t('sales.inv.validate'));
    await answerLeave(true);
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/invoices/{id}/validate']));
    expect(screen.queryByRole('checkbox', { name: 'AV-21' })).toBeNull();
    expect(screen.getByLabelText(t('field.notes'))).toHaveValue('');
    await expectClean();
  });

  it('avansul bifat și închis între timp de altcineva nu se mai trimite; rămas fără bife, ecranul cere altă alegere', async () => {
    const { client } = await settle();
    const other = { ...advances[0], advanceInvoiceId: 22, number: 'AV-22' };
    const path = '/api/sales/partners/{partnerId}/open-advances';
    changeReads({ [path]: [...advances, other] });
    await rereadAll(client);
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectDirty();
    changeReads({ [path]: [other] });
    await rereadAll(client);
    expect(screen.getByText(t('sales.adv.gone'))).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: t('sales.inv.settle') })[1]).toBeDisabled();
    await expectClean();
    changeReads({ [path]: [...advances, other] });
    await rereadAll(client);
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-22' }));
    changeReads({ [path]: [other] });
    await rereadAll(client);
    expect(screen.queryByText(t('sales.adv.gone'))).toBeNull();
    save();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ advances: [{ advanceInvoiceId: 22 }] }));
    expect((writes.at(-1)?.body as { advances: unknown[] }).advances).toHaveLength(1);
  });

  it('avansurile bifate pe o factură nu trec pe alta', async () => {
    const { router } = await settle();
    fireEvent.click(screen.getByRole('checkbox', { name: 'AV-21' }));
    await expectDirty();
    changeReads({ '/api/sales/invoices/{id}': invoice({ id: 2, status: 1, rowVersion: 'C' }) });
    act(() => void router.navigate('/vanzari/facturi/2'));
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'AV-21' })).toBeNull());
    await screen.findByRole('button', { name: t('sales.inv.settle') });
    expect(screen.queryByRole('checkbox', { name: 'AV-21' })).toBeNull();
    await expectClean();
  });
});

describe('factura emisă', () => {
  const open = async (eInvoiceStatus: number) => {
    const reads = { ...base, '/api/sales/invoices/{id}': (init: { params: { path: { id: number } } }) => invoice({ id: init.params.path.id, eInvoiceStatus }) };
    const view = showScreen(<InvoicePage />, { reads, path: '/vanzari/facturi/:id', at: '/vanzari/facturi/1' });
    await screen.findByRole('button', { name: t('sales.inv.sendEmail') });
    return view;
  };
  const recipient = () => screen.getByLabelText(`${t('sales.doc.recipient')} *`);
  const reasonForm = (title: string) => within(screen.getByLabelText(`${title} *`).closest('.reason-form') as HTMLElement);

  it('după trimiterea nerecitită, stornarea începută rămâne la recitirea reușită', async () => {
    const { client } = await open(0);
    press(t('sales.inv.sendEmail'));
    type(recipient(), 'c@d.ro');
    changeReads({ '/api/sales/invoices/{id}': unreachable });
    press(t('sales.doc.send'));
    await waitFor(() => expect(screen.queryByLabelText(`${t('sales.doc.recipient')} *`)).toBeNull());
    press(t('sales.cn.reverse'));
    await screen.findByRole('option', { name: /M4/ });
    type(screen.getByLabelText(`${t('sales.cn.reverseReason')} *`), '4');
    changeReads({ '/api/sales/invoices/{id}': invoice({ emailTo: 'c@d.ro', emailedAt: '2026-12-02T10:00:00Z', rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.getByText(/c@d\.ro/)).toBeInTheDocument();
    expect(screen.getByLabelText(`${t('sales.cn.reverseReason')} *`)).toHaveValue('4');
    await expectDirty();
  });

  it('mesajele verificării ANAF sunt ale versiunii verificate: dispar după corecție', async () => {
    const card = { ...base, '/api/core/me': { ...me, modules: ['Integrations'] }, '/api/sales/invoices/{id}': invoice({ eInvoiceStatus: 4 }) };
    showScreen(<InvoicePage />, {
      reads: card,
      writes: { '/api/sales/invoices/{id}/e-invoice/anaf-validation': { isValid: false, messages: ['CIF greșit'] } },
      path: '/vanzari/facturi/:id',
      at: '/vanzari/facturi/1',
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.einv.anafValidate') }));
    expect(await screen.findByText('CIF greșit')).toBeInTheDocument();
    press(t('sales.einv.correct'));
    type(screen.getByLabelText(t('sales.inv.buyerReference')), 'REF-2');
    changeReads({ '/api/sales/invoices/{id}': invoice({ eInvoiceStatus: 1, buyerReference: 'REF-2', rowVersion: 'B' }) });
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.einv.correct') })[1] as HTMLElement);
    await waitFor(() => expect(screen.queryByText('CIF greșit')).toBeNull());
  });

  it('trimiterea pe email: adresa scrisă rămâne până la reușită', async () => {
    await open(0);
    press(t('sales.inv.sendEmail'));
    await expectClean();
    type(recipient(), 'c@d.ro');
    await expectSaveCycle(() => press(t('sales.doc.send')));
    await waitFor(() => expect(screen.queryByLabelText(`${t('sales.doc.recipient')} *`)).toBeNull());
  });

  it('stornarea: motivul rămâne până la reușită, apoi se deschide nota fără întrebare', async () => {
    const { router } = await open(0);
    press(t('sales.cn.reverse'));
    await screen.findByRole('option', { name: /M4/ });
    type(screen.getByLabelText(`${t('sales.cn.reverseReason')} *`), '4');
    await expectSaveCycle(() => {
      fireEvent.click(button(t('sales.cn.reverse'), reasonForm(t('sales.cn.reverseReason'))));
    });
    await waitFor(() => expect(router.state.location.pathname).toBe('/vanzari/facturi/900'));
    noQuestion();
  });

  it('stornarea cu refacturare deschide factura nouă fără întrebare', async () => {
    const { router } = await open(0);
    press(t('sales.cn.reverseAndReinvoice'));
    await screen.findByRole('option', { name: /M4/ });
    type(screen.getByLabelText(`${t('sales.cn.reinvoiceReason')} *`), '4');
    await expectDirty();
    fireEvent.click(button(t('sales.cn.reverseAndReinvoice'), reasonForm(t('sales.cn.reinvoiceReason'))));
    await waitFor(() => expect(router.state.location.pathname).not.toBe('/vanzari/facturi/1'));
    noQuestion();
    await expectClean();
  });

  it('alt formular de acțiune întreabă de cel început', async () => {
    await open(0);
    press(t('sales.inv.sendEmail'));
    type(recipient(), 'c@d.ro');
    await expectDirty();
    press(t('sales.inv.sendEmail'));
    noQuestion();
    press(t('sales.cn.reverse'));
    await answerLeave(false);
    expect(recipient()).toHaveValue('c@d.ro');
    press(t('sales.cn.reverse'));
    await answerLeave(true);
    await screen.findByLabelText(`${t('sales.cn.reverseReason')} *`);
    expect(screen.queryByLabelText(`${t('sales.doc.recipient')} *`)).toBeNull();
    await expectClean();
    type(screen.getByLabelText(`${t('sales.cn.reverseReason')} *`), '4');
    await expectDirty();
    press(t('sales.cn.reverseAndReinvoice'));
    await answerLeave(true);
    expect(await screen.findByLabelText(`${t('sales.cn.reinvoiceReason')} *`)).toHaveValue('');
  });

  it.each([
    { name: 'răspunsul ANAF', status: 2, action: 'sales.einv.response', field: `${t('sales.einv.uploadIndex')} *`, value: '777' },
    { name: 'corecția', status: 4, action: 'sales.einv.correct', field: t('sales.inv.buyerReference'), value: 'REF-2' },
  ] as const)('$name: alt formular de acțiune întreabă de ce s-a scris', async ({ status, action, field, value }) => {
    await open(status);
    press(t(action));
    if (status === 2) type(screen.getByLabelText(t('sales.einv.responseStatus')), '2');
    type(screen.getByLabelText(field), value);
    await expectDirty();
    press(t('sales.inv.sendEmail'));
    await answerLeave(false);
    expect(screen.getByLabelText(field)).toHaveValue(value);
    press(t('sales.inv.sendEmail'));
    await answerLeave(true);
    await waitFor(() => expect(recipient()).toBeInTheDocument());
    expect(screen.queryByLabelText(field)).toBeNull();
    await expectClean();
  });

  it('răspunsul ANAF: indexul scris rămâne până la reușită; „Anulează” nu întreabă', async () => {
    await open(2);
    press(t('sales.einv.response'));
    await expectClean();
    type(screen.getByLabelText(t('sales.einv.responseStatus')), '2');
    type(screen.getByLabelText(`${t('sales.einv.uploadIndex')} *`), '777');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
    press(t('sales.einv.response'));
    type(screen.getByLabelText(t('sales.einv.responseStatus')), '4');
    type(screen.getByLabelText(`${t('sales.einv.message')} *`), ' CIF greșit ');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toEqual({ invoiceId: 1, status: 4, uploadIndex: null, messages: ['CIF greșit'] });
    await waitFor(() => expect(screen.queryByLabelText(t('sales.einv.responseStatus'))).toBeNull());
  });

  it('corecția: referința rămâne până la reușită, iar retrimiterea întreabă de ea', async () => {
    await open(4);
    press(t('sales.einv.correct'));
    const reference = screen.getByLabelText(t('sales.inv.buyerReference'));
    expect(reference).toHaveValue('REF');
    await expectClean();
    type(reference, 'REF-2');
    await expectDirty();
    press(t('sales.einv.submit'));
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(reference).toHaveValue('REF-2');
    const save = () => {
      fireEvent.click(screen.getAllByRole('button', { name: t('sales.einv.correct') })[1] as HTMLElement);
    };
    await expectSaveCycle(save);
    expect(writes.at(-1)?.body).toMatchObject({ buyerReference: 'REF-2', rowVersion: 'A' });
  });

  it('retrimiterea acceptată cu „Renunț” pleacă', async () => {
    await open(4);
    press(t('sales.einv.correct'));
    type(screen.getByLabelText(t('sales.inv.buyerReference')), 'REF-2');
    await expectDirty();
    press(t('sales.einv.submit'));
    await answerLeave(true);
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/invoices/{id}/e-invoice/submit']));
    expect(screen.queryByLabelText(t('sales.inv.buyerReference'))).toBeNull();
    await expectClean();
  });

  it('cât se salvează răspunsul ANAF, cu recitirea lui, ecranul e blocat', async () => {
    await open(2);
    press(t('sales.einv.response'));
    type(screen.getByLabelText(t('sales.einv.responseStatus')), '2');
    type(screen.getByLabelText(`${t('sales.einv.uploadIndex')} *`), '777');
    const { gate, open: release } = held();
    changeReads({ '/api/sales/invoices/{id}': () => gate.then(() => invoice({ eInvoiceStatus: 2, rowVersion: 'B' })) });
    press(t('common.save'));
    await expectLockedUntil(release);
    await expectClean();
  });

  it('recitirea eșuată a facturii păstrează formularul', async () => {
    const { client } = await open(4);
    press(t('sales.einv.correct'));
    type(screen.getByLabelText(t('sales.inv.buyerReference')), 'REF-2');
    changeReads({ '/api/sales/invoices/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(screen.getByLabelText(t('sales.inv.buyerReference'))).toHaveValue('REF-2');
  });
});

describe('diferența de preț', () => {
  const open = () =>
    showScreen(<PriceDifferencePage />, {
      reads: { ...base, '/api/sales/invoices/{id}': invoice() },
      path: '/vanzari/facturi/:id/diferenta-pret',
      at: '/vanzari/facturi/1/diferenta-pret',
    });
  const difference = () => screen.findByLabelText(`${t('sales.cn.col.difference')} 1`);

  it('motivul și diferențele rămân până la crearea notei', async () => {
    const { router } = open();
    const input = await difference();
    await expectClean();
    type(input, '5');
    await expectDirty();
    type(input, '');
    await expectClean();
    type(input, '5');
    await screen.findByRole('option', { name: /M4/ });
    type(screen.getByRole('combobox'), '4');
    await expectSaveCycle(() => press(t('sales.cn.create')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi/900');
    noQuestion();
  });

  it('refuzul pe o linie spune numărul ei din coloana „#”, și când o linie dinainte nu e pe ecran sau e goală (R260)', async () => {
    const read = invoice();
    const [first] = read.lines;
    const lines = [
      { ...first, id: 101, lineNo: 1, unitPrice: '0' },
      { ...first, id: 102, lineNo: 2 },
      { ...first, id: 103, lineNo: 3 },
    ];
    showScreen(<PriceDifferencePage />, {
      reads: { ...base, '/api/sales/invoices/{id}': { ...read, lines } },
      path: '/vanzari/facturi/:id/diferenta-pret',
      at: '/vanzari/facturi/1/diferenta-pret',
      writes: {
        '/api/sales/invoices/{id}/price-difference': refusedRow({ 'lines[0].priceDifference': 'Linia 1: Diferența de preț trebuie să fie pozitivă.' }),
      },
    });
    type(await screen.findByLabelText(`${t('sales.cn.col.difference')} 3`), '1');
    await screen.findByRole('option', { name: /M4/ });
    type(screen.getByRole('combobox'), '4');
    press(t('sales.cn.create'));
    expect(await screen.findByText('Linia 3: Diferența de preț trebuie să fie pozitivă.')).toBeInTheDocument();
  });

  it('„Anulează” pleacă fără întrebare; recitirea eșuată păstrează diferența', async () => {
    const { client } = open();
    type(await difference(), '5');
    changeReads({ '/api/sales/invoices/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(await difference()).toHaveValue('5');
    press(t('common.cancel'));
    await heading();
    noQuestion();
  });
});

describe('reducerea pe valoare', () => {
  const reads = {
    ...base,
    '/api/sales/invoices': (init: { params: { query: { partnerId?: number } } }) => [invoiceRow(init.params.query.partnerId ?? 0)],
  };
  const open = async () => {
    const view = showScreen(<ValueCreditPage />, { reads, path: '/vanzari/note-credit/reducere' });
    await screen.findByRole('option', { name: /M4/ });
    await expectClean();
    type(screen.getByLabelText('client'), '7');
    fireEvent.click(await screen.findByRole('checkbox', { name: 'FV-7' }));
    await expectDirty();
    return view;
  };

  it('câmpurile și facturile bifate rămân până la crearea notei', async () => {
    const { router } = await open();
    type(screen.getByLabelText(`${t('sales.cn.netAmount')} *`), '10');
    type(screen.getByRole('combobox'), '4');
    await expectSaveCycle(() => press(t('sales.cn.create')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/facturi/900');
    noQuestion();
  });

  it('valoarea „1.500” nu creează nota: câmpul primește focusul, cu ambele scrieri', async () => {
    await open();
    const amount = screen.getByLabelText(`${t('sales.cn.netAmount')} *`);
    const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
    type(amount, '1.500');
    type(screen.getByRole('combobox'), '4');
    press(t('sales.cn.create'));
    await waitFor(() => expect(notify).toHaveBeenCalledWith(ambiguousNumberMessage('1.500'), 'error'));
    expect(document.activeElement).toBe(amount);
    expect(writes).toHaveLength(0);
    notify.mockRestore();
  });

  it('alt client întreabă de facturile bifate', async () => {
    await open();
    type(screen.getByLabelText('client'), '8');
    await answerLeave(false);
    expect(screen.getByLabelText('client')).toHaveValue('7');
    expect(screen.getByRole('checkbox', { name: 'FV-7' })).toBeChecked();
    type(screen.getByLabelText('client'), '8');
    await answerLeave(true);
    expect(await screen.findByRole('checkbox', { name: 'FV-8' })).not.toBeChecked();
    // Fără facturi bifate nu e nimic de pierdut.
    type(screen.getByLabelText('client'), '9');
    noQuestion();
  });

  it('cât se citesc facturile altui client, cele vechi nu se pot bifa', async () => {
    showScreen(<ValueCreditPage />, { reads, path: '/vanzari/note-credit/reducere' });
    type(await screen.findByLabelText('client'), '7');
    expect(await screen.findByRole('checkbox', { name: 'FV-7' })).toBeEnabled();
    const { gate, open: release } = held();
    changeReads({ '/api/sales/invoices': () => gate.then(() => [invoiceRow(8)]) });
    type(screen.getByLabelText('client'), '8');
    expect(await screen.findByRole('checkbox', { name: 'FV-7' })).toBeDisabled();
    await release();
    expect(await screen.findByRole('checkbox', { name: 'FV-8' })).toBeEnabled();
  });

  it('„Anulează” pleacă fără întrebare', async () => {
    await open();
    press(t('common.cancel'));
    await heading();
    noQuestion();
  });
});

describe('proforma', () => {
  const proforma = (header: object = {}) => ({
    header: {
      id: 1,
      number: 'PF-1',
      kind: 1,
      status: 1,
      docDate: '2026-12-01',
      dueDate: null,
      partnerId: 7,
      partnerName: 'Client 7',
      salesOrderId: null,
      salesQuoteId: null,
      advancePct: null,
      advanceAmount: null,
      currencyCode: 'RON',
      netAmount: '100',
      vatAmount: '21',
      totalAmount: '121',
      paidAmount: '0',
      email: 'a@b.ro',
      note: null,
      rowVersion: 'A',
      ...header,
    },
    lines: [
      {
        id: 5,
        lineNo: 1,
        itemVariantId: 3,
        itemId: 30,
        variantCode: 'X',
        uomId: 2,
        uomCode: 'CUT',
        description: 'Articol X',
        qty: '2',
        unitPrice: '50',
        vatPercent: '21',
        netAmount: '100',
      },
    ],
    payments: [],
  });
  const show = (header?: object) =>
    showScreen(<ProformaPage />, {
      reads: {
        ...base,
        '/api/sales/proformas/{id}': (init: { params: { path: { id: number } } }) => proforma({ id: init.params.path.id, ...header }),
        '/api/sales/proformas/{id}/pricing': pricing,
      },
      path: '/vanzari/proforme/:id',
      at: '/vanzari/proforme/1',
    });

  it('nouă: curată și după a doua randare a paginii, păzită după editare', async () => {
    const { router } = showScreen(<NewProformaPage />, { reads: base, path: '/vanzari/proforme/nou' });
    const note = await screen.findByLabelText(t('sales.pf.note'));
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
    type(note, 'urgent');
    type(screen.getByLabelText('client'), '7');
    type(screen.getByLabelText('articol'), '3');
    type(screen.getByLabelText(t('sales.doc.col.qty')), '1');
    type(screen.getByLabelText(t('sales.doc.col.price')), '9');
    await waitFor(() => expect(screen.getByLabelText('UM')).toHaveValue('1'));
    await expectSaveCycle(() => press(t('common.save')));
    await heading();
    expect(router.state.location.pathname).toBe('/vanzari/proforme/900');
  });

  it('la modificare, linia arată UM-ul salvat, din setul articolului ei, și pleacă cu el', async () => {
    showScreen(<EditProformaPage />, {
      reads: { ...base, '/api/sales/proformas/{id}': proforma() },
      path: '/vanzari/proforme/:id/editeaza',
      at: '/vanzari/proforme/1/editeaza',
    });
    type(await screen.findByLabelText(t('sales.doc.col.qty')), '4');
    await waitFor(() =>
      expect(
        within(screen.getByLabelText('UM'))
          .getAllByRole('option')
          .map((o) => o.textContent),
      ).toEqual(['BUC', 'CUT']),
    );
    expect(screen.getByLabelText('UM')).toHaveValue('2');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ lines: [{ itemVariantId: 3, uomId: 2, qty: '4' }] });
  });

  it('la modificare: recitirea fără schimbări nu e o modificare, cea eșuată păstrează formularul, „Anulează” nu întreabă', async () => {
    const { client } = showScreen(<EditProformaPage />, {
      reads: { ...base, '/api/sales/proformas/{id}': proforma() },
      path: '/vanzari/proforme/:id/editeaza',
      at: '/vanzari/proforme/1/editeaza',
    });
    const note = await screen.findByLabelText(t('sales.pf.note'));
    changeReads({ '/api/sales/proformas/{id}': proforma({ createdByName: 'Altcineva' }) });
    await act(() => client.invalidateQueries());
    // Datele recitite ajung pe ecran abia la următorul temporizator.
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
    expect(button(t('common.save'))).toBeDisabled();
    type(note, 'urgent');
    await expectDirty();
    changeReads({ '/api/sales/proformas/{id}': unreachable });
    await act(() => client.invalidateQueries());
    expect(screen.getByLabelText(t('sales.pf.note'))).toHaveValue('urgent');
    press(t('common.cancel'));
    await heading();
    noQuestion();
  });

  it('trimiterea începută: anularea întreabă înainte să-i ia locul', async () => {
    show({ status: 3 });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.doc.send') }));
    const recipient = screen.getByLabelText(`${t('sales.doc.recipient')} *`);
    type(recipient, 'c@d.ro');
    await expectDirty();
    press(t('sales.doc.cancel'));
    await answerLeave(false);
    expect(recipient).toHaveValue('c@d.ro');
    press(t('sales.doc.cancel'));
    await answerLeave(true);
    expect(await screen.findByLabelText(t('sales.pf.cancelNote'))).toBeInTheDocument();
    await expectClean();
  });

  it('adresa scrisă rămâne până la trimiterea reușită și nu trece pe altă proformă', async () => {
    const { router, client } = show({ status: 3 });
    client.setQueryData(['sales', 'docs', 'proforma', 2], proforma({ id: 2, status: 3, email: 'doi@b.ro' }));
    fireEvent.click(await screen.findByRole('button', { name: t('sales.doc.send') }));
    type(screen.getByLabelText(`${t('sales.doc.recipient')} *`), 'c@d.ro');
    await expectDirty();
    act(() => void router.navigate('/vanzari/proforme/2'));
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByLabelText(`${t('sales.doc.recipient')} *`)).toBeNull());
    press(t('sales.doc.send'));
    type(screen.getByLabelText(`${t('sales.doc.recipient')} *`), 'e@f.ro');
    await expectSaveCycle(() => {
      fireEvent.click(screen.getAllByRole('button', { name: t('sales.doc.send') })[1] as HTMLElement);
    });
  });

  it('emiterea și anularea întreabă de justificarea începută', async () => {
    show();
    type(await screen.findByLabelText(t('field.notes')), 'campanie');
    await expectDirty();
    press(t('sales.pf.issue'));
    await answerLeave(false);
    press(t('sales.doc.cancel'));
    noQuestion();
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.doc.cancel') })[1] as HTMLElement);
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(screen.getByLabelText(t('field.notes'))).toHaveValue('campanie');
    failWrites(true);
    fireEvent.click(screen.getAllByRole('button', { name: t('sales.doc.cancel') })[1] as HTMLElement);
    await answerLeave(true);
    await waitFor(() => expect(sent()).toEqual(['POST /api/sales/proformas/{id}/cancel']));
    failWrites(false);
    // Refuzată sau nu, anularea a plecat fără justificare: textul la care s-a renunțat nu mai apare ca nesalvat.
    await waitFor(() => expect(screen.getByLabelText(t('field.notes'))).toHaveValue(''));
    await expectClean();
    type(screen.getByLabelText(t('field.notes')), 'campanie');
    press(t('sales.pf.issue'));
    await answerLeave(true);
    await waitFor(() => expect(sent().at(-1)).toBe('POST /api/sales/proformas/{id}/issue'));
    await waitFor(() => expect(screen.getByLabelText(t('field.notes'))).toHaveValue(''));
  });

  const cancel = () => fireEvent.click(screen.getAllByRole('button', { name: t('sales.doc.cancel') })[1] as HTMLElement);

  it('după emiterea nerecitită, nota de anulare scrisă rămâne la recitirea reușită și pleacă cu versiunea ei', async () => {
    const { client } = show();
    await screen.findByRole('button', { name: t('sales.pf.issue') });
    changeReads({ '/api/sales/proformas/{id}': unreachable });
    press(t('sales.pf.issue'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(button(t('sales.doc.cancel'))).toBeEnabled());
    press(t('sales.doc.cancel'));
    type(screen.getByLabelText(t('sales.pf.cancelNote')), 'dublată');
    changeReads({ '/api/sales/proformas/{id}': proforma({ status: 3, rowVersion: 'B' }) });
    await rereadAll(client);
    expect(screen.getByLabelText(t('sales.pf.cancelNote'))).toHaveValue('dublată');
    cancel();
    await waitFor(() => expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { note: 'dublată', rowVersion: 'B' }]));
  });

  it('anularea trimisă înaintea recitirii pleacă cu versiunea întoarsă de emitere', async () => {
    show();
    await screen.findByRole('button', { name: t('sales.pf.issue') });
    changeReads({ '/api/sales/proformas/{id}': unreachable });
    press(t('sales.pf.issue'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(button(t('sales.doc.cancel'))).toBeEnabled());
    press(t('sales.doc.cancel'));
    cancel();
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/proformas/{id}/cancel', body: { rowVersion: 'NOU' } }));
  });
});

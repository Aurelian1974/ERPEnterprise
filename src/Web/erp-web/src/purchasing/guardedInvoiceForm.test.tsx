import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  failWrites,
  itemReads,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { EditInvoicePage, NewInvoicePage } from './InvoiceEditPage';
import { InvoicePage } from './InvoicePages';

// Factura furnizorului scrisă în ecran (A5 4.2, 4.6; R315): ce pleacă la server, totalurile previzualizate și garda modificărilor nesalvate (UI-18).

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
interface Pick {
  readonly id: number;
  readonly label: string;
  readonly name: string;
  readonly itemId: number;
}
interface PickerProps {
  readonly value?: { readonly id: number } | undefined;
  readonly kind?: string;
  readonly onChange: (v: Pick | undefined) => void;
}
interface WarehouseProps {
  readonly value?: number;
  readonly onChange: (id?: number) => void;
  readonly label?: string;
  readonly canClear?: boolean;
  readonly saved?: { readonly label: string } | null;
}
/** Listele căutate pe server au testele lor; aici se scrie direct Id-ul (articolul variantei n are Id-ul 10n). */
vi.mock('../inventory/LotPickers', () => {
  const picker = (label: string) =>
    function Picker({ value, onChange, kind }: PickerProps) {
      const pick = (id: string) => (id === '' ? undefined : { id: Number(id), label: `ART${id}`, name: `Furnizor ${id}`, itemId: Number(id) * 10 });
      return <input aria-label={label} data-kind={kind} value={value?.id ?? ''} onChange={(e) => onChange(pick(e.target.value))} />;
    };
  return {
    VariantPicker: picker('varianta'),
    PartnerPicker: picker('partener'),
    WarehouseSelect: ({ value, onChange, label, canClear, saved }: WarehouseProps) => (
      <input
        aria-label={label}
        data-can-clear={canClear}
        data-saved={saved?.label}
        value={value ?? ''}
        onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}
      />
    ),
  };
});
vi.mock('./ImportPages', () => ({ InvoiceTradePanel: () => null }));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (key: TextKey) => {
  fireEvent.click(screen.getByRole('button', { name: t(key) }));
};
const field = (key: TextKey) => screen.getByLabelText<HTMLInputElement>(t(key));
const row = (number: number) => within(screen.getAllByRole('table')[0] as HTMLElement).getAllByRole('row')[number] as HTMLElement;
const inLine = (number: number, label: string) => within(row(number)).getByLabelText(label);
const costCenter = (number = 1) => inLine(number, t('purch.cat.rule.costCenter'));
const saves = () => writes.filter((w) => !w.call.endsWith('/preview'));
const lastSave = () => saves().at(-1)?.body as { readonly lines: readonly object[] };

const PREVIEW = '/api/purchasing/invoices/preview';
const INVOICE = '/api/purchasing/invoices/{id}';
const vatOf = (patch: object = {}) => ({
  vatRateId: 1,
  vatPercent: '21',
  vatOperationType: 'A-INT',
  baseAmount: '100',
  vatCalculated: '21',
  vatAmount: '21',
  isReverseCharge: false,
  ...patch,
});
const previewed = (patch: object = {}) => ({
  lines: [{ netAmount: '100' }],
  vat: [vatOf()],
  currencyCode: 'RON',
  netAmount: '100',
  vatAmount: '21',
  totalAmount: '121',
  ...patch,
});
const saved = { id: 900, number: null, status: 1, rowVersion: 'V8', warnings: ['Furnizorul e inactiv fiscal.'] };
const line = (patch: object = {}) => ({
  id: 11,
  lineNumber: 1,
  lineKind: 2,
  itemVariantId: 5,
  itemId: 50,
  variantCode: 'EN',
  variantName: 'Energie',
  uomId: 1,
  uomCode: 'BUC',
  qty: '1',
  unitPrice: '100',
  discountPct: '0',
  netAmount: '100',
  vatRateId: 1,
  vatOperationType: 'A-INT',
  costCenterId: null,
  costCenterCode: null,
  projectId: null,
  projectCode: null,
  sourceDocumentType: null,
  sourceLineId: null,
  sourceNumber: null,
  advanceInvoiceId: null,
  notes: 'Energie activă',
  ...patch,
});
const invoice = (header: object = {}, lines: readonly object[] = [line()]) => ({
  header: {
    id: 7,
    docKind: 1,
    number: null,
    supplierDocNo: 'E-7',
    transactionCode: 'FF-EF',
    behavior: 'SupplierInvoice.EInvoice',
    partnerId: 3,
    partnerName: 'Electrica',
    documentDate: '2026-12-20',
    receivedDate: null,
    accountingDate: '2026-12-20',
    currencyCode: 'RON',
    netAmount: '100',
    vatAmount: '21',
    totalAmount: '121',
    supplierTotalAmount: '121',
    notes: null,
    warehouseId: null,
    status: 1,
    approvalStatus: 0,
    paymentBlockReason: null,
    eInvoiceStatus: 4,
    eInvoiceIndexNo: 'S1',
    costCenterId: null,
    projectId: null,
    isInternalReversal: false,
    rowVersion: 'V7',
    ...header,
  },
  lines,
  vat: [],
  schedule: [{ installmentNo: 1, dueDate: '2027-01-19', amount: '121' }],
  matches: [],
});
const me = { companyId: 1, userId: 1, modules: ['Purchasing'], permissions: ['Purch.Invoice.Edit', 'Inv.Warehouse.View'] };
const reads = {
  ...itemReads,
  '/api/core/me': me,
  '/api/core/items/lookups': {
    ...itemReads['/api/core/items/lookups'],
    vatRates: [
      { id: 1, code: 'S21', name: 'Standard', percent: '21' },
      { id: 2, code: 'R11', name: 'Redusă', percent: '11' },
    ],
  },
  '/api/core/currencies': [
    { code: 'RON', name: 'Leu', isActive: true },
    { code: 'EUR', name: 'Euro', isActive: true },
  ],
  '/api/purchasing/settings': { allowInvoiceWithReceipt: true },
  '/api/purchasing/supplier-terms/{partnerId}': { currencyCode: 'EUR' },
  '/api/purchasing/cost-targets': [
    { id: 4, dimensionType: 'COST_CENTER', code: 'ADM', name: 'Administrativ' },
    { id: 8, dimensionType: 'PROJECT', code: 'P1', name: 'Proiect unu' },
  ],
};
const answers = { [PREVIEW]: previewed(), '/api/purchasing/invoices': saved, [INVOICE]: saved };
const showNew = (patch: object = {}, writeAnswers: object = {}) =>
  showScreen(<NewInvoicePage />, { reads: { ...reads, ...patch }, writes: { ...answers, ...writeAnswers }, path: '/achizitii/facturi/nou' });
const showDraft = (detail: object = invoice()) =>
  showScreen(<EditInvoicePage />, {
    reads: { ...reads, [INVOICE]: detail },
    writes: answers,
    path: '/achizitii/facturi/:id/modifica',
    at: '/achizitii/facturi/7/modifica',
  });
/** Antetul și prima linie, cât cere salvarea. */
const fill = async () => {
  type(await screen.findByLabelText('partener'), '3');
  type(field('purch.invoice.edit.docNo'), 'F 1');
  type(inLine(1, 'varianta'), '5');
  await waitFor(() => expect(inLine(1, t('purch.receipt.col.uom'))).toHaveValue('1'));
  type(inLine(1, t('purch.invoice.col.qty')), '2');
  type(inLine(1, t('purch.invoice.edit.price')), '50');
};

describe('factura nouă', () => {
  it('se scrie cu centru de cost și proiect; totalurile vin de pe server, iar salvarea deschide fișa', async () => {
    const { router } = showNew();
    await screen.findByLabelText('partener');
    await expectClean();
    expect(screen.getByText(t('purch.invoice.edit.previewWaits'))).toBeInTheDocument();
    // Se cumpără și servicii, și marfă.
    expect(inLine(1, 'varianta')).toHaveAttribute('data-kind', 'all');
    await fill();
    expect(await screen.findByText(t('purch.invoice.edit.totals', { net: '100,00', vat: '21,00', total: '121,00', currency: 'RON' }))).toBeInTheDocument();
    expect(writes.at(-1)).toMatchObject({
      call: `POST ${PREVIEW}`,
      body: { partnerId: 3, currencyCode: null, lines: [{ itemVariantId: 5, uomId: 1, qty: '2', unitPrice: '50' }] },
    });
    type(costCenter(), '4');
    type(inLine(1, t('purch.cat.rule.project')), '8');
    type(field('purch.invoice.edit.controlTotal'), '121');
    await expectSaveCycle(() => press('common.save'));
    expect(saves().map((w) => w.call)).toEqual(['POST /api/purchasing/invoices', 'POST /api/purchasing/invoices']);
    expect(lastSave()).toMatchObject({
      id: null,
      transactionTypeId: null,
      partnerId: 3,
      header: { supplierDocNo: 'F 1', supplierTotalAmount: '121', warehouseId: null, dueDate: null },
      lines: [{ id: null, itemVariantId: 5, uomId: 1, qty: '2', unitPrice: '50', vatRateId: null, costCenterId: 4, projectId: 8 }],
      vat: [],
    });
    // Avertizările serverului se citesc odată cu reușita.
    await waitFor(() => expect(notify).toHaveBeenCalledWith(`${t('purch.invoice.edit.saved')} Furnizorul e inactiv fiscal.`));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi/900'));
  });

  it('lipsurile se arată la câmpuri și nu pleacă nimic; o linie goală în plus se poate scoate', async () => {
    showNew();
    await screen.findByLabelText('partener');
    type(field('purch.invoice.edit.docNo'), 'F 1');
    press('common.save');
    expect(await screen.findByText(t('purch.price.err.fix'))).toBeInTheDocument();
    // Furnizorul și, pe linie, articolul: selectorul nu are marcaj propriu, deci lipsa se spune sub el.
    expect(screen.getAllByText(t('common.required'))).toHaveLength(2);
    expect(within(row(1)).getByText(t('common.required'))).toBeInTheDocument();
    expect(inLine(1, t('purch.invoice.col.qty'))).toBeInvalid();
    await fill();
    // Ce s-a completat se stinge pe loc.
    await waitFor(() => expect(screen.queryByText(t('purch.price.err.fix'))).toBeNull());
    expect(screen.queryByText(t('common.required'))).toBeNull();
    press('purch.price.addLine');
    press('common.save');
    await waitFor(() => expect(inLine(2, t('purch.invoice.edit.price'))).toBeInvalid());
    expect(saves()).toHaveLength(0);
    fireEvent.click(within(row(2)).getByRole('button', { name: t('purch.price.removeLine') }));
    press('common.save');
    await waitFor(() => expect(saves()).toHaveLength(1));
  });

  it('data facturii mutată după scadență se spune la scadență; refuzul serverului ajunge la câmpul lui, cu liniile numerotate', async () => {
    const refused = refusedRow({ 'header.supplierDocNo': 'Numărul e prea lung.', 'lines[0].qty': 'Linia 1: Cantitatea sau valoarea liniei este prea mare.' });
    showNew({}, { '/api/purchasing/invoices': refused });
    await fill();
    press('common.save');
    await waitFor(() => expect(saves()).toHaveLength(1));
    expect(await screen.findByText('Numărul e prea lung.')).toBeInTheDocument();
    expect(screen.getByText('Linia 1: Cantitatea sau valoarea liniei este prea mare.')).toBeInTheDocument();
    type(field('purch.invoice.edit.dueDate'), '2027-02-01');
    type(field('purch.invoice.edit.documentDate'), '2027-02-02');
    expect(await screen.findByText(t('purch.invoice.edit.beforeDocument'))).toBeInTheDocument();
    type(field('purch.invoice.edit.documentDate'), '2027-02-01');
    await waitFor(() => expect(screen.queryByText(t('purch.invoice.edit.beforeDocument'))).toBeNull());
  });

  it('fără UM-ul articolului, care nu s-a putut citi, factura nu se salvează', async () => {
    showNew({
      '/api/core/items/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    type(await screen.findByLabelText('partener'), '3');
    type(field('purch.invoice.edit.docNo'), 'F 1');
    type(inLine(1, 'varianta'), '5');
    type(inLine(1, t('purch.invoice.col.qty')), '2');
    type(inLine(1, t('purch.invoice.edit.price')), '50');
    expect(await screen.findByText(t('uom.readError', { cause: 'Fără rețea' }))).toBeInTheDocument();
    press('common.save');
    await waitFor(() => expect(inLine(1, t('purch.receipt.col.uom'))).toBeInvalid());
    expect(writes).toHaveLength(0);
  });

  it('totalul de pe factură care diferă de cel calculat se spune înainte de salvare', async () => {
    showNew();
    await fill();
    type(field('purch.invoice.edit.controlTotal'), '120');
    expect(await screen.findByText(t('purch.invoice.controlDiffers', { control: '120', total: '121,00', currency: 'RON' }))).toBeInTheDocument();
    type(field('purch.invoice.edit.controlTotal'), '121,00');
    await waitFor(() => expect(screen.queryByText(/diferă de cel calculat/)).toBeNull());
  });

  it('TVA-ul de pe factură se scrie pe cota lui; la taxare inversă nu se scrie', async () => {
    showNew({}, { [PREVIEW]: previewed({ vat: [vatOf(), vatOf({ vatRateId: 2, vatPercent: '11', vatOperationType: 'A-AE', isReverseCharge: true })] }) });
    await fill();
    const vat = await screen.findByLabelText(t('purch.invoice.edit.vatDocumentOf', { pct: '21' }));
    expect(screen.queryByLabelText(t('purch.invoice.edit.vatDocumentOf', { pct: '11' }))).toBeNull();
    expect(screen.getByText(t('purch.invoice.edit.reverseCharge'))).toBeInTheDocument();
    type(vat, '21,0x');
    press('common.save');
    expect(await screen.findByText(t('purch.price.err.fix'))).toBeInTheDocument();
    expect(vat).toBeInvalid();
    expect(saves()).toHaveLength(0);
    type(vat, '21,01');
    press('common.save');
    await waitFor(() => expect(lastSave()).toMatchObject({ vat: [{ vatRateId: 1, vatOperationType: 'A-INT', vatDocument: '21.01' }] }));
  });

  it('cât totalurile nu se pot calcula, câmpul de TVA în care se scrie rămâne, fără sumele vechi', async () => {
    showNew();
    await fill();
    const vat = await screen.findByLabelText(t('purch.invoice.edit.vatDocumentOf', { pct: '21' }));
    vat.focus();
    failWrites(true);
    type(vat, '21,01');
    expect(await screen.findByText(t('purch.invoice.edit.previewFailed'))).toBeInTheDocument();
    expect(vat).toHaveFocus();
    expect(vat).toHaveValue('21,01');
    expect(screen.queryByText('21,00')).toBeNull();
    expect(screen.queryByText(/Total 121,00/)).toBeNull();
    // Ce se vede greșit oprește salvarea și acum.
    type(vat, '21,0x');
    press('common.save');
    await waitFor(() => expect(vat).toBeInvalid());
    expect(saves()).toHaveLength(0);
  });

  it('cât singura linie se rescrie, cardul totalurilor rămâne, fără sumele vechi', async () => {
    showNew();
    await fill();
    const vat = await screen.findByLabelText(t('purch.invoice.edit.vatDocumentOf', { pct: '21' }));
    type(vat, '21,01');
    await screen.findByText(/Total 121,00/);
    type(inLine(1, t('purch.invoice.col.qty')), '');
    expect(await screen.findByText(t('purch.invoice.edit.previewWaits'))).toBeInTheDocument();
    expect(vat).toBeInTheDocument();
    expect(vat).toHaveValue('21,01');
    expect(screen.queryByText(/Total 121,00/)).toBeNull();
    type(inLine(1, t('purch.invoice.col.qty')), '2');
    expect(await screen.findByText(/Total 121,00/)).toBeInTheDocument();
    expect(screen.queryByText(t('purch.invoice.edit.previewWaits'))).toBeNull();
  });

  it('moneda nealeasă e a furnizorului; totalurile care nu se pot calcula nu rămân cele vechi', async () => {
    showNew({}, { [PREVIEW]: previewed({ currencyCode: 'EUR' }) });
    type(await screen.findByLabelText('partener'), '3');
    await waitFor(() => expect(field('purch.order.edit.currency')).toHaveValue('EUR'));
    await fill();
    await screen.findByText(/Total 121,00 EUR/);
    failWrites(true);
    type(inLine(1, t('purch.invoice.col.qty')), '3');
    expect(await screen.findByText(t('purch.invoice.edit.previewFailed'))).toBeInTheDocument();
    failWrites(false);
    type(field('purch.order.edit.currency'), 'RON');
    press('common.save');
    await waitFor(() => expect(lastSave()).toMatchObject({ currencyCode: 'RON' }));
  });

  it('cât moneda furnizorului nu se știe, câmpul nu arată alta', async () => {
    // Cine nu vede condițiile furnizorului află moneda din previzualizare.
    showNew(
      {
        '/api/purchasing/supplier-terms/{partnerId}': () => {
          throw new Error('Fără drept');
        },
      },
      { [PREVIEW]: previewed({ currencyCode: 'EUR' }) },
    );
    type(await screen.findByLabelText('partener'), '3');
    expect(field('purch.order.edit.currency')).toHaveDisplayValue(t('purch.invoice.edit.supplierCurrency'));
    await fill();
    await waitFor(() => expect(field('purch.order.edit.currency')).toHaveValue('EUR'));
    press('common.save');
    await waitFor(() => expect(lastSave()).toMatchObject({ currencyCode: null }));
  });

  it('gestiunea se alege numai când firma admite factura cu recepție, de cine vede gestiunile', async () => {
    const { unmount } = showNew();
    await fill();
    expect(await screen.findByText(t('purch.inbox.receive.hint'))).toBeInTheDocument();
    expect(screen.getByLabelText(t('purch.inbox.receive'))).toHaveAttribute('data-can-clear', 'true');
    type(screen.getByLabelText(t('purch.inbox.receive')), '12');
    press('common.save');
    await waitFor(() => expect(lastSave()).toMatchObject({ transactionTypeId: null, header: { warehouseId: 12 } }));
    unmount();
    for (const patch of [
      { '/api/purchasing/settings': { allowInvoiceWithReceipt: false } },
      { '/api/core/me': { ...me, permissions: ['Purch.Invoice.Edit'] } },
    ]) {
      const screenOf = showNew(patch);
      await screen.findByLabelText('partener');
      await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
      expect(screen.queryByLabelText(t('purch.inbox.receive'))).toBeNull();
      screenOf.unmount();
    }
  });

  it('fără dreptul de a edita facturi, „Salvează” lipsește', async () => {
    showNew({ '/api/core/me': { ...me, permissions: ['Purch.Invoice.View'] } });
    await screen.findByLabelText('partener');
    expect(screen.getByRole('button', { name: t('common.cancel') })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });

  it('plecarea în alt ecran întreabă de ce s-a scris; „Anulează” renunță fără întrebare', async () => {
    const { router } = showNew();
    await fill();
    await expectDirty();
    fireEvent.click(screen.getByRole('link', { name: t('menu.invoices.purch') }));
    await answerLeave(false);
    expect(field('purch.invoice.edit.docNo')).toHaveValue('F 1');
    press('common.cancel');
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/facturi'));
    noQuestion();
  });
});

describe('ciorna modificată', () => {
  it('cea din e-Factura ține datele documentului; centrul de cost se adaugă pe linia ei', async () => {
    showDraft();
    await screen.findByText(t('purch.invoice.edit.fromSpv'));
    for (const key of [
      'purch.invoice.edit.docNo',
      'purch.invoice.edit.documentDate',
      'purch.order.edit.currency',
      'purch.invoice.edit.controlTotal',
    ] as const) {
      expect(field(key)).toBeDisabled();
    }
    expect(screen.queryByLabelText('partener')).toBeNull();
    expect(screen.queryByLabelText(t('purch.inbox.receive'))).toBeNull();
    await expectClean();
    await screen.findByRole('option', { name: 'ADM · Administrativ' });
    type(costCenter(), '4');
    await expectSaveCycle(() => press('common.save'));
    expect(saves().at(-1)?.call).toBe(`PUT ${INVOICE}`);
    expect(lastSave()).toMatchObject({
      id: 7,
      rowVersion: 'V7',
      header: { supplierDocNo: 'E-7', eInvoiceStatus: 4, eInvoiceIndexNo: 'S1', supplierTotalAmount: '121', dueDate: '2027-01-19' },
      lines: [{ id: 11, qty: '1', unitPrice: '100', vatRateId: 1, costCenterId: 4, notes: 'Energie activă' }],
    });
  });

  it('centrul de cost golit pleacă 0, iar alt articol face linie nouă, cu cota lui', async () => {
    const own = line({ costCenterId: 9, costCenterCode: 'VECHI' });
    showDraft(invoice({ eInvoiceStatus: 5, eInvoiceIndexNo: null }, [own, line({ id: 12, lineNumber: 2 })]));
    // Centrul de cost ieșit din listă rămâne pe linie, cu codul lui.
    expect(await screen.findByDisplayValue('VECHI')).toBeInTheDocument();
    type(costCenter(1), '');
    type(inLine(2, 'varianta'), '6');
    await waitFor(() => expect(inLine(2, t('purch.receipt.col.uom'))).toHaveValue('1'));
    press('common.save');
    await waitFor(() => expect(saves()).toHaveLength(1));
    expect(lastSave().lines).toMatchObject([
      { id: 11, costCenterId: 0 },
      { id: null, itemVariantId: 6, uomId: 1, vatRateId: null },
    ]);
  });

  it('ciorna care face recepția își poate schimba gestiunea, nu scoate; cea fără drept se vede după numărul ei', async () => {
    showDraft(invoice({ transactionCode: 'FF-REC', behavior: 'SupplierInvoice.WithReceipt', warehouseId: 12, eInvoiceStatus: 5 }));
    const warehouse = await screen.findByLabelText(t('purch.inbox.receive'));
    expect(warehouse).toHaveValue('12');
    expect(warehouse).toHaveAttribute('data-can-clear', 'false');
    expect(warehouse).toHaveAttribute('data-saved', '#12');
    expect(screen.getByText(t('purch.invoice.edit.warehouseKept'))).toBeInTheDocument();
    type(warehouse, '13');
    // Cea de pe ciornă rămâne în listă, ca alegerea să se poată întoarce la ea.
    expect(warehouse).toHaveValue('13');
    expect(warehouse).toHaveAttribute('data-saved', '#12');
    press('common.save');
    await waitFor(() => expect(lastSave()).toMatchObject({ header: { warehouseId: 13 } }));
  });

  it('pe ciorna din e-Factura cu taxare inversă, alt articol ține tipul documentului și ia cota articolului', async () => {
    showDraft(invoice({ supplierTotalAmount: '100' }, [line({ vatOperationType: 'A-AE' })]));
    await screen.findByText(t('purch.invoice.edit.fromSpv'));
    type(inLine(1, 'varianta'), '6');
    await waitFor(() => expect(inLine(1, t('purch.receipt.col.uom'))).toHaveValue('1'));
    press('common.save');
    await waitFor(() => expect(saves()).toHaveLength(1));
    expect(lastSave().lines).toMatchObject([{ id: null, itemVariantId: 6, vatOperationType: 'A-AE', vatRateId: null }]);
  });

  it('alt articol ales și apoi cel salvat: linia revine la UM-ul și cota ei, deci nu rămâne o modificare', async () => {
    showDraft(invoice({ eInvoiceStatus: 5, eInvoiceIndexNo: null, approvalStatus: 2 }, [line({ vatRateId: 2 })]));
    const save = await screen.findByRole('button', { name: t('common.save') });
    await waitFor(() => expect(inLine(1, t('purch.receipt.col.uom'))).toHaveValue('1'));
    type(inLine(1, 'varianta'), '6');
    await expectDirty();
    await waitFor(() => expect(inLine(1, t('purch.receipt.col.uom'))).toHaveValue('1'));
    type(inLine(1, 'varianta'), '5');
    await expectClean();
    expect(save).toBeDisabled();
  });

  it('TVA-ul scris și șters nu rămâne o modificare', async () => {
    showDraft(invoice({ approvalStatus: 2 }));
    const vat = await screen.findByLabelText(t('purch.invoice.edit.vatDocumentOf', { pct: '21' }));
    type(vat, '21,01');
    await expectDirty();
    type(vat, '');
    await expectClean();
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
  });

  it('ciorna schimbată de un coleg: neatinsă urmează recitirea; cu ceva scris rămâne pe ecran și pleacă cu versiunea ei', async () => {
    const { client } = showDraft();
    await screen.findByText(t('purch.invoice.edit.fromSpv'));
    changeReads({ [INVOICE]: invoice({ rowVersion: 'V8', notes: 'De la coleg' }) });
    await rereadAll(client);
    await screen.findByDisplayValue('De la coleg');
    type(field('purch.receipt.manual.notes'), 'Scris');
    changeReads({ [INVOICE]: invoice({ rowVersion: 'V9', notes: 'Iar coleg' }) });
    await rereadAll(client);
    expect(field('purch.receipt.manual.notes')).toHaveValue('Scris');
    failWrites(true);
    press('common.save');
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(lastSave()).toMatchObject({ rowVersion: 'V8' });
    expect(field('purch.receipt.manual.notes')).toHaveValue('Scris');
  });

  it('la factura aprobată se spune că modificarea cere altă aprobare; la cea neaprobată, nu', async () => {
    const { client } = showDraft(invoice({ approvalStatus: 2 }));
    expect(await screen.findByText(t('purch.invoice.edit.approved'))).toBeInTheDocument();
    changeReads({ [INVOICE]: invoice({ rowVersion: 'V8' }) });
    await rereadAll(client);
    await waitFor(() => expect(screen.queryByText(t('purch.invoice.edit.approved'))).toBeNull());
  });

  it('factura validată între timp nu se mai salvează; ce s-a scris rămâne de citit', async () => {
    const { client } = showDraft();
    await screen.findByText(t('purch.invoice.edit.fromSpv'));
    type(field('purch.receipt.manual.notes'), 'Scris');
    changeReads({ [INVOICE]: invoice({ status: 3, number: 'FF 7', rowVersion: 'V8' }) });
    await rereadAll(client);
    expect(await screen.findByText(t('purch.invoice.edit.locked'))).toBeInTheDocument();
    expect(field('purch.receipt.manual.notes')).toHaveValue('Scris');
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
  });

  it('factura cu linii din NIR arată numai motivul', async () => {
    showDraft(invoice({}, [line({ sourceDocumentType: 'Purch.GoodsReceipt', sourceLineId: 3 })]));
    expect(await screen.findByText(t('purch.invoice.edit.locked'))).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });
});

describe('fișa ciornei', () => {
  const showInvoice = (detail: object) =>
    showScreen(<InvoicePage />, { reads: { ...reads, [INVOICE]: detail }, path: '/achizitii/facturi/:id', at: '/achizitii/facturi/7' });

  it('„Modifică” se oferă numai ciornei care se poate modifica, iar totalul diferit se vede', async () => {
    const { unmount } = showInvoice(invoice({ supplierTotalAmount: '120' }));
    expect(await screen.findByRole('link', { name: t('purch.order.act.edit') })).toHaveAttribute('href', '/achizitii/facturi/7/modifica');
    expect(screen.getByText(t('purch.invoice.controlDiffers', { control: '120,00', total: '121,00', currency: 'RON' }))).toBeInTheDocument();
    unmount();
    showInvoice(invoice({}, [line({ sourceDocumentType: 'Purch.GoodsReceipt', sourceLineId: 3 })]));
    await screen.findByText('Energie');
    expect(screen.queryByRole('link', { name: t('purch.order.act.edit') })).toBeNull();
    expect(screen.queryByText(/diferă de cel calculat/)).toBeNull();
  });
});

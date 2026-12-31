import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, refusedRow, showScreen, writes } from '../testing/formHarness';
import { OpeningAssetsPage } from './OpeningAssetsPage';
import { PendingIntakesPage } from './PendingIntakesPage';

// Coada imobilizărilor de preluat și preluarea inițială nu pierd fără întrebare ce s-a ales sau s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const FA = '/api/fixed-assets';
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
type Area = Pick<typeof screen, 'getByLabelText' | 'getByRole'>;
const press = (name: string, area: Area = screen) => {
  fireEvent.click(area.getByRole('button', { name }));
};
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));

const me = (...permissions: readonly string[]) => ({ companyId: 0, permissions, modules: [], companies: [] });

const pending = (lineId: number, extra: object = {}) => ({
  invoiceId: lineId + 100,
  invoiceNumber: `FF-${String(lineId)}`,
  invoiceDate: '2026-12-01',
  partnerName: 'Furnizor',
  lineId,
  kind: 1,
  variantCode: 'STR',
  variantName: 'Strung',
  remainingQty: '2.000000',
  unitValueRon: '100.00',
  ageDays: 3,
  sourceDocumentType: 'Purchasing.SupplierInvoice',
  proposedAssetGroupId: 2,
  ...extra,
});

describe('imobilizările de preluat', () => {
  const generatePath = `${FA}/pending-intakes/generate`;
  const receipt = { sourceDocumentType: 'Purchasing.GoodsReceipt' };
  const line = (id: number) => screen.getByRole('checkbox', { name: t('fa.pending.pickLine', { number: `FF-${String(id)}` }) });
  const intakeFrom = (id: number, behavior: string) => ({ id, documentType: 'FixedAssets.AssetIntake', behavior });
  const reads = {
    '/api/core/me': me('FixedAssets.Intake.Create', 'FixedAssets.ValueChange.Create'),
    [`${FA}/groups`]: [{ id: 2, code: 'ECH', name: 'Echipamente', nature: 1, isActive: true }],
    [`${FA}/nomenclatures`]: { items: [], labelFormats: [], inventoryNumberSeries: [] },
    [`${FA}/document-lookups`]: {
      transactions: [intakeFrom(3, 'Intake.FromSupplierInvoice'), intakeFrom(4, 'Intake.FromReceipt')],
      locations: [],
      employees: [],
      dimensions: [],
    },
  };
  const open = async (lines: readonly object[], answers: Readonly<Record<string, unknown>> = {}, transactions?: readonly object[]) => {
    const documentLookups = reads[`${FA}/document-lookups`] as object;
    const view = showScreen(<PendingIntakesPage />, {
      reads: {
        ...reads,
        [`${FA}/pending-intakes`]: lines,
        [`${FA}/document-lookups`]: transactions === undefined ? documentLookups : { ...documentLookups, transactions },
      },
      writes: answers,
    });
    await screen.findByText('FF-1');
    await expectClean();
    return view;
  };

  it('alegerea se încheie cu generarea și deschide intrarea fără întrebare', async () => {
    await open([pending(1)], { [generatePath]: { intakes: [{ id: 5 }] } });
    fireEvent.click(line(1));
    type(screen.getByLabelText(t('fa.intake.pieces')), '1');
    await expectSaveCycle(() => press(t('fa.pending.generate')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('după o generare parțială rămân alese, și se retrimit, numai liniile rămase în coadă', async () => {
    let call = 0;
    const generate = () => {
      call += 1;
      if (call === 2) {
        throw new Error('Fără rețea');
      }
      changeReads({ [`${FA}/pending-intakes`]: [pending(2, receipt)] });
      return { intakes: [{ id: 5 }] };
    };
    await open([pending(1), pending(2, receipt)], { [generatePath]: generate });
    fireEvent.click(line(1));
    fireEvent.click(line(2));
    press(t('fa.pending.generate'));
    await waitFor(() => expect(screen.queryByText('FF-1')).toBeNull());
    await settled();
    expect(line(2)).toBeChecked();
    expect(unsavedChanges.any()).toBe(true);
    press(t('fa.pending.generate'));
    await expectClean();
    expect(writes).toHaveLength(3);
    expect(writes[2]).toMatchObject({ body: { sourceDocumentType: receipt.sourceDocumentType, lines: [{ invoiceLineId: 2 }] } });
  });

  it('coada nu își numără liniile și pleacă numai cele alese: refuzul are factura și articolul (R260)', async () => {
    await open([pending(1), pending(2, { variantCode: 'FRZ' })], {
      [generatePath]: refusedRow({ 'lines[0].pieces': 'Linia 1: Numărul de bucăți: valoarea trebuie să fie mai mare decât 0.' }),
    });
    fireEvent.click(line(2));
    press(t('fa.pending.generate'));
    expect(await screen.findByText(/FF-2, FRZ: Numărul de bucăți: valoarea trebuie să fie mai mare decât 0\./)).toBeInTheDocument();
  });

  it('linia preluată numai în parte nu se generează a doua oară', async () => {
    let call = 0;
    const generate = () => {
      call += 1;
      if (call === 2) {
        throw new Error('Fără rețea');
      }
      changeReads({ [`${FA}/pending-intakes`]: [pending(1, { remainingQty: '1.000000' }), pending(2, receipt)] });
      return { intakes: [{ id: 5 }] };
    };
    await open([pending(1), pending(2, receipt)], { [generatePath]: generate });
    fireEvent.click(line(1));
    type(screen.getByLabelText(t('fa.intake.pieces')), '1');
    fireEvent.click(line(2));
    press(t('fa.pending.generate'));
    await waitFor(() => expect(writes).toHaveLength(2));
    await settled();
    press(t('fa.pending.generate'));
    await expectClean();
    expect(writes.map((w) => (w.body as { lines: { invoiceLineId: number }[] }).lines.map((l) => l.invoiceLineId))).toEqual([[1], [2], [2]]);
  });

  it('linia fără tranzacție de intrare activă nu se poate alege și spune de ce', async () => {
    await open([pending(1), pending(2, { sourceDocumentType: 'Purchasing.GoodsReceipt' })], {}, [intakeFrom(3, 'Intake.FromSupplierInvoice')]);
    expect(line(1)).toBeEnabled();
    expect(line(2)).toBeDisabled();
    expect(screen.getAllByText(t('fa.pending.noTransaction'))).toHaveLength(1);
  });

  it('altă plecare întreabă, iar linia trimisă pe cheltuială nu mai ține alegerea', async () => {
    const released = () => {
      changeReads({ [`${FA}/pending-intakes`]: [] });
      return {};
    };
    await open([pending(1)], { [`${FA}/pending-intakes/release`]: released });
    fireEvent.click(line(1));
    await expectDirty();
    press(t('fa.pending.asImprovement'));
    await answerLeave(false);
    expect(line(1)).toBeChecked();
    press(t('fa.pending.release'));
    const form = within(screen.getByLabelText(t('fa.doc.reason')).closest('fieldset') as HTMLElement);
    type(form.getByLabelText(t('fa.doc.reason')), 'Consumabil');
    press(t('fa.pending.release'), form);
    await expectClean();
  });
});

describe('preluarea inițială', () => {
  const check = { balanced: true, assetCount: 0, draftCount: 0, accounts: [] };
  const outcome = { totalRows: 1, validRows: 1, errorRows: 0, importedRows: 1, errors: [], intakeIds: [5], errorFile: null };
  const number = () => screen.getByLabelText(`${t('fa.open.col.InventoryNumber')} 1`);
  const source = (key: TextKey) => fireEvent.click(screen.getByRole('radio', { name: t(key) }));
  const open = async (result: object = outcome) => {
    showScreen(<OpeningAssetsPage />, {
      reads: { '/api/core/me': me('FixedAssets.Opening.Import'), [`${FA}/opening-assets/check`]: check },
      writes: { [`${FA}/opening-assets/import`]: result },
    });
    type(await screen.findByLabelText(t('fa.open.firstMonth')), '2027-01');
    source('fa.open.manual');
    await expectClean();
    type(number(), 'MF-1');
    await expectDirty();
  };
  const verify = async () => {
    press(t('fa.open.verify'));
    await waitFor(() => expect(screen.getByRole('button', { name: t('fa.open.import') })).toBeEnabled());
  };

  it('rândurile scrise se încheie numai cu importul reușit', async () => {
    await open();
    await verify();
    expect(unsavedChanges.any()).toBe(true);
    await expectSaveCycle(() => press(t('fa.open.import')));
    expect(number()).toHaveValue('');
  });

  it('importul cu rânduri respinse le păstrează', async () => {
    await open({ ...outcome, totalRows: 2, errorRows: 1 });
    await verify();
    press(t('fa.open.import'));
    await waitFor(() => expect(writes).toHaveLength(2));
    await settled();
    expect(number()).toHaveValue('MF-1');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('importul din fișier nu șterge rândurile scrise', async () => {
    await open();
    source('fa.open.fromFile');
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.change(screen.getByLabelText(t('fa.open.file')), { target: { files: [new File(['x'], 'fise.xlsx')] } });
    await verify();
    press(t('fa.open.import'));
    await waitFor(() => expect(writes).toHaveLength(2));
    await settled();
    source('fa.open.manual');
    expect(number()).toHaveValue('MF-1');
    expect(unsavedChanges.any()).toBe(true);
  });
});

import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  held,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import type { DepreciationForecast, UsageReadingRow } from './depreciationApi';
import { DepreciationForecastPage } from './DepreciationForecastPage';
import type { InUseRecordRow } from './inUseApi';
import { InUsePage } from './InUsePage';
import type { ThirdPartyAsset } from './thirdPartyApi';
import { ThirdPartyAssetsPage } from './ThirdPartyAssetsPage';
import { UsageReadingsPage } from './UsageReadingsPage';

// Evidențele din Mijloace fixe nu pierd fără întrebare ce s-a scris în ele (UI-18, R236): obiectele în folosință, citirile,
// bunurile terților și proiecția amortizării.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null }));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const field = (label: string) => screen.getByLabelText(label);
/** Rândul din tabel care are textul dat. */
const row = (text: string | RegExp) => within(screen.getByRole('row', { name: text }));
const me = (...permissions: string[]) => ({ '/api/core/me': { companyId: 0, permissions, modules: [], companies: [] } });
const lookups = {
  '/api/fixed-assets/document-lookups': {
    transactions: [],
    locations: [{ id: 10, code: 'DEP', name: 'Depozit' }],
    employees: [
      { id: 7, name: 'Ion Pop', employeeNo: '7' },
      { id: 8, name: 'Ana Dan', employeeNo: '8' },
    ],
  },
};

describe('obiectele în folosință', () => {
  const record: InUseRecordRow = {
    id: 1,
    itemId: 1,
    itemCode: 'SCAUN',
    itemName: 'Scaun',
    uomCode: 'BUC',
    individualNumber: 'OB 1',
    quantity: '1',
    unitValue: '100.00',
    value: '100.00',
    issuedOn: '2026-01-10',
    placedOn: '2026-01-10',
    employeeId: 7,
    employeeName: 'Ion Pop',
    locationId: null,
    locationName: null,
    costCenterId: null,
    costCenterName: null,
    issueId: 4,
    issueNumber: '4',
    transactionCode: 'OBF-MAN',
    serialNumber: 'S1',
  };
  const serial = () => screen.getByLabelText(t('fa.inuse.col.serial'));
  const open = async () => {
    showScreen(<InUsePage />, {
      reads: { ...me('FixedAssets.InUse.Issue'), ...lookups, '/api/fixed-assets/in-use/records': { rows: [record], total: 150, value: '100.00' } },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('fa.inuse.serialEdit') }));
    await expectClean();
    type(serial(), 'S2');
    await expectDirty();
  };

  it('seria scrisă se încheie numai cu salvarea reușită', async () => {
    await open();
    await expectSaveCycle(() => press(t('fa.inuse.serialSave')));
    fireEvent.click(await screen.findByRole('button', { name: t('fa.inuse.serialEdit') }));
    type(serial(), 'S3');
    await expectDirty();
    press(t('fa.inuse.serialCancel'));
    await expectClean();
    noQuestion();
  });

  it('filtrele și pagina întreabă; „Rămân” păstrează filtrul și seria', async () => {
    await open();
    const search = () => field(t('fa.inuse.search'));
    type(search(), 'x');
    await answerLeave(false);
    expect(search()).toHaveValue('');
    const date = (field(t('fa.inuse.atDate')) as HTMLInputElement).value;
    type(field(t('fa.inuse.atDate')), '2026-01-31');
    await answerLeave(false);
    expect(field(t('fa.inuse.atDate'))).toHaveValue(date);
    type(field(t('fa.inuse.person')), '8');
    await answerLeave(false);
    expect(field(t('fa.inuse.person'))).toHaveValue('');
    press(t('fa.inuse.next'));
    await answerLeave(false);
    expect(serial()).toHaveValue('S2');
    type(search(), 'x');
    await answerLeave(true);
    await waitFor(() => expect(search()).toHaveValue('x'));
    expect(screen.queryByLabelText(t('fa.inuse.col.serial'))).toBeNull();
    await expectClean();
  });
});

describe('citirile utilajelor', () => {
  const reading = (id: number, patch: Partial<UsageReadingRow> = {}): UsageReadingRow => ({
    assetId: id,
    inventoryNumber: `MF ${String(id)}`,
    name: 'Presă',
    unitsBasis: 'ore',
    unitsTotal: '1000',
    unitsBefore: '0',
    previousUnits: null,
    units: null,
    meterValue: null,
    source: null,
    enteredBy: null,
    bookAmount: null,
    isLocked: false,
    ...patch,
  });
  const path = '/api/fixed-assets/usage-readings';
  const units = () => screen.getByLabelText(t('fa.reading.unitsOf', { number: 'MF 1' }));
  const month = () => field(t('fa.reading.month'));
  const open = async (writeAnswers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<UsageReadingsPage />, {
      reads: { ...me('FixedAssets.UsageReading.Enter'), [path]: [reading(2, { isLocked: true }), reading(1)] },
      writes: writeAnswers,
    });
    await waitFor(() => expect(units()).toHaveValue(''));
    await expectClean();
    return view;
  };

  it('unitățile scrise se încheie numai cu salvarea reușită', async () => {
    await open();
    type(units(), '12,5');
    await expectSaveCycle(() => press(t('fa.reading.save')));
    expect(writes.at(-1)?.body).toMatchObject({ readings: [{ assetId: 1, units: '12.5' }], source: 1 });
  });

  const refused = { [path]: refusedRow({ 'readings[0].units': 'Rândul 1: Unitățile: valoarea trebuie să fie cel puțin 0.' }) };

  it('tabelul nu își numără rândurile și pleacă numai cele scrise: refuzul numește mijlocul fix (R260)', async () => {
    await open(refused);
    type(units(), '12');
    press(t('fa.reading.save'));
    expect(await screen.findByText(/MF 1: Unitățile: valoarea trebuie să fie cel puțin 0\./)).toBeInTheDocument();
  });

  it('la import, refuzul are rândul din fișier, cu antetul și rândurile goale numărate (R260)', async () => {
    await open(refused);
    await act(async () => {
      fireEvent.change(document.querySelector('input[type="file"]') as HTMLInputElement, {
        target: { files: [{ text: () => Promise.resolve('Nr. inventar;Luna;Unitati\n\nMF 1;2026-11;30') }] },
      });
      await Promise.resolve();
    });
    expect(await screen.findByText(/Rândul 3: Unitățile: valoarea trebuie să fie cel puțin 0\./)).toBeInTheDocument();
  });

  it('altă lună întreabă, iar rândurile lunii vechi nu se pot edita până sosesc cele noi', async () => {
    await open();
    const before = (month() as HTMLInputElement).value;
    type(units(), '12');
    await expectDirty();
    type(month(), '2026-03');
    await answerLeave(false);
    expect(month()).toHaveValue(before);
    expect(units()).toHaveValue('12');

    const { gate, open: arrive } = held();
    changeReads({ [path]: () => gate.then(() => [reading(1, { units: '40' })]) });
    type(month(), '2026-03');
    await answerLeave(true);
    await waitFor(() => expect(month()).toHaveValue('2026-03'));
    expect(screen.getByRole('link', { name: /MF 1/ })).toBeInTheDocument();
    expect(screen.queryByLabelText(t('fa.reading.unitsOf', { number: 'MF 1' }))).toBeNull();
    await arrive();
    await waitFor(() => expect(units()).toHaveValue('40'));
    await expectClean();
  });

  it('importul întreabă de citirile nesalvate', async () => {
    await open();
    // „1.500”, scriere ambiguă (R239), nu oprește acțiunea: după „Renunț” nu mai pleacă nicăieri.
    type(units(), '1.500');
    await expectDirty();
    const choose = async () => {
      const input = document.querySelector('input[type="file"]') as HTMLInputElement;
      await act(async () => {
        fireEvent.change(input, { target: { files: [{ text: () => Promise.resolve('MF 1;2026-11;30') }] } });
        await Promise.resolve();
      });
    };
    await choose();
    await answerLeave(false);
    expect(writes).toEqual([]);
    expect(units()).toHaveValue('1.500');
    await choose();
    await answerLeave(true);
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ readings: [{ inventoryNumber: 'MF 1', units: '30' }], source: 2 });
    await waitFor(() => expect(units()).toHaveValue(''));
    await expectClean();
  });
});

describe('bunurile terților', () => {
  const asset = (id: number): ThirdPartyAsset => ({
    id,
    kind: 1,
    offBalanceAccountCode: '8031',
    inventoryNumber: `BT ${String(id)}`,
    name: `Copiator ${String(id)}`,
    ownerPartnerId: 5,
    ownerName: 'Lessor',
    contractNumber: null,
    contractStart: null,
    contractEnd: null,
    declaredValue: '1500.50',
    locationId: 10,
    locationName: 'Depozit',
    employeeId: null,
    employeeName: null,
    receivedOn: '2026-01-10',
    returnedOn: null,
    status: 1,
    notes: null,
    rowVersion: 'A',
  });
  const open = async () => {
    const view = showScreen(<ThirdPartyAssetsPage />, { reads: { ...lookups, '/api/fixed-assets/third-party-assets': [asset(1), asset(2)] } });
    await screen.findByRole('row', { name: /BT 1/ });
    return view;
  };
  const edit = (id: number) => fireEvent.click(row(new RegExp(`BT ${String(id)}`)).getByRole('button', { name: t('common.edit') }));
  const giveBack = (id: number) => fireEvent.click(row(new RegExp(`BT ${String(id)}`)).getByRole('button', { name: t('fa.bt.return') }));
  const name = () => field(t('fa.bt.name'));

  it('fișa ține minte ce s-a scris până la salvarea reușită', async () => {
    await open();
    edit(1);
    await expectClean();
    type(name(), 'Copiator color');
    await expectSaveCycle(() => press(t('common.save')));
    expect(screen.queryByLabelText(t('fa.bt.name'))).toBeNull();
  });

  it('alt rând, restituirea și un bun nou întreabă; același rând nu', async () => {
    await open();
    edit(1);
    type(name(), 'Copiator color');
    await expectDirty();
    edit(1);
    noQuestion();
    for (const leave of [() => edit(2), () => giveBack(1), () => press(t('fa.bt.new'))]) {
      leave();
      await answerLeave(false);
      expect(name()).toHaveValue('Copiator color');
    }
    edit(2);
    await answerLeave(true);
    await waitFor(() => expect(name()).toHaveValue('Copiator 2'));
    await expectClean();
  });

  it('valoarea scrisă la un bun nou e păzită, iar „Anulează” nu întreabă', async () => {
    await open();
    press(t('fa.bt.new'));
    await expectClean();
    type(field(t('fa.bt.value')), '25');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });

  it('data restituirii se încheie numai cu restituirea reușită; alt rând întreabă', async () => {
    await open();
    giveBack(1);
    await expectClean();
    type(field(t('fa.bt.returnedOn')), '2026-11-30');
    await expectDirty();
    giveBack(2);
    await answerLeave(false);
    expect(field(t('fa.bt.returnedOn'))).toHaveValue('2026-11-30');
    const card = screen.getByRole('heading', { name: `${t('fa.bt.return')}: Copiator 1` }).closest('section') as HTMLElement;
    await expectSaveCycle(() => {
      fireEvent.click(within(card).getByRole('button', { name: t('fa.bt.return') }));
    });
    expect(writes.at(-1)?.body).toMatchObject({ id: 1, returnedOn: '2026-11-30' });
  });
});

describe('proiecția amortizării', () => {
  const forecast: DepreciationForecast = {
    fromMonth: '2027-01-01',
    toMonth: '2031-12-01',
    bookCode: 'BOOK',
    groups: [],
    years: [],
    months: [],
    constructions: [
      {
        constructionId: 1,
        number: 'INV-1',
        name: 'Hală',
        estimatedCommissioningDate: '2027-03-01',
        openAmount: '1000.00',
        assetGroupCode: '212',
        firstMonth: null,
        amountInHorizon: '0.00',
        missingLife: false,
      },
    ],
  };
  const date = () => field(t('fa.forecast.estimatedDateFor', { number: 'INV-1' }));
  const path = '/api/fixed-assets/depreciation-forecast';
  const estimated = (value: string): DepreciationForecast => ({
    ...forecast,
    constructions: forecast.constructions.map((c) => ({ ...c, estimatedCommissioningDate: value })),
  });
  const open = async () => {
    const view = showScreen(<DepreciationForecastPage />, {
      reads: { ...me('FixedAssets.Construction.Manage'), '/api/fixed-assets/depreciation-forecast': forecast },
    });
    await waitFor(() => expect(date()).toHaveValue('2027-03-01'));
    await expectClean();
    type(date(), '2027-06-01');
    await expectDirty();
    return view;
  };

  it('data schimbată și de un coleg oprește salvarea; după o recitire eșuată se vede cea de pe server', async () => {
    const { client } = await open();
    changeReads({ [path]: estimated('2027-09-01') });
    await rereadAll(client);
    press(t('common.save'));
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    type(date(), '2027-09-01');
    await expectClean();
    expect(screen.queryByText(t('app.changedByOther'))).toBeNull();
    type(date(), '2027-06-01');
    changeReads({
      [path]: () => {
        throw new Error('Fără rețea');
      },
    });
    press(t('common.save'));
    await expectClean();
    changeReads({ [path]: estimated('2027-09-01') });
    await rereadAll(client);
    await waitFor(() => expect(date()).toHaveValue('2027-09-01'));
  });

  it('data estimată se încheie numai cu salvarea reușită', async () => {
    await open();
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toMatchObject({ id: 1, estimatedCommissioningDate: '2027-06-01' });
  });

  it('fiecare filtru întreabă; „Rămân” păstrează filtrul și data', async () => {
    await open();
    const from = field(t('fa.forecast.from')) as HTMLInputElement;
    const start = from.value;
    type(from, '2099-01');
    await answerLeave(false);
    expect(from).toHaveValue(start);
    type(field(t('fa.forecast.book')), 'TAX');
    await answerLeave(false);
    expect(field(t('fa.forecast.book'))).toHaveValue('BOOK');
    type(field(t('fa.forecast.years')), '2');
    await answerLeave(false);
    expect(field(t('fa.forecast.years'))).toHaveValue('5');
    fireEvent.click(field(t('fa.forecast.includeConstructions')));
    await answerLeave(false);
    expect(field(t('fa.forecast.includeConstructions'))).toBeChecked();
    expect(date()).toHaveValue('2027-06-01');
  });

  it('„Renunț” la schimbarea regimului readuce data de pe server', async () => {
    await open();
    type(field(t('fa.forecast.book')), 'TAX');
    await answerLeave(true);
    await waitFor(() => expect(field(t('fa.forecast.book'))).toHaveValue('TAX'));
    await waitFor(() => expect(date()).toHaveValue('2027-03-01'));
    await expectClean();
  });
});

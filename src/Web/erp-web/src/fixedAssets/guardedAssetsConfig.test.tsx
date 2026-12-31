import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, refusedRow, showScreen, writes } from '../testing/formHarness';
import { AnalyticAllocationSection } from './AnalyticAllocationSection';
import { AssetGroupsPage } from './AssetGroupsPage';
import { DepreciationProfilesPage } from './DepreciationProfilesPage';
import { FixedAssetNomenclaturesTab } from './FixedAssetNomenclaturesTab';
import { FixedAssetSettingsTab } from './FixedAssetSettingsTab';
import type { AssetGroupEdit, DepreciationProfile, FixedAssetSettings, NomenclatureItem } from './fixedAssetsApi';
import { blankLabelFormat, blankSeries } from './LabelSettingsForms';

// Configurarea mijloacelor fixe nu pierde fără întrebare ce s-a scris în ea (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const user = {
  companyId: 0,
  permissions: ['FixedAssets.Configuration.Manage', 'FixedAssets.Nomenclature.Manage'],
  modules: [],
  companies: [],
} as unknown as CurrentUser;
const me = { '/api/core/me': user };

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const save = () => press(t('common.save'));
/** Primul câmp cu eticheta care începe așa: după ea pot urma ajutorul sau eroarea câmpului. */
const field = (label: TextKey, area: Pick<typeof screen, 'getAllByLabelText'> = screen) =>
  area.getAllByLabelText((text: string) => text.startsWith(t(label)))[0] as HTMLElement;
const card = (title: TextKey) => within(screen.getByRole('heading', { name: t(title) }).closest('section') as HTMLElement);

describe('grupele', () => {
  const group = (id: number): AssetGroupEdit => ({
    id,
    code: `G${String(id)}`,
    name: `Grupa ${String(id)}`,
    nature: 4,
    defaultClassificationId: null,
    assetAccountCode: '303',
    depreciationAccountCode: null,
    depreciationExpenseAccountCode: null,
    impairmentAccountCode: null,
    revaluationReserveAccountCode: null,
    revaluationAffectsTax: false,
    nonDeductibleShare: null,
    fiscalDepreciationCap: null,
    minCapitalizationAmount: null,
    allowBelowThreshold: false,
    componentPolicy: 0,
    trackSerialNumber: false,
    requireResponsible: true,
    requireLocation: true,
    labelFormatId: null,
    inventoryNumberSeriesId: null,
    isActive: true,
    books: [],
    rowVersion: 'A',
    intangibleKind: 0,
  });
  const open = async () => {
    let first = group(1);
    showScreen(<AssetGroupsPage />, {
      reads: {
        ...me,
        '/api/fixed-assets/groups': [group(1), group(2)],
        '/api/fixed-assets/groups/{id}': (init: { params: { path: { id: number } } }) => (init.params.path.id === 1 ? first : group(init.params.path.id)),
      },
      writes: {
        '/api/fixed-assets/groups/{id}': () => {
          first = { ...first, name: 'Scule', rowVersion: 'B' };
          return { id: 1, rowVersion: 'B' };
        },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'G1' }));
    await screen.findByRole('heading', { name: 'G1 Grupa 1' });
    await expectClean();
    type(field('fa.nom.name'), 'Scule');
    await expectDirty();
  };

  it('fișa grupei rămâne nesalvată până la salvarea reușită', async () => {
    await open();
    await expectSaveCycle(save);
    expect(await screen.findByRole('heading', { name: 'G1 Scule' })).toBeInTheDocument();
  });

  it('pleacă numai regimurile bifate: refuzul numește regimul, nu poziția lui (R260)', async () => {
    const book = (bookCode: string) => ({ bookCode, depreciationProfileId: 1, usefulLifeMonths: 60, minimumMonths: null });
    const accounts = { assetAccountCode: '205', depreciationAccountCode: '2805', depreciationExpenseAccountCode: '6811' };
    const tools = { ...group(1), ...accounts, nature: 2, books: ['BOOK', 'TAX'].map(book) } as unknown as AssetGroupEdit;
    showScreen(<AssetGroupsPage />, {
      reads: { ...me, '/api/fixed-assets/groups': [tools], '/api/fixed-assets/groups/{id}': tools },
      writes: { '/api/fixed-assets/groups/{id}': refusedRow({ 'books[1].usefulLifeMonths': 'Rândul 2: Durata: cel mult 600.' }) },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'G1' }));
    await screen.findByRole('heading', { name: 'G1 Grupa 1' });
    type(field('fa.nom.name'), 'Scule');
    save();
    expect(await screen.findByText(/Fiscal: Durata: cel mult 600\./)).toBeInTheDocument();
  });

  it('ce se scrie după o salvare a cărei recitire a eșuat e din nou nesalvat', async () => {
    await open();
    changeReads({
      '/api/fixed-assets/groups/{id}': () => {
        throw new Error('Fără rețea');
      },
    });
    save();
    await expectClean();
    expect(await screen.findByText(t('app.reloadError'), { exact: false })).toBeInTheDocument();
    type(field('fa.nom.name'), 'Scule mari');
    await expectDirty();
  });

  it('altă grupă și grupa nouă întreabă, grupa deschisă nu', async () => {
    await open();
    press('G1');
    noQuestion();
    for (const other of ['G2', t('fa.grp.new')]) {
      press(other);
      await answerLeave(false);
      expect(field('fa.nom.name')).toHaveValue('Scule');
    }
    press('G2');
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: 'G2 Grupa 2' })).toBeInTheDocument();
    await expectClean();
  });

  it('grupa nouă scrisă pe jumătate întreabă la alegerea alteia', async () => {
    await open();
    press(t('fa.grp.new'));
    await answerLeave(true);
    await screen.findByRole('heading', { name: t('fa.grp.newTitle') });
    await expectClean();
    type(field('fa.nom.code'), 'NOU');
    await expectDirty();
    press('G2');
    await answerLeave(false);
    expect(field('fa.nom.code')).toHaveValue('NOU');
  });
});

describe('profilurile de amortizare', () => {
  const profile = (id: number): DepreciationProfile => ({
    id,
    code: `P${String(id)}`,
    name: `Profil ${String(id)}`,
    method: 5,
    degressiveCoefficients: null,
    acceleratedFirstYearPct: null,
    switchToLinear: true,
    startConvention: 1,
    stopConvention: 1,
    roundingMode: 1,
    unitsBasis: null,
    allowedBooks: 3,
    defaultLifeMonths: null,
    isSystem: false,
    isActive: true,
    rowVersion: 'A',
  });
  const open = async () => {
    showScreen(<DepreciationProfilesPage />, { reads: { ...me, '/api/fixed-assets/depreciation-profiles': [profile(1), profile(2)] } });
    fireEvent.click(await screen.findByRole('button', { name: 'P1' }));
    await screen.findByRole('button', { name: t('fa.prof.copy') });
    await expectClean();
    type(field('fa.nom.name'), 'Liniar 5 ani');
    await expectDirty();
  };

  it('profilul rămâne nesalvat până la salvarea reușită', async () => {
    await open();
    await expectSaveCycle(save);
    expect(field('fa.nom.name')).toHaveValue('Liniar 5 ani');
  });

  it('alt profil, profilul nou și copia întreabă, profilul deschis nu', async () => {
    await open();
    press('P1');
    noQuestion();
    for (const other of ['P2', t('fa.prof.new'), t('fa.prof.copy')]) {
      press(other);
      await answerLeave(false);
      expect(field('fa.nom.name')).toHaveValue('Liniar 5 ani');
    }
    press(t('fa.prof.copy'));
    await answerLeave(true);
    // Copia pornește de la profilul salvat, nu de la ce s-a renunțat.
    await waitFor(() => expect(field('fa.nom.code')).toHaveValue('P1-2'));
    expect(field('fa.nom.name')).toHaveValue('Profil 1');
    await expectClean();
    // Copia neatinsă nu ține loc de profil nou.
    press(t('fa.prof.new'));
    expect(field('fa.nom.code')).toHaveValue('');
    noQuestion();
  });
});

describe('nomenclatoarele', () => {
  const item = (id: number, kind: string, code: string, reasonKind: number | null = null): NomenclatureItem => ({
    id,
    kind,
    code,
    name: `Valoarea ${code}`,
    reasonKind,
    intakeBehavior: null,
    flag: false,
    isSystem: false,
    isActive: true,
    rowVersion: 'A',
  });
  const nomenclatures = {
    items: [item(1, 'MODE', 'ACH'), item(2, 'MODE', 'DON'), item(3, 'REASON', 'UZURA', 1)],
    labelFormats: [
      { ...blankLabelFormat(), id: 11, code: 'MIC', name: 'Mic', rowVersion: 'A' },
      { ...blankLabelFormat(), id: 12, code: 'MARE', name: 'Mare', rowVersion: 'A' },
    ],
    inventoryNumberSeries: [
      { ...blankSeries(1), id: 21, prefix: 'MF', rowVersion: 'A' },
      { ...blankSeries(2), id: 22, prefix: 'OI', rowVersion: 'A' },
    ],
  };
  const section = (name: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(name) }));
  const edit = (row: string) =>
    fireEvent.click(within(screen.getByRole('cell', { name: row }).closest('tr') as HTMLElement).getByRole('button', { name: t('common.edit') }));
  const open = async (at?: TextKey) => {
    showScreen(<FixedAssetNomenclaturesTab user={user} />, { reads: { '/api/fixed-assets/nomenclatures': nomenclatures } });
    await screen.findByRole('tab', { name: t('fa.nom.section.MODE') });
    if (at !== undefined) {
      section(at);
    }
  };

  it.each([
    { what: 'valoarea', at: undefined, row: 'ACH', other: 'DON', label: 'fa.nom.name' },
    { what: 'formatul de etichetă', at: 'fa.nom.section.LABEL', row: 'MIC', other: 'MARE', label: 'fa.nom.code' },
    { what: 'seria', at: 'fa.nom.section.SERIES', row: 'MF', other: 'OI', label: 'fa.nom.prefix' },
  ] as const)('$what: alt rând și altă secțiune întreabă, salvarea reușită închide formularul', async ({ at, row, other, label }) => {
    await open(at);
    edit(row);
    await expectClean();
    type(field(label), 'Schimbat');
    await expectDirty();
    edit(row);
    noQuestion();
    edit(other);
    await answerLeave(false);
    section('fa.nom.section.CONDITION');
    await answerLeave(false);
    expect(field(label)).toHaveValue('Schimbat');
    await expectSaveCycle(save);
    await waitFor(() => expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull());
  });

  it('alt tip de motiv întreabă și, după „Renunț”, închide formularul', async () => {
    await open('fa.nom.section.REASON');
    edit('UZURA');
    type(field('fa.nom.name'), 'Schimbat');
    await expectDirty();
    type(field('fa.nom.reasonKind'), '2');
    await answerLeave(false);
    expect(field('fa.nom.reasonKind')).toHaveValue('1');
    expect(field('fa.nom.name')).toHaveValue('Schimbat');
    type(field('fa.nom.reasonKind'), '2');
    await answerLeave(true);
    await waitFor(() => expect(field('fa.nom.reasonKind')).toHaveValue('2'));
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });
});

describe('setările', () => {
  const settings: FixedAssetSettings = {
    ifrsBookEnabled: false,
    intakeFromInvoiceMode: 1,
    autoCommissionOnIntake: false,
    depreciationRunDay: 5,
    depreciationByCostCenter: false,
    depreciationPostingDetail: 1,
    conservationSuspendsBook: false,
    conservationSuspendsTax: false,
    revaluationMethod: 1,
    revaluationSurplusTransfer: 1,
    belowThresholdPolicy: 1,
    inUseTracking: 1,
    autoInUseFromStockIssue: false,
    inUseIndividualNumbers: false,
    requireApprovalKinds: '',
    componentDefault: 0,
    countRequiresScan: false,
    ifrsEnabledAt: null,
    rowVersion: 'A',
    capitalizeBorrowingCostsInBook: false,
    placementAccountAnalytics: 0,
    custodyAccountAnalytics: false,
    inUsePersonAnalytics: false,
    openingRequiresBalance: false,
    revaluationPolicyText: null,
    contributionReserveTaxable: false,
    labelLinkBaseUrl: null,
  };
  const open = async () => {
    const view = showScreen(<FixedAssetSettingsTab user={user} />, {
      reads: { '/api/fixed-assets/settings': settings },
      writes: { '/api/fixed-assets/settings': 'B' },
    });
    await screen.findByRole('heading', { name: t('fa.cfg.title') });
    await expectClean();
    return view;
  };

  it('setările rămân nesalvate până la salvarea reușită', async () => {
    await open();
    type(field('fa.cfg.runDay'), '12');
    fireEvent.click(field('fa.cfg.autoCommission'));
    fireEvent.click(screen.getByRole('checkbox', { name: t('fa.approval.DISPOSAL') }));
    await expectSaveCycle(save);
    expect(writes.at(-1)?.body).toMatchObject({
      depreciationRunDay: 12,
      autoCommissionOnIntake: true,
      requireApprovalKinds: 'DISPOSAL',
      rowVersion: 'A',
    });
  });

  it('o recitire păstrează setarea scrisă și aduce schimbarea altcuiva', async () => {
    const { client } = await open();
    type(field('fa.cfg.runDay'), '12');
    await expectDirty();
    changeReads({ '/api/fixed-assets/settings': { ...settings, countRequiresScan: true, rowVersion: 'C' } });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(field('fa.cfg.countScan')).toBeChecked());
    expect(field('fa.cfg.runDay')).toHaveValue('12');
    save();
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ depreciationRunDay: 12, countRequiresScan: true, rowVersion: 'C' });
  });

  it.each([
    { what: 'pragul de capitalizare', title: 'fa.threshold.title', add: 'fa.threshold.add' },
    { what: 'salariul minim', title: 'fa.cfg.wages', add: 'fa.cfg.wageAdd' },
  ] as const)('$what: rândul scris se golește numai după adăugarea reușită', async ({ title, add }) => {
    await open();
    const section = card(title);
    type(field('fa.threshold.amount', section), '5.000,00');
    await expectDirty();
    type(field('fa.threshold.validFrom', section), '2027-01-01');
    type(field('fa.threshold.reference', section), 'HG 1/2027');
    await expectSaveCycle(() => {
      fireEvent.click(section.getByRole('button', { name: t(add) }));
    });
    expect(field('fa.threshold.amount', section)).toHaveValue('');
    expect(field('fa.threshold.reference', section)).toHaveValue('');
  });
});

describe('repartizarea pe analitice', () => {
  const allocation = {
    id: 1,
    number: 'RA-1',
    allocationDate: '2026-12-01',
    status: 3,
    notes: null,
    reversalDate: null,
    assetCount: 1,
    grossValue: '100.00',
    accumulatedDepreciation: '0.00',
    rowVersion: 'A',
  };
  const line = { assetId: 1, inventoryNumber: 'MF-1', name: 'Hală', accountAnalytic: '212.01', grossValue: '100.00', accumulatedDepreciation: '0.00' };
  const preview = { '/api/fixed-assets/analytic-allocations/preview': [line] };

  it('data și observațiile se încheie numai cu repartizarea reușită', async () => {
    showScreen(<AnalyticAllocationSection canSave />, { reads: preview });
    await waitFor(() => expect(screen.getByRole('button', { name: t('fa.alloc.create') })).toBeEnabled());
    await expectClean();
    type(field('fa.alloc.notes'), 'La activare');
    type(field('fa.alloc.date'), '2026-12-15');
    await waitFor(() => expect(screen.getByRole('button', { name: t('fa.alloc.create') })).toBeEnabled());
    await expectSaveCycle(() => press(t('fa.alloc.create')));
    expect(field('fa.alloc.notes')).toHaveValue('');
  });

  it('motivul stornării rămâne până la stornarea reușită', async () => {
    let status = 3;
    showScreen(<AnalyticAllocationSection canSave />, {
      reads: { ...preview, '/api/fixed-assets/analytic-allocations': () => [{ ...allocation, status }] },
      writes: {
        '/api/fixed-assets/analytic-allocations/{id}/reverse': () => {
          status = 8;
          return {};
        },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('fa.alloc.reverse') }));
    await expectClean();
    type(field('fa.doc.reason'), 'Loc greșit');
    await expectSaveCycle(() => press(t('fa.alloc.reverse')));
    noQuestion();
  });
});

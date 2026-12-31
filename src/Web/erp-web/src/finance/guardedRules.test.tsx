import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { reloadErrorDelay } from '../components/ReloadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  held,
  noQuestion,
  refusedRow,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AccountingPeriodsPage } from './AccountingPeriodsPage';
import { MappingRulesPage } from './MappingRulesPage';
import { MatchingRulesPage } from './MatchingRulesPage';
import { PostingModelsPage } from './PostingModelsPage';
import { ReferenceRatesTab } from './ReferenceRatesTab';

// Regulile și configurările contabile nu pierd fără întrebare ce s-a scris în ele (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const field = (name: string) => screen.getByLabelText(name);
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));

/** Citire eșuată, ca la o rețea căzută. */
const unreachable = () => {
  throw new Error('Fără rețea');
};

/** Recitirea listei întârziată până la `open()`. */
const slowly = (value: unknown) => {
  const { gate, open } = held();
  return {
    open,
    read: async () => {
      await gate;
      return value;
    },
  };
};

describe('regulile de mapare', () => {
  const rule = (id: number, priority: number, note: string) => ({
    id,
    priority,
    sourceKind: 1,
    sourceAccountId: 11,
    sourceAccountCode: '628',
    sourceFrom: null,
    sourceTo: null,
    sourceAccounts: [],
    side: 0,
    partnerKind: null,
    partnerName: null,
    dimensionType: null,
    dimensionCondition: 0,
    dimensionValueId: null,
    currencyCode: null,
    balanceSign: 0,
    validFrom: '2026-01-01',
    validTo: null,
    isActive: true,
    note,
    targets: [{ accountId: 11, code: `T${String(id)}`, name: 'Țintă', percent: '100' }],
    rowVersion: `A${String(id)}`,
  });
  const rulesPath = '/api/finance/charts/{id}/rules';
  const charts = [
    { id: 1, kind: 2, code: 'IFRS', name: 'IFRS' },
    { id: 2, kind: 2, code: 'MGMT', name: 'Management' },
  ];
  const reads = {
    '/api/finance/charts': charts,
    [rulesPath]: [rule(1, 10, 'Prima'), rule(2, 20, 'A doua')],
    '/api/finance/gl-accounts': [{ id: 11, code: '628', name: 'Servicii', isPostable: true, isActive: true, level: 3 }],
    '/api/core/dimensions': { values: [] },
  };
  const permissions = ['Fin.Mapping.Manage'];
  const show = () => showScreen(<MappingRulesPage />, { reads, permissions, writes: { [`${rulesPath}/{ruleId}`]: { id: 1, rowVersion: 'NOU' } } });
  /** Salvarea așteaptă planul românesc, în care caută contul sursă. */
  const chartRead = () => waitFor(() => expect(screen.getByRole('button', { name: t('common.save') })).toBeEnabled());
  const openFirst = async () => {
    const view = show();
    fireEvent.click(await screen.findByText(/T1/));
    await screen.findByDisplayValue('Prima');
    await chartRead();
    await expectClean();
    return view;
  };

  it('până se citește planul românesc salvarea e oprită, ca un cont bun să nu pară inexistent', async () => {
    const chart = held();
    showScreen(<MappingRulesPage />, {
      reads: {
        ...reads,
        '/api/finance/gl-accounts': async (init?: { params: { query: { chartId?: number } } }) => {
          if (init?.params.query.chartId === undefined) await chart.gate;
          return reads['/api/finance/gl-accounts'];
        },
      },
      permissions,
      writes: { [`${rulesPath}/{ruleId}`]: { id: 1, rowVersion: 'NOU' } },
    });
    fireEvent.click(await screen.findByText(/T1/));
    type(await screen.findByLabelText(t('map.note')), 'Schimbată');
    await expectDirty();
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
    press(t('common.save'));
    expect(screen.queryByText(t('map.unknownSource'))).toBeNull();
    // Regula pe interval de conturi nu caută în plan.
    type(field(t('map.sourceKind')), '2');
    expect(screen.getByRole('button', { name: t('common.save') })).toBeEnabled();
    type(field(t('map.sourceKind')), '1');
    expect(screen.getByRole('button', { name: t('common.save') })).toBeDisabled();
    await chart.open();
    await chartRead();
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('regula deschisă cere confirmare la altă regulă, la una nouă și la alt plan, până la salvarea reușită', async () => {
    await openFirst();
    type(field(t('map.note')), 'Schimbată');
    await expectDirty();
    fireEvent.click(screen.getByText(/T2/));
    await answerLeave(false);
    press(t('map.new'));
    await answerLeave(false);
    type(field(t('map.chart')), '2');
    await answerLeave(false);
    expect(field(t('map.chart'))).toHaveValue('1');
    fireEvent.click(screen.getByText(/T1/));
    await settle();
    noQuestion();
    expect(field(t('map.note'))).toHaveValue('Schimbată');
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('procentul se vede și se scrie cu virgulă, dar pleacă în formatul serverului', async () => {
    showScreen(<MappingRulesPage />, {
      reads: { ...reads, [rulesPath]: [{ ...rule(1, 10, 'Prima'), targets: [{ accountId: 11, code: 'T1', name: 'Țintă', percent: '62.50' }] }] },
      permissions,
      writes: { [`${rulesPath}/{ruleId}`]: { id: 1, rowVersion: 'NOU' } },
    });
    fireEvent.click(await screen.findByText(/T1/));
    const percent = await screen.findByLabelText(t('map.percent'));
    expect(percent).toHaveDisplayValue(/^62,50?$/);
    type(percent, '37,5');
    await chartRead();
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toMatchObject({ targets: [{ accountId: 11, percent: '37.5' }] });
  });

  it('refuzul pe o țintă spune numărul ei din ecran, și când rândurile goale nu se trimit (R260)', async () => {
    const empty = { accountId: '', code: '', name: '', percent: '' };
    showScreen(<MappingRulesPage />, {
      reads: { ...reads, [rulesPath]: [{ ...rule(1, 10, 'Prima'), targets: [empty, { accountId: 11, code: 'T1', name: 'Țintă', percent: '100' }] }] },
      permissions,
      writes: { [`${rulesPath}/{ruleId}`]: refusedRow({ 'targets[0].percent': 'Rândul 1: Procentul: între 0 și 100.' }) },
    });
    fireEvent.click(await screen.findByText(/T1/));
    type(await screen.findByLabelText(t('map.note')), 'Schimbată');
    await chartRead();
    press(t('common.save'));
    expect(await screen.findByText('Rândul 2: Procentul: între 0 și 100.')).toBeInTheDocument();
  });

  it('„Renunț” deschide regula aleasă, respectiv alt plan', async () => {
    await openFirst();
    type(field(t('map.note')), 'De aruncat');
    await expectDirty();
    fireEvent.click(screen.getByText(/T2/));
    await answerLeave(true);
    expect(await screen.findByDisplayValue('A doua')).toBeInTheDocument();
    type(field(t('map.note')), 'De aruncat');
    await expectDirty();
    type(field(t('map.chart')), '2');
    await answerLeave(true);
    expect(await screen.findByText(t('map.pick'))).toBeInTheDocument();
    expect(field(t('map.chart'))).toHaveValue('2');
    await expectClean();
  });

  it('regula nouă se încheie numai cu salvarea reușită', async () => {
    show();
    await screen.findByText(/T1/);
    press(t('map.new'));
    await screen.findByRole('heading', { name: t('map.new') });
    await waitFor(() => expect(within(field(t('map.col.target'))).getAllByRole('option')).toHaveLength(2));
    await chartRead();
    await expectClean();
    type(field(t('map.source.1')), '628');
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.call).toBe(`POST ${rulesPath}`);
  });

  it('regula nouă: ecranul e blocat până la recitirea listei, apoi se poate deschide alta', async () => {
    show();
    await screen.findByText(/T1/);
    press(t('map.new'));
    await waitFor(() => expect(within(field(t('map.col.target'))).getAllByRole('option')).toHaveLength(2));
    await chartRead();
    type(field(t('map.source.1')), '628');
    const list = slowly(reads[rulesPath]);
    changeReads({ [rulesPath]: list.read });
    press(t('common.save'));
    await expectLockedUntil(list.open);
    await expectClean();
    fireEvent.click(screen.getByText(/T1/));
    await screen.findByDisplayValue('Prima');
  });

  it('mutarea din listă nu întreabă, păstrează ce s-a scris, iar salvarea ia locul și versiunea noi', async () => {
    await openFirst();
    type(field(t('map.note')), 'Schimbată');
    await expectDirty();
    changeReads({ [rulesPath]: [{ ...rule(2, 10, 'A doua') }, { ...rule(1, 20, 'Prima'), rowVersion: 'MUTAT' }] });
    fireEvent.click(screen.getAllByRole('button', { name: t('map.down') })[0] as HTMLElement);
    await waitFor(() => expect(field(t('map.col.priority'))).toHaveValue(20));
    noQuestion();
    expect(field(t('map.note'))).toHaveValue('Schimbată');
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ priority: 20, note: 'Schimbată', rowVersion: 'MUTAT' });
  });

  it('prioritatea salvată nu redevine modificare după reîncărcare', async () => {
    await openFirst();
    type(field(t('map.col.priority')), '30');
    await expectDirty();
    changeReads({ [rulesPath]: [rule(2, 20, 'A doua'), { ...rule(1, 30, 'Prima'), rowVersion: 'NOU' }] });
    press(t('common.save'));
    await screen.findByRole('cell', { name: '30' });
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    expect(field(t('map.col.priority'))).toHaveValue(30);
  });

  it('mutarea unei reguli neatinse nu e o modificare; Enter pe săgeată nu alege rândul', async () => {
    await openFirst();
    changeReads({ [rulesPath]: [{ ...rule(2, 10, 'A doua') }, { ...rule(1, 20, 'Prima'), rowVersion: 'MUTAT' }] });
    fireEvent.click(screen.getAllByRole('button', { name: t('map.down') })[0] as HTMLElement);
    await waitFor(() => expect(field(t('map.col.priority'))).toHaveValue(20));
    await expectClean();
    type(field(t('map.note')), 'Schimbată');
    await expectDirty();
    fireEvent.keyDown(screen.getAllByRole('button', { name: t('map.up') })[0] as HTMLElement, { key: 'Enter' });
    await settle();
    noQuestion();
    fireEvent.keyDown(screen.getByText(/T2/).closest('tr') as HTMLElement, { key: 'Enter' });
    await answerLeave(false);
  });

  it('o reîncărcare eșuată arată eroarea și păstrează formularul', async () => {
    const { client } = await openFirst();
    type(field(t('map.note')), 'Schimbată');
    await expectDirty();
    changeReads(Object.fromEntries(Object.keys(reads).map((path) => [path, unreachable])));
    await act(() => client.invalidateQueries());
    // Planurile, regulile, conturile românești, conturile planului și dimensiunile.
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(5));
    expect(field(t('map.note'))).toHaveValue('Schimbată');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('alt prim plan după reîncărcare nu mută fișa deschisă', async () => {
    const { client } = await openFirst();
    type(field(t('map.note')), 'Schimbată');
    await expectDirty();
    changeReads({ '/api/finance/charts': [{ id: 3, kind: 2, code: 'AAA', name: 'Alt plan' }, ...charts] });
    await act(() => client.invalidateQueries());
    await screen.findByRole('option', { name: /Alt plan/ });
    expect(field(t('map.chart'))).toHaveValue('1');
    expect(field(t('map.note'))).toHaveValue('Schimbată');
  });

  it('fără drept de editare nu are ce păzi', async () => {
    showScreen(<MappingRulesPage />, { reads });
    fireEvent.click(await screen.findByText(/T1/));
    await screen.findByDisplayValue('Prima');
    type(field(t('map.note')), 'x');
    await settle();
    expect(unsavedChanges.any()).toBe(false);
  });
});

describe('regulile de potrivire', () => {
  const rule = (id: number, priority: number, name: string) => ({
    id,
    priority,
    name,
    treasuryAccountId: null,
    direction: null,
    counterpartyIban: null,
    counterpartyFiscalCode: null,
    remittanceContains: null,
    bankTransactionCode: null,
    amountFrom: null,
    amountTo: null,
    operationTypeId: 4,
    operationTypeCode: 'COMISION',
    partnerId: null,
    partnerName: null,
    costCenterId: null,
    projectId: null,
    noteTemplate: null,
    autoValidate: false,
    createdFromLineId: null,
    isActive: true,
    usageCount: 0,
    rowVersion: `A${String(id)}`,
  });
  const path = '/api/finance/matching-rules';
  const reads = {
    [path]: [rule(1, 10, 'Comisioane'), rule(2, 20, 'Dobânzi')],
    '/api/finance/bank-lookups': { accounts: [], operationTypes: [{ id: 4, code: 'COMISION', name: 'Comision', requiresPartner: false }] },
  };
  const show = async () => {
    const view = showScreen(<MatchingRulesPage />, {
      reads,
      permissions: ['Fin.BankRule.Manage'],
      writes: { [`${path}/{id}`]: { id: 1, rowVersion: 'NOU' }, [path]: { id: 2, rowVersion: 'A2' } },
    });
    expect(await screen.findByLabelText(t('rules.name'))).toHaveValue('Comisioane');
    await expectClean();
    return view;
  };
  const note = () => field(t('rules.note'));

  it('regula deschisă cere confirmare la altă regulă și la una nouă, până la salvarea reușită', async () => {
    await show();
    type(note(), 'Scrisă');
    await expectDirty();
    fireEvent.click(screen.getByText('Dobânzi'));
    await answerLeave(false);
    press(t('rules.new'));
    await answerLeave(false);
    expect(note()).toHaveValue('Scrisă');
    await expectSaveCycle(() => press(t('common.save')));
    type(note(), 'Din nou');
    await expectDirty();
    fireEvent.click(screen.getByText('Dobânzi'));
    await answerLeave(true);
    await waitFor(() => expect(field(t('rules.name'))).toHaveValue('Dobânzi'));
    await expectClean();
  });

  it('regula nouă se încheie numai cu salvarea reușită, apoi rămâne deschisă cea creată', async () => {
    await show();
    press(t('rules.new'));
    await waitFor(() => expect(field(t('rules.name'))).toHaveValue(''));
    await expectClean();
    type(field(t('rules.name')), 'Nouă');
    await expectSaveCycle(() => press(t('common.save')));
    await waitFor(() => expect(field(t('rules.name'))).toHaveValue('Dobânzi'));
  });

  it('regula nouă: ecranul e blocat până la recitirea listei, apoi se poate deschide alta', async () => {
    await show();
    press(t('rules.new'));
    await waitFor(() => expect(field(t('rules.name'))).toHaveValue(''));
    type(field(t('rules.name')), 'Nouă');
    const list = slowly(reads[path]);
    changeReads({ [path]: list.read });
    press(t('common.save'));
    await expectLockedUntil(list.open);
    await expectClean();
    fireEvent.click(screen.getByText('Comisioane'));
    await waitFor(() => expect(field(t('rules.name'))).toHaveValue('Comisioane'));
  });

  it('a doua salvare pleacă de la versiunea și starea salvate', async () => {
    await show();
    changeReads({ [path]: [{ ...rule(1, 10, 'Comisioane'), isActive: false, rowVersion: 'NOU' }, rule(2, 20, 'Dobânzi')] });
    type(note(), 'Scrisă');
    await expectDirty();
    press(t('rules.deactivate'));
    await expectClean();
    // Dezactivată, regula iese din lista „Active”, dar fișa ei rămâne deschisă.
    await waitFor(() => expect(screen.queryByText('Comisioane', { selector: 'strong' })).toBeNull());
    expect(field(t('rules.name'))).toHaveValue('Comisioane');
    expect(screen.getByRole('button', { name: t('rules.activate') })).toBeInTheDocument();
    type(note(), 'Din nou');
    await expectDirty();
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ isActive: false, noteTemplate: 'Din nou', rowVersion: 'NOU' });
  });

  const reordered = [
    { ...rule(2, 10, 'Dobânzi'), rowVersion: 'MUTAT2' },
    { ...rule(1, 20, 'Comisioane'), rowVersion: 'MUTAT1' },
  ];

  it('reordonarea păstrează ce s-a scris, iar salvarea ia prioritatea și versiunea noi', async () => {
    await show();
    changeReads({ [path]: reordered });
    press(t('rules.down', { name: 'Comisioane' }));
    await waitFor(() => expect(field(t('rules.col.priority'))).toHaveValue(20));
    await expectClean();
    type(note(), 'Scrisă');
    await expectDirty();
    changeReads({ [path]: reads[path] });
    press(t('rules.up', { name: 'Comisioane' }));
    await waitFor(() => expect(field(t('rules.col.priority'))).toHaveValue(10));
    noQuestion();
    expect(note()).toHaveValue('Scrisă');
    press(t('common.save'));
    await expectClean();
    expect(writes.at(-1)?.body).toMatchObject({ priority: 10, noteTemplate: 'Scrisă', rowVersion: 'A1' });
  });

  it('prioritatea salvată nu redevine modificare după reîncărcare', async () => {
    await show();
    type(field(t('rules.col.priority')), '30');
    await expectDirty();
    changeReads({ [path]: [rule(2, 20, 'Dobânzi'), { ...rule(1, 30, 'Comisioane'), rowVersion: 'NOU' }] });
    press(t('common.save'));
    await screen.findByRole('cell', { name: /^30/ });
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    expect(field(t('rules.col.priority'))).toHaveValue(30);
  });

  it('prioritatea scrisă de utilizator rămâne la reordonare', async () => {
    await show();
    type(field(t('rules.col.priority')), '55');
    await expectDirty();
    changeReads({ [path]: reordered });
    press(t('rules.down', { name: 'Comisioane' }));
    await screen.findByRole('cell', { name: /^20/ });
    expect(field(t('rules.col.priority'))).toHaveValue(55);
    expect(unsavedChanges.any()).toBe(true);
  });

  it('regula schimbată de altcineva păstrează versiunea veche, ca salvarea să fie refuzată', async () => {
    const { client } = await show();
    type(note(), 'Scrisă');
    await expectDirty();
    changeReads({ [path]: [{ ...rule(1, 10, 'Redenumită'), rowVersion: 'ALTCINEVA' }, rule(2, 20, 'Dobânzi')] });
    await act(() => client.invalidateQueries());
    await screen.findByText('Redenumită', { selector: 'strong' });
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ name: 'Comisioane', rowVersion: 'A1' });
  });

  it('alt filtru sau o reîncărcare eșuată nu iau formularul, iar eroarea se vede', async () => {
    const { client } = await show();
    type(note(), 'Scrisă');
    await expectDirty();
    press(t('rules.filter.inactive'));
    expect(await screen.findByText(t('rules.empty'))).toBeInTheDocument();
    expect(note()).toHaveValue('Scrisă');
    changeReads({ [path]: unreachable, '/api/finance/bank-lookups': unreachable });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
    expect(note()).toHaveValue('Scrisă');
    expect(unsavedChanges.any()).toBe(true);
  });
});

describe('modelele de contare', () => {
  const line = (side: number) => ({
    component: 'Amount',
    filterVatCategory: null,
    filterOperationTypeCode: null,
    side,
    sign: 1,
    accountKey: 'Fixed',
    defaultAccountCode: side === 1 ? '628' : '401',
    copyDimensions: 63,
    groupBy: 1,
    descriptionTemplate: null,
  });
  const variant = (id: number, name: string, change: object = {}) => ({
    id,
    priority: id,
    name,
    isActive: true,
    requiredFlags: null,
    forbiddenFlags: null,
    partnerKind: null,
    documentType: null,
    validFrom: '2026-01-01',
    validTo: null,
    entryCount: 0,
    previousVariantId: null,
    lines: [line(1), line(2)],
    rowVersion: `A${String(id)}`,
    ...change,
  });
  const model = (id: number, name: string, variants = [variant(11, 'Standard'), variant(12, 'Extern', { previousVariantId: 11 })]) => ({
    id,
    name,
    eventType: `Eveniment${String(id)}`,
    isSystem: true,
    journalCode: 'DV',
    journalName: 'Diverse',
    variantCount: variants.length,
    variants,
    documentTypes: [],
    accountKeys: [{ code: 'Fixed', name: 'Cont fix', chain: '' }],
  });
  const modelPath = '/api/finance/posting-models/{id}';
  const byId = (first: object) => (init: { params: { path: { id: number } } }) => (init.params.path.id === 1 ? first : model(2, 'Plăți'));
  const reads = {
    '/api/finance/posting-models': [model(1, 'Încasări'), model(2, 'Plăți')],
    [modelPath]: byId(model(1, 'Încasări')),
    '/api/finance/journals': [
      { id: 5, code: 'DV', name: 'Diverse', companyId: null, isActive: true },
      { id: 6, code: 'BK', name: 'Bancă', companyId: null, isActive: true },
    ],
  };
  const show = async (first: object = model(1, 'Încasări')) => {
    const view = showScreen(<PostingModelsPage />, {
      reads: { ...reads, [modelPath]: byId(first) },
      permissions: ['Fin.PostingModel.Manage'],
      writes: {
        '/api/finance/posting-variants/{id}/lines': { id: 11, rowVersion: 'NOU' },
        '/api/finance/posting-variants/{id}': { id: 11, rowVersion: 'NOU' },
        '/api/finance/posting-models/{id}/variants': 12,
        '/api/finance/posting-models': 2,
      },
    });
    await screen.findByRole('button', { name: t('models.edit') });
    await expectClean();
    return view;
  };
  const account = () => screen.getAllByLabelText(t('models.default'))[0] as HTMLElement;
  const chip = (name: RegExp) => within(screen.getByRole('group', { name: t('models.variant') })).getByRole('button', { name });
  const historyRow = (name: RegExp) => screen.getByRole('cell', { name }).closest('tr') as HTMLElement;
  const editLines = () => {
    press(t('models.edit'));
    type(account(), '6281');
  };

  it('simularea refuzată (nota nu există) se spune o singură dată, lângă numărul notei (R241)', async () => {
    await show();
    changeReads({
      '/api/finance/journal-entries/{id}/simulation': () => {
        throw new ApiError(400, { detail: 'Nota nu are document sursă.' });
      },
    });
    type(screen.getByLabelText(t('models.entryId')), '12');
    press(t('models.simulate'));
    expect(await screen.findByText('Nota nu are document sursă.')).toBeInTheDocument();
    await act(() => new Promise((resolve) => setTimeout(resolve, reloadErrorDelay + 100)));
    expect(screen.getAllByRole('alert')).toHaveLength(1);
  });

  it('liniile variantei cer confirmare la alt model, altă variantă și la formularele noi, până la salvarea reușită', async () => {
    await show();
    press(t('models.edit'));
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    type(account(), '6281');
    await expectDirty();
    for (const leave of [
      () => fireEvent.click(screen.getByText('Plăți')),
      () => fireEvent.click(chip(/Extern/)),
      () => fireEvent.click(historyRow(/Extern/)),
      () => press(t('models.newVariant')),
      () => press(t('models.newModel')),
    ]) {
      leave();
      await answerLeave(false);
      expect(account()).toHaveValue('6281');
    }
    fireEvent.click(chip(/Standard/));
    await settle();
    noQuestion();
    await expectSaveCycle(() => press(t('common.save')));
  });

  it.each([
    ['altă variantă', () => fireEvent.click(chip(/Extern/)), () => screen.findByText(t('models.edit'))],
    ['din istoric', () => fireEvent.click(historyRow(/Extern/)), () => screen.findByText(t('models.edit'))],
    ['varianta nouă', () => press(t('models.newVariant')), () => screen.findByRole('button', { name: t('models.createVariant') })],
    ['modelul nou', () => press(t('models.newModel')), () => screen.findByRole('button', { name: t('models.createModel') })],
    ['alt model', () => fireEvent.click(screen.getByText('Plăți')), () => screen.findByRole('heading', { name: /Plăți/ })],
  ])('„Renunț” continuă: %s', async (_name, leave, arrived) => {
    await show();
    editLines();
    await expectDirty();
    leave();
    await answerLeave(true);
    expect(await arrived()).toBeInTheDocument();
    expect(screen.queryByDisplayValue('6281')).toBeNull();
    await expectClean();
  });

  it('„Anulează” readuce liniile și data propusă, fără întrebare', async () => {
    await show(model(1, 'Încasări', [variant(11, 'Standard', { entryCount: 3 })]));
    editLines();
    const from = () => screen.getByLabelText('data');
    const proposed = (from() as HTMLInputElement).value;
    type(from(), '2099-02-01');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
    press(t('models.edit'));
    expect(account()).toHaveValue('628');
    expect(from()).toHaveValue(proposed);
    await expectClean();
    type(from(), '2099-02-01');
    await expectDirty();
  });

  it('condițiile variantei', async () => {
    await show();
    press(t('models.editConditions'));
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    type(field(t('models.requiredFlags')), 'AVANS');
    await expectDirty();
    fireEvent.click(chip(/Extern/));
    await answerLeave(false);
    expect(field(t('models.requiredFlags'))).toHaveValue('AVANS');
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('varianta nouă rămâne pe ecran la alegerea altei variante și se încheie la creare', async () => {
    await show();
    press(t('models.newVariant'));
    await screen.findByRole('button', { name: t('models.createVariant') });
    await expectClean();
    type(field(t('models.variantName')), 'Avansuri');
    await expectDirty();
    fireEvent.click(chip(/Extern/));
    await settle();
    noQuestion();
    expect(field(t('models.variantName'))).toHaveValue('Avansuri');
    fireEvent.click(screen.getByText('Plăți'));
    await answerLeave(false);
    await expectSaveCycle(() => press(t('models.createVariant')));
  });

  it('modelul nou: jurnalul propus nu e o modificare, alt model întreabă, crearea îl încheie', async () => {
    await show();
    press(t('models.newModel'));
    await waitFor(() => expect(field(t('models.journalPick'))).toHaveValue('DV'));
    await expectClean();
    type(field(t('models.eventType')), 'AvansPrimit');
    type(field(t('models.modelName')), 'Avans primit');
    screen.getAllByLabelText(t('models.default')).forEach((input) => type(input, '419'));
    await expectDirty();
    fireEvent.click(screen.getByText('Plăți'));
    await answerLeave(false);
    expect(field(t('models.modelName'))).toHaveValue('Avans primit');
    await expectSaveCycle(() => press(t('models.createModel')));
    expect(await screen.findByRole('heading', { name: /Plăți/ })).toBeInTheDocument();
  });

  it.each<[string, () => void | Promise<void>]>([
    [
      'liniile salvate',
      () => {
        editLines();
        press(t('common.save'));
      },
    ],
    [
      'condițiile salvate',
      () => {
        press(t('models.editConditions'));
        type(field(t('models.requiredFlags')), 'AVANS');
        press(t('common.save'));
      },
    ],
    [
      'modelul nou',
      async () => {
        press(t('models.newModel'));
        type(await screen.findByLabelText(t('models.eventType')), 'AvansPrimit');
        type(field(t('models.modelName')), 'Avans primit');
        screen.getAllByLabelText(t('models.default')).forEach((input) => type(input, '419'));
        // Butonul așteaptă lista jurnalelor, din care se propune jurnalul.
        await waitFor(() => expect(screen.getByRole('button', { name: t('models.createModel') })).toBeEnabled());
        press(t('models.createModel'));
      },
    ],
  ])('%s: ecranul e blocat până la recitire', async (_name, save) => {
    await show();
    const list = slowly(reads['/api/finance/posting-models']);
    changeReads({ '/api/finance/posting-models': list.read });
    await save();
    await expectLockedUntil(list.open);
    await expectClean();
  });

  it('„Anulează” la modelul nou închide formularul fără întrebare', async () => {
    await show();
    press(t('models.newModel'));
    type(await screen.findByLabelText(t('models.modelName')), 'De aruncat');
    await expectDirty();
    press(t('common.cancel'));
    expect(await screen.findByRole('heading', { name: /Încasări/ })).toBeInTheDocument();
    noQuestion();
    await expectClean();
  });

  it('căutarea și o reîncărcare eșuată nu iau liniile începute, iar eroarea se vede', async () => {
    const { client } = await show();
    editLines();
    await expectDirty();
    type(screen.getByPlaceholderText(t('models.search')), 'plăți');
    await waitFor(() => expect(screen.queryByRole('cell', { name: /Încasări/ })).toBeNull());
    expect(account()).toHaveValue('6281');
    changeReads({ [modelPath]: unreachable, '/api/finance/posting-models': unreachable });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getAllByText(/Fără rețea/)).toHaveLength(2));
    expect(account()).toHaveValue('6281');
    expect(unsavedChanges.any()).toBe(true);
  });

  it.each([
    ['liniile', () => editLines(), '6281'],
    [
      'condițiile',
      () => {
        press(t('models.editConditions'));
        type(field(t('models.requiredFlags')), 'AVANS');
      },
      'AVANS',
    ],
  ])('altă variantă activată între timp nu închide %s', async (_name, edit, value) => {
    const inactive = variant(10, 'Veche', { isActive: false });
    const { client } = await show(model(1, 'Încasări', [inactive, variant(11, 'Standard')]));
    edit();
    await expectDirty();
    changeReads({ [modelPath]: byId(model(1, 'Încasări', [{ ...inactive, isActive: true, rowVersion: 'B' }, variant(11, 'Standard')])) });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(chip(/Veche/)).not.toHaveTextContent(t('models.inactive')));
    expect(screen.getByDisplayValue(value)).toBeInTheDocument();
  });
});

describe('ratele de referință', () => {
  const show = () =>
    showScreen(<ReferenceRatesTab />, { reads: { '/api/finance/reference-rates': [{ validFrom: '2026-01-01', rate: '6.50', legalRate: '14.50' }] } });

  it('rata scrisă se încheie numai cu adăugarea ei, nu cu ștergerea alteia', async () => {
    const { router } = show();
    const remove = await screen.findByRole('button', { name: t('pen.rateDelete') });
    await expectClean();
    type(field(t('pen.rateValue')), '6,75');
    await expectDirty();
    fireEvent.click(remove);
    await waitFor(() => expect(writes).toHaveLength(1));
    await settle();
    expect(unsavedChanges.any()).toBe(true);
    expect(field(t('pen.rateValue'))).toHaveValue('6,75');
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    await expectSaveCycle(() => press(t('pen.rateAdd')));
  });

  it('data schimbată e o modificare, iar o reîncărcare eșuată o păstrează', async () => {
    const { client } = show();
    await screen.findByRole('button', { name: t('pen.rateDelete') });
    type(screen.getByLabelText('data'), '2099-01-01');
    await expectDirty();
    changeReads({ '/api/finance/reference-rates': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.getByLabelText('data')).toHaveValue('2099-01-01');
  });
});

describe('anul financiar nou', () => {
  const open = async () => {
    const view = showScreen(<AccountingPeriodsPage />, { reads: {}, permissions: ['Fin.FiscalYear.Close'] });
    fireEvent.click(await screen.findByRole('button', { name: t('period.newYear') }));
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    return view;
  };

  it('valorile propuse nu întreabă; anul schimbat întreabă până la crearea reușită', async () => {
    const { router } = await open();
    type(field(t('period.year')), '2099');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(field(t('period.year'))).toHaveValue(2099);
    await expectSaveCycle(() => press(t('common.save')));
  });

  it('periodicitatea TVA schimbată e o modificare; „Anulează” nu întreabă', async () => {
    await open();
    type(field(t('period.vatPeriodicity')), '3');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    noQuestion();
  });

  const month = (id: number, status: number) => ({
    id,
    startDate: `2026-0${String(id)}-01`,
    endDate: `2026-0${String(id)}-28`,
    status,
    closedAt: null,
    rowVersion: 'A',
  });
  const year = (value: number, periods: unknown[]) => ({ id: value, year: value, status: 1, vatPeriodicity: 1, periods });
  const openMonth = async () => {
    showScreen(<AccountingPeriodsPage />, {
      reads: { '/api/finance/periods': [year(2026, [month(1, 3), month(2, 3), month(3, 2)]), year(2025, [])] },
      permissions: ['Fin.Period.Reopen', 'Fin.FiscalYear.Close'],
    });
    fireEvent.click(await screen.findByText(t('period.m.1')));
    await screen.findByLabelText(t('period.reason'));
  };

  it('redeschiderea unei luni închise: altă lună și alt an întreabă, reușita o încheie', async () => {
    await openMonth();
    await expectClean();
    type(field(t('period.reason')), 'Factură întârziată');
    await expectDirty();
    fireEvent.click(screen.getByText(t('period.m.2')));
    await answerLeave(false);
    type(field(t('period.year')), '2025');
    await answerLeave(false);
    expect(field(t('period.reason'))).toHaveValue('Factură întârziată');
    await expectSaveCycle(() => press(t('period.reopen')));
  });

  it('anul nou, primul în listă, nu închide redeschiderea începută', async () => {
    await openMonth();
    type(field(t('period.reason')), 'Factură întârziată');
    await expectDirty();
    press(t('period.newYear'));
    const created = [year(2027, [month(4, 1)]), year(2026, [month(1, 3), month(2, 3), month(3, 2)])];
    changeReads({ '/api/finance/periods': created });
    press(t('common.save'));
    await screen.findByRole('option', { name: '2027' });
    await settle();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
    expect(field(t('period.reason'))).toHaveValue('Factură întârziată');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('starea aleasă la redeschidere e o modificare; „Renunț” deschide luna cerută, fără ea', async () => {
    await openMonth();
    fireEvent.click(field(t('period.reopenToSoft')));
    await expectDirty();
    fireEvent.click(screen.getByText(t('period.m.2')));
    await answerLeave(true);
    await waitFor(() => expect(screen.getByText(t('period.m.2')).closest('button')).toHaveClass('picked'));
    expect(field(t('period.reopenToSoft'))).not.toBeChecked();
    await expectClean();
  });

  it('motivul singur al lunii închise operativ și anul nou nu întreabă la altă lună', async () => {
    await openMonth();
    fireEvent.click(screen.getByText(t('period.m.3')));
    type(await screen.findByLabelText(t('period.reason')), 'Motiv');
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    press(t('period.newYear'));
    type(screen.getByRole('spinbutton'), '2099');
    await expectDirty();
    fireEvent.click(screen.getByText(t('period.m.1')));
    await waitFor(() => expect(screen.getByText(t('period.m.1')).closest('button')).toHaveClass('picked'));
    noQuestion();
    expect(screen.getByRole('spinbutton')).toHaveValue(2099);
  });

  it('istoricul necitit spune eroarea, nu că lipsește', async () => {
    showScreen(<AccountingPeriodsPage />, {
      reads: { '/api/finance/periods': [year(2026, [month(1, 3)])], '/api/finance/periods/{id}/history': unreachable },
    });
    fireEvent.click(await screen.findByText(t('period.m.1')));
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(screen.queryByText(t('period.noHistory'))).toBeNull();
  });

  it('o reîncărcare eșuată arată eroarea și păstrează anul scris', async () => {
    const { client } = await open();
    type(field(t('period.year')), '2099');
    await expectDirty();
    changeReads({ '/api/finance/periods': unreachable });
    await act(() => client.invalidateQueries());
    expect(await screen.findByText(/Fără rețea/)).toBeInTheDocument();
    expect(field(t('period.year'))).toHaveValue(2099);
  });
});

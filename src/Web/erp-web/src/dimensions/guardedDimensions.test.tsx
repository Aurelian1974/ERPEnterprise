import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { PrecisionTab } from '../precision/PrecisionTab';
import { ExchangeRatesTab } from '../rates/ExchangeRatesTab';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  failWrites,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { TransactionsTab } from '../transactions/TransactionsTab';
import { DefaultDimensionsTab } from './DefaultDimensions';
import { DimensionsTab } from './DimensionsTab';

// Dimensiunile, precizia, cursurile și tranzacțiile: formularele rămân pe ecran după salvare, la alt filtru și la recitire (UI-18, R236-7).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => unsavedChanges.clear());

const user = { companyId: 1, permissions: ['Core.ExchangeRate.ManageManual', 'Core.Nomenclature.Manage'], modules: [] } as unknown as CurrentUser;
const write = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const button = (key: TextKey) => screen.getByRole('button', { name: t(key) });
const press = (key: TextKey) => {
  fireEvent.click(button(key));
};
const save = () => press('common.save');
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const failed = () => {
  throw new Error('Rețea');
};

describe('dimensiunile implicite', () => {
  const path = '/api/core/default-dimensions/{source}/{sourceId}';
  const page = (cost: number | null, project: number | null) => ({
    rows: [
      { dimensionType: 'COST', typeName: 'Centru', dimensionValueId: cost, valuePosting: cost === null ? null : 1 },
      { dimensionType: 'PROJ', typeName: 'Proiect', dimensionValueId: project, valuePosting: project === null ? null : 1 },
    ],
    values: ['COST', 'PROJ'].flatMap((dimensionType) => [1, 2, 3].map((id) => ({ id, dimensionType, code: `${dimensionType}${String(id)}`, name: 'v' }))),
  });
  const value = (type: string) => screen.getByLabelText<HTMLSelectElement>(`${type}: ${t('defdim.value')}`);
  const show = async (canManage = true) => {
    const view = showScreen(<DefaultDimensionsTab source={3} sourceId={9} active canManage={canManage} />, { reads: { [path]: page(1, 1) } });
    await screen.findByText('Centru');
    return view;
  };

  it('recitirea eșuată păstrează ce s-a salvat și ce se scrie după', async () => {
    const { client } = await show();
    write(value('Centru'), '2');
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    write(value('Proiect'), '3');
    await expectDirty();
    changeReads({ [path]: page(2, 1) });
    await rereadAll(client);
    expect(value('Proiect').value).toBe('3');
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ rows: [{ dimensionValueId: 2 }, { dimensionValueId: 3 }] });
  });

  it('se trimit numai dimensiunile completate: refuzul numește dimensiunea (R260)', async () => {
    showScreen(<DefaultDimensionsTab source={3} sourceId={9} active canManage />, {
      reads: { [path]: page(null, 1) },
      writes: { [path]: refusedRow({ 'rows[0].dimensionValueId': 'Rândul 1: Valoarea: de completat.' }) },
    });
    await screen.findByText('Centru');
    write(value('Proiect'), '3');
    save();
    expect(await screen.findByText(/Proiect: Valoarea: de completat\./)).toBeInTheDocument();
  });

  it('modificarea altcuiva pe alt tip se păstrează; același câmp schimbat de un coleg oprește salvarea până la „Anulează”', async () => {
    const { client } = await show();
    write(value('Centru'), '2');
    changeReads({ [path]: page(1, 3) });
    await rereadAll(client);
    expect(value('Proiect').value).toBe('3');
    expect(value('Centru').value).toBe('2');

    changeReads({ [path]: page(3, 3) });
    await rereadAll(client);
    save();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    press('common.cancel');
    await expectClean();
    expect(value('Centru').value).toBe('3');
    expect(screen.queryByText(t('app.changedByOther'))).toBeNull();
    write(value('Centru'), '2');
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ rows: [{ dimensionValueId: 2 }, { dimensionValueId: 3 }] });
  });

  it('valoarea adusă de un coleg la cea dinaintea propriei salvări, după o recitire eșuată, nu se suprascrie', async () => {
    const { client } = await show();
    write(value('Centru'), '2');
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    write(value('Centru'), '3');
    changeReads({ [path]: page(1, 1) });
    await rereadAll(client);
    writes.length = 0;
    save();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('regula fixă fără valoare se oprește pe ecran', async () => {
    await show();
    write(value('Centru'), '');
    write(screen.getByLabelText(`Centru: ${t('defdim.rule')}`), '3');
    save();
    expect(await screen.findByText(t('defdim.fixedNeedsValue', { type: 'Centru' }))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    await expectDirty();
  });
});

describe('Configurare › Dimensiuni', () => {
  const listPath = '/api/core/dimensions';
  const dimension = (id: number, name: string, patch: object = {}) => ({
    id,
    companyId: 1,
    companyName: 'Firma',
    dimensionType: 'COST_CENTER',
    code: `C${String(id)}`,
    name,
    parentId: null,
    parentCode: null,
    parentName: null,
    responsibleUserId: null,
    responsibleName: null,
    validFrom: null,
    validTo: null,
    isActive: true,
    activeChildren: 0,
    rowVersion: 'V1',
    ...patch,
  });
  const typeOf = (code: string, name: string, patch: object = {}) => ({
    code,
    name,
    valueCount: 2,
    sortOrder: 10,
    isSystem: false,
    isActive: true,
    rowVersion: 'V1',
    ...patch,
  });
  const first = dimension(1, 'Prima');
  const second = dimension(2, 'A doua');
  const project = dimension(3, 'Podul', { dimensionType: 'PROJECT' });
  type Init = { params: { query: { Type: string; Search?: string } } };
  const pageOf =
    (values: readonly { dimensionType: string }[], types = [typeOf('COST_CENTER', 'Centre'), typeOf('PROJECT', 'Proiecte')]) =>
    (init: Init) => ({
      types,
      values: init.params.query.Search === 'nimic' ? [] : values.filter((v) => v.dimensionType === init.params.query.Type),
      companies: [
        { id: 1, name: 'Firma' },
        { id: 2, name: 'Alta' },
      ],
      users: [],
    });
  const everything = pageOf([first, second, project]);
  const show = async () => {
    const view = showScreen(<DimensionsTab user={user} />, {
      reads: { [listPath]: everything },
      writes: { [`${listPath}/{id}`]: { id: 1, rowVersion: 'NOU' } },
    });
    await screen.findByText('Prima');
    return view;
  };
  const card = () => within(document.querySelector<HTMLElement>('.dimension-detail') as HTMLElement);
  const typeForm = () => within(screen.getByRole('form', { name: t('dimType.edit') }));
  const name = () => card().getByLabelText(t('field.name'));
  const saveValue = () => {
    fireEvent.click(card().getByRole('button', { name: t('common.save') }));
  };

  it('valoarea: alt rând, „nou” și alt tip întreabă; același rând, nu', async () => {
    await show();
    fireEvent.click(screen.getByText('Prima'));
    write(name(), 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByText('Prima'));
    noQuestion();
    const asks = [
      () => fireEvent.click(screen.getByText('A doua')),
      () => press('dim.new'),
      () => fireEvent.click(screen.getByRole('button', { name: /Proiecte/ })),
    ];
    for (const ask of asks) {
      ask();
      await answerLeave(false);
      expect(shown('Scris')).toBe(true);
    }
    asks[0]?.();
    await answerLeave(true);
    await waitFor(() => expect(shown('A doua')).toBe(true));
    await expectClean();
    asks[2]?.();
    noQuestion();
    expect(await screen.findByText('Podul')).toBeInTheDocument();
  });

  it('valoarea: filtrul care n-o mai cuprinde sau citirea eșuată nu o închid', async () => {
    await show();
    fireEvent.click(screen.getByText('Prima'));
    write(name(), 'Scris');
    const search = screen.getByRole('searchbox');
    write(search, 'nimic');
    expect(await screen.findByText(t('dim.empty'))).toBeInTheDocument();
    expect(shown('Scris')).toBe(true);
    changeReads({ [listPath]: failed });
    write(search, 'altceva');
    expect((await screen.findAllByText('Rețea')).length).toBeGreaterThan(0);
    expect(shown('Scris')).toBe(true);
    await expectDirty();
    changeReads({ [listPath]: everything });
    saveValue();
    await expectClean();
    expect(lastBody()).toMatchObject({ id: 1, name: 'Scris', rowVersion: 'V1' });
  });

  it('valoarea: recitirea eșuată, a doua salvare și modificarea altcuiva', async () => {
    const { client } = await show();
    fireEvent.click(screen.getByText('Prima'));
    write(name(), 'Unu');
    changeReads({ [listPath]: failed });
    await expectSaveCycle(saveValue);
    write(name(), 'Doi');
    changeReads({ [listPath]: pageOf([dimension(1, 'Unu', { rowVersion: 'NOU', validFrom: '2026-01-01' }), second]) });
    await rereadAll(client);
    expect(shown('Doi')).toBe(true);
    expect(shown('2026-01-01')).toBe(true);
    changeReads({ [listPath]: pageOf([dimension(1, 'Al colegului', { rowVersion: 'V3' }), second]) });
    await rereadAll(client);
    failWrites(true);
    saveValue();
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(lastBody()).toMatchObject({ name: 'Doi', rowVersion: 'NOU' });
    fireEvent.click(card().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    expect(shown('Al colegului')).toBe(true);
  });

  it('dezactivarea ține minte starea nouă dacă recitirea eșuează; după recitire, valoarea ieșită din filtru se închide', async () => {
    await show();
    fireEvent.click(screen.getByText('Prima'));
    changeReads({ [listPath]: failed });
    fireEvent.click(card().getByRole('button', { name: t('dim.deactivate') }));
    fireEvent.click(await card().findByRole('button', { name: t('dim.activate') }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => (w.body as { isActive: boolean }).isActive)).toEqual([false, true]);
    expect(lastBody()).toMatchObject({ rowVersion: 'NOU' });
    changeReads({ [listPath]: pageOf([second]) });
    fireEvent.click(await card().findByRole('button', { name: t('dim.deactivate') }));
    expect(await screen.findByText(t('dim.select'))).toBeInTheDocument();
  });

  it('valoarea nouă rămâne pe firma aleasă la deschidere și își păstrează toate câmpurile', async () => {
    await show();
    press('dim.new');
    await expectClean();
    write(card().getAllByLabelText('data')[0] as HTMLElement, '2026-05-01');
    await expectDirty();
    write(card().getByLabelText(t('field.code')), 'x9');
    write(name(), 'Noua');
    write(document.querySelector<HTMLElement>('.role-filter select') as HTMLElement, '2');
    await settle();
    await expectSaveCycle(saveValue);
    expect(lastBody()).toMatchObject({ id: null, companyId: 1, code: 'X9', validFrom: '2026-05-01', rowVersion: null });
  });

  it('formularul de tip: altul întreabă numai de el, iar fișa valorii rămâne', async () => {
    const { client } = await show();
    fireEvent.click(screen.getByText('Prima'));
    write(name(), 'Valoare scrisă');
    press('dimType.editCurrent');
    write(typeForm().getByLabelText(t('field.name')), 'Tip scris');
    // Modificarea altcuiva pe un câmp neatins intră; versiunea trimisă e cea nouă.
    changeReads({
      [listPath]: pageOf([first, second], [typeOf('COST_CENTER', 'Centre', { sortOrder: 77, rowVersion: 'V2' }), typeOf('PROJECT', 'Proiecte')]),
    });
    await rereadAll(client);
    press('dimType.add');
    await answerLeave(false);
    expect(shown('Tip scris')).toBe(true);
    fireEvent.click(typeForm().getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(screen.queryByRole('form', { name: t('dimType.edit') })).toBeNull());
    expect(lastBody()).toMatchObject({ code: 'COST_CENTER', name: 'Tip scris', sortOrder: 77, rowVersion: 'V2' });
    noQuestion();
    expect(shown('Valoare scrisă')).toBe(true);
    await expectDirty();
  });

  it('tipul nou salvat se deschide, dar întreabă de valoarea începută', async () => {
    await show();
    press('dimType.add');
    write(typeForm().getByLabelText(t('field.code')), 'zona');
    write(typeForm().getByLabelText(t('field.name')), 'Zone');
    await expectSaveCycle(() => {
      fireEvent.click(typeForm().getByRole('button', { name: t('common.save') }));
    });
    expect(writes.at(-1)).toMatchObject({ call: 'POST /api/core/dimension-types', body: { code: 'ZONA', isNew: true, rowVersion: null } });
    await waitFor(() => expect(screen.queryByText('Prima')).toBeNull());

    fireEvent.click(screen.getByRole('button', { name: /Centre/ }));
    fireEvent.click(await screen.findByText('Prima'));
    write(name(), 'Scris');
    press('dimType.add');
    noQuestion();
    write(typeForm().getByLabelText(t('field.code')), 'alta');
    write(typeForm().getByLabelText(t('field.name')), 'Alta');
    fireEvent.click(typeForm().getByRole('button', { name: t('common.save') }));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
  });

  it('combinațiile blocate: formularul e păzit, iar deblocarea alteia nu îl golește', async () => {
    showScreen(<DimensionsTab user={user} />, {
      reads: {
        [listPath]: everything,
        '/api/core/dimension-combinations': [
          { id: 4, typeAName: 'Centre', valueACode: null, typeBName: 'Proiecte', valueBCode: null, valueAId: null, note: 'Veche' },
        ],
      },
    });
    await screen.findByText('Veche');
    await expectClean();
    const note = () => screen.getAllByLabelText<HTMLInputElement>(new RegExp(`^${t('dimComb.note')}`)).find((e) => e.tagName === 'INPUT') as HTMLInputElement;
    write(note(), 'Notă scrisă');
    await expectDirty();
    fireEvent.click(screen.getByText('Prima'));
    noQuestion();
    press('dimComb.unblock');
    await waitFor(() => expect(writes.map((w) => w.call)).toEqual(['DELETE /api/core/dimension-combinations/{id}']));
    await settle();
    expect(note().value).toBe('Notă scrisă');
    await expectDirty();
    writes.length = 0;
    await expectSaveCycle(() => press('dimComb.block'));
    expect(lastBody()).toMatchObject({ typeA: 'COST_CENTER', typeB: 'PROJECT', note: 'Notă scrisă' });
    expect(note().value).toBe('');
    write(screen.getByLabelText(t('dimComb.valueA')), '1');
    await expectDirty();
  });
});

describe('Configurare › Precizie', () => {
  const path = '/api/core/precision-policies';
  const policy = (id: number, name: string, patch: object = {}) => ({
    id,
    code: `P${String(id)}`,
    name,
    pricePrecision: 4,
    quantityPrecision: 3,
    amountPrecision: 2,
    roundingMode: 1,
    isActive: true,
    companyCount: 0,
    rowVersion: 'V1',
    ...patch,
  });
  const page = (...policies: object[]) => ({ policies, companies: [], itemOverrides: 0 });
  const show = async () => {
    const view = showScreen(<PrecisionTab />, {
      reads: { [path]: page(policy(1, 'Prima'), policy(2, 'A doua')) },
      writes: { [`${path}/{id}`]: { id: 1, rowVersion: 'NOU' } },
    });
    await screen.findByDisplayValue('Prima');
    return view;
  };
  const name = () => screen.getByLabelText(t('field.name'));

  it('recitirea eșuată, a doua salvare și dezactivarea pleacă de la versiunea nouă', async () => {
    const { client } = await show();
    write(name(), 'Unu');
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    write(name(), 'Între timp');
    await expectDirty();
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Între timp', rowVersion: 'NOU' });
    write(name(), 'Doi');
    changeReads({ [path]: page(policy(1, 'Unu', { rowVersion: 'NOU', roundingMode: 0 }), policy(2, 'A doua')) });
    await rereadAll(client);
    expect(shown('Doi')).toBe(true);
    changeReads({ [path]: failed });
    press('dim.deactivate');
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Doi', roundingMode: 0, isActive: false, rowVersion: 'NOU' });
    expect(await screen.findByRole('button', { name: t('dim.activate') })).toBeInTheDocument();
  });

  it('altă politică întreabă; „Anulează” revine la datele citite, fără întrebare', async () => {
    await show();
    fireEvent.click(screen.getAllByRole('radio', { name: '6' })[0] as HTMLElement);
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: /^P2/ }));
    await answerLeave(false);
    expect(screen.getAllByRole('radio', { name: '6' })[0]).toBeChecked();
    press('common.cancel');
    await expectClean();
    expect(screen.getAllByRole('radio', { name: '4' })[0]).toBeChecked();
    fireEvent.click(screen.getByRole('button', { name: /^P2/ }));
    noQuestion();
    await waitFor(() => expect(shown('A doua')).toBe(true));
  });

  it('politica nouă: câmpurile alese contează, iar după salvare formularul nou nu o mai poate crea o dată', async () => {
    await show();
    press('precision.new');
    fireEvent.click(await screen.findByRole('heading', { name: t('precision.newTitle') }));
    write(screen.getByLabelText(t('precision.rounding')), '2');
    await expectDirty();
    write(screen.getByLabelText(t('field.code')), 'p9');
    write(name(), 'Noua');
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    await waitFor(() => expect(screen.queryByRole('heading', { name: t('precision.newTitle') })).toBeNull());
    // Recitirea eșuată se spune, cu reîncercare: altfel ecranul ar arăta că încă se încarcă.
    expect(await screen.findByRole('button', { name: t('app.retry') })).toBeInTheDocument();
    changeReads({ [path]: page(policy(1, 'Prima'), policy(900, 'Noua')) });
    press('app.retry');
    await waitFor(() => expect(shown('Noua')).toBe(true));
  });
});

describe('Configurare › Cursuri valutare', () => {
  const path = '/api/core/exchange-rates';
  const currency = (code: string, isActive = true) => ({ code, name: code, isActive, rowVersion: 'V1' });
  const manual = (id: number, note: string, patch: object = {}) => ({
    id,
    currencyCode: 'EUR',
    rateDate: '2026-12-01',
    rate: '5.000000',
    multiplier: 1,
    note,
    changedByName: 'Ion',
    rowVersion: 'V1',
    ...patch,
  });
  const rates = {
    currencies: [currency('RON'), currency('EUR'), currency('USD'), currency('CHF', false)],
    from: '2026-12-01',
    to: '2026-12-07',
    bnrRates: [],
    previousRates: [],
    manualRates: [manual(1, 'Motiv unu'), manual(2, 'Motiv doi')],
    lastImportAt: null,
    lastRateDate: null,
  };
  const note = () => screen.getByPlaceholderText(t('rates.manual.reasonPlaceholder'));
  const show = async () => {
    const view = showScreen(<ExchangeRatesTab user={user} />, { reads: { [path]: rates } });
    await screen.findByText('Motiv unu');
    return view;
  };

  it('cursul manual: alt curs, „nou”, salvarea și „Anulează”', async () => {
    await show();
    fireEvent.click(screen.getByText('Motiv unu'));
    write(note(), 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByText('Motiv unu'));
    noQuestion();
    fireEvent.click(screen.getByText('Motiv doi'));
    await answerLeave(false);
    press('rates.manual.new');
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    expect(lastBody()).toMatchObject({ id: 1, note: 'Scris', rate: '5.000000', rowVersion: 'V1' });
    expect(screen.queryByPlaceholderText(t('rates.manual.reasonPlaceholder'))).toBeNull();
    press('rates.manual.new');
    write(note(), 'Altul');
    await expectDirty();
    press('common.cancel');
    noQuestion();
    await expectClean();
  });

  it('cursul fără motiv nu se trimite', async () => {
    await show();
    press('rates.manual.new');
    save();
    expect(await screen.findByText(t('rates.manual.reasonRequired'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('alt interval, și citit fără succes, preluarea BNR și monedele nu ating cursul început', async () => {
    await show();
    press('rates.manual.new');
    write(note(), 'Scris');
    changeReads({ [path]: failed });
    write(screen.getByLabelText(t('rates.interval')), '31');
    expect((await screen.findAllByText('Rețea')).length).toBeGreaterThan(0);
    expect(shown('Scris')).toBe(true);
    changeReads({ [path]: rates });
    press('rates.importNow');
    await waitFor(() => expect(writes.map((w) => w.call)).toEqual(['POST /api/core/exchange-rates/import-bnr']));
    await settle();
    fireEvent.click(screen.getByRole('button', { name: t('rates.currencies.deactivate', { code: 'USD' }) }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(lastBody()).toEqual({ isActive: false, rowVersion: 'V1' });
    await settle();
    write(screen.getByLabelText(t('rates.currencies.add')), 'CHF');
    await waitFor(() => expect(writes).toHaveLength(3));
    expect(lastBody()).toEqual({ isActive: true, rowVersion: 'V1' });
    await settle();
    expect(shown('Scris')).toBe(true);
    await expectDirty();
  });

  it('refuzul unei monede se vede pe ecran', async () => {
    await show();
    failWrites(true);
    fireEvent.click(screen.getByRole('button', { name: t('rates.currencies.deactivate', { code: 'USD' }) }));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });
});

describe('Configurare › Tranzacții', () => {
  const path = '/api/core/transaction-types';
  const transaction = (id: number, name: string, patch: object = {}) => ({
    id,
    companyId: null,
    companyName: null,
    module: 'Purchasing',
    documentType: 'Purchasing.GoodsReceipt',
    behavior: 'GoodsReceipt.FromOrder',
    behaviorKnown: true,
    code: `T${String(id)}`,
    name,
    mode: 2,
    consumptionGroup: null,
    overTolerancePct: '0.00',
    limitsConsumption: true,
    allowManualLines: false,
    allowCostCenter: false,
    postingFlags: [],
    defaultsJson: null,
    description: null,
    isSystem: false,
    isActive: true,
    sortOrder: 10,
    copiedFromId: null,
    copiedFromCode: null,
    usedDocuments: 0,
    sources: [{ sourceDocumentType: 'Purchasing.Order', isPrimary: true, level: 1, measure: 1, allowedStatuses: [3, 4], filterCode: null, isRequired: true }],
    roles: [
      { roleId: 2, isDefault: false },
      { roleId: 1, isDefault: false },
    ],
    createdAt: '2026-11-20T08:00:00',
    modifiedAt: null,
    rowVersion: 'V1',
    ...patch,
  });
  const behavior = {
    behavior: 'GoodsReceipt.FromOrder',
    module: 'Purchasing',
    documentType: 'Purchasing.GoodsReceipt',
    mode: 2,
    consumptionGroup: null,
    limitsConsumption: true,
    forbidsTolerance: false,
    allowedDefaults: [],
    sources: [{ sourceDocumentType: 'Purchasing.Order', isPrimary: true, level: 1, measure: 1, defaultStatuses: [3, 4], allowedFilters: [], isRequired: true }],
  };
  const page = (...transactions: object[]) => ({
    transactions,
    behaviors: [behavior],
    roles: [
      { id: 1, name: 'Vânzări' },
      { id: 2, name: 'Depozit' },
    ],
  });
  const show = async () => {
    const view = showScreen(<TransactionsTab user={user} />, {
      reads: { [path]: page(transaction(1, 'Prima'), transaction(2, 'A doua')) },
      writes: { [`${path}/{id}`]: { id: 1, rowVersion: 'NOU' } },
    });
    await screen.findByDisplayValue('Prima');
    return view;
  };
  const name = () => screen.getByLabelText(t('tx.name'));
  const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: new RegExp(t(key)) }));

  it('semnalele se scriu într-un singur câmp: refuzul numește semnalul (R260)', async () => {
    showScreen(<TransactionsTab user={user} />, {
      reads: { [path]: page(transaction(1, 'Prima')) },
      writes: { [`${path}/{id}`]: refusedRow({ 'postingFlags[1]': 'Rândul 2: Semnalul nu e recunoscut.' }) },
    });
    write(await screen.findByLabelText(t('tx.postingFlags')), 'ALFA, BETA');
    save();
    expect(await screen.findByText(/BETA: Semnalul nu e recunoscut\./)).toBeInTheDocument();
  });

  it('altă tranzacție întreabă, alt tab nu; un rol debifat și bifat la loc nu e o modificare', async () => {
    await show();
    await expectClean();
    openTab('tx.tab.roles');
    const role = () => screen.getByLabelText(`Vânzări: ${t('tx.canUse')}`);
    fireEvent.click(role());
    await expectDirty();
    fireEvent.click(role());
    await expectClean();
    openTab('tx.tab.sources');
    fireEvent.click(screen.getAllByRole('checkbox', { name: t('tx.src.status', { n: 3 }) })[0] as HTMLElement);
    await expectDirty();
    openTab('tx.tab.general');
    write(name(), 'Scris');
    fireEvent.click(screen.getByRole('button', { name: /^T2/ }));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: /^T2/ }));
    await answerLeave(true);
    await waitFor(() => expect(shown('A doua')).toBe(true));
    await expectClean();
  });

  it('recitirea eșuată, a doua salvare și modificarea altcuiva', async () => {
    const { client } = await show();
    write(name(), 'Unu');
    changeReads({ [path]: failed });
    await expectSaveCycle(save);
    expect(lastBody()).toMatchObject({ id: 1, rowVersion: 'V1' });
    write(name(), 'Între timp');
    await expectDirty();
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Între timp', rowVersion: 'NOU' });
    write(name(), 'Doi');
    changeReads({ [path]: page(transaction(1, 'Unu', { rowVersion: 'NOU', description: 'De la server' }), transaction(2, 'A doua')) });
    await rereadAll(client);
    expect(shown('Doi')).toBe(true);
    expect(shown('De la server')).toBe(true);
    changeReads({ [path]: page(transaction(1, 'Al colegului', { rowVersion: 'V3' }), transaction(2, 'A doua')) });
    await rereadAll(client);
    failWrites(true);
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(lastBody()).toMatchObject({ name: 'Doi', rowVersion: 'NOU' });
    press('common.cancel');
    await expectClean();
    expect(shown('Al colegului')).toBe(true);
  });

  it('dezactivarea trimite schița și ține minte starea nouă la recitire eșuată', async () => {
    await show();
    write(name(), 'Scris');
    changeReads({ [path]: failed });
    press('dim.deactivate');
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Scris', isActive: false });
    expect(await screen.findByRole('button', { name: t('dim.activate') })).toBeInTheDocument();
  });

  it('copia neatinsă nu întreabă; completată, da, iar după salvare se deschide', async () => {
    await show();
    press('tx.copy');
    await screen.findByDisplayValue('Prima (copie)');
    await expectClean();
    write(screen.getByLabelText(t('field.code')), 'cop');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: /^T2/ }));
    await answerLeave(false);
    expect(shown('COP')).toBe(true);
    changeReads({ [path]: page(transaction(1, 'Prima'), transaction(900, 'Prima (copie)', { code: 'COP' })) });
    await expectSaveCycle(save);
    expect(writes.at(-1)).toMatchObject({ call: 'POST /api/core/transaction-types', body: { id: null, copiedFromId: 1, rowVersion: null } });
    expect(await screen.findByRole('heading', { name: 'COP' })).toBeInTheDocument();
  });
});

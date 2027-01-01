import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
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
  held,
  noQuestion,
  notifierMock,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { CustomsTariffPage, ImportShipmentPage } from './ImportForms';
import { CustomsDeclarationPage, InvoiceTradePanel, LandedCostPage, NomenclatureImportPage, ReceiptCostsPanel, TradeNomenclaturesPage } from './ImportPages';
import { ImportRunner } from './ImportPanel';
import type { ImportResult } from './pricesApi';

// Importul și costurile de achiziție: DVI-ul, comerțul exterior, tariful vamal, dosarul, costurile și importurile din fișier (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../inventory/LotPickers', async (original) => ({
  ...(await original<object>()),
  PartnerPicker: ({ value, onChange }: { value: { id: number } | undefined; onChange: (p: { id: number; name: string }) => void }) => (
    <input aria-label="partener" value={value?.id ?? ''} onChange={(e) => onChange({ id: Number(e.target.value), name: 'Furnizor' })} />
  ),
}));
// Lista Syncfusion nu se randează în jsdom: un <select> care cheamă aceeași alegere.
vi.mock('@syncfusion/ej2-react-dropdowns', () => ({
  MultiSelectComponent: () => null,
  CheckBoxSelection: {},
  Inject: () => null,
  DropDownListComponent: (props: {
    dataSource: readonly { value: string; text: string }[];
    value: string | null;
    select: (args: { itemData: { value: string; text: string } }) => void;
    htmlAttributes: { 'aria-label': string };
  }) => (
    <select
      aria-label={props.htmlAttributes['aria-label']}
      value={props.value ?? ''}
      onChange={(e) => {
        const item = props.dataSource.find((x) => x.value === e.target.value);
        if (item !== undefined) props.select({ itemData: item });
      }}
    >
      <option value="" />
      {props.dataSource
        .filter((x) => x.value !== '')
        .map((x) => (
          <option key={x.value} value={x.value}>
            {x.text}
          </option>
        ))}
    </select>
  ),
}));

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

type Values = Readonly<Record<string, unknown>>;
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string, i = 0) => {
  fireEvent.click(screen.getAllByRole('button', { name })[i] as HTMLElement);
};
const field = (label: string) => screen.getByLabelText(label);
const calls = () => writes.map((w) => w.call);
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const refuse = () => {
  throw new ApiError(409, { detail: 'Refuzat.' });
};
const me = (permissions: readonly string[]) => ({ '/api/core/me': { companyId: 1, permissions, modules: [], companies: [] } });
const nomenclatures = { deliveryTerms: [], transportModes: [], transactionNatures: [] };
const NOMENCLATURES = '/api/core/trade-nomenclatures';

describe('DVI-ul', () => {
  const CUSTOMS = '/api/purchasing/customs-declarations/{id}';
  const permissions = ['Purch.Customs.Edit', 'Purch.Customs.Validate', 'Purch.Customs.Reverse'];
  const customsOf = (header: Values = {}, line: Values = {}) => ({
    header: {
      id: 5,
      number: null,
      partnerId: 9,
      partnerName: 'Furnizor',
      mrn: '26ROBU1234567890A1',
      declarationDate: '2026-12-20',
      customsOfficeCode: null,
      brokerPartnerId: null,
      dispatchCountryCode: 'CN',
      originCountryCode: 'CN',
      preferenceCode: '100',
      proofOfOriginType: null,
      proofOfOriginNo: null,
      customsCurrencyCode: 'USD',
      customsExchangeRate: '4.500000',
      customsRegime: '4000',
      vatPaymentMode: 2,
      customsValueRon: '100.00',
      dutyRon: '5.00',
      vatBaseRon: '105.00',
      vatRon: '22.05',
      status: 1,
      notes: null,
      rowVersion: 'V1',
      ...header,
    },
    lines: [
      {
        id: 50,
        itemNo: 1,
        ncCode: '85171300',
        originCountryCode: 'CN',
        preferenceCode: '100',
        proofOfOriginType: null,
        proofOfOriginNo: null,
        netMassKg: '10.000',
        supplementaryQty: null,
        invoiceValueCurrency: '20.00',
        customsValueRon: '100.00',
        proposedDutyRatePct: null,
        proposedDutyRon: null,
        dutyRatePct: '5.00',
        dutyRon: '5.00',
        additionalDutyRatePct: '0.00',
        additionalDutyRon: '0.00',
        exciseRon: '0.00',
        otherTaxesRon: '0.00',
        vatBaseRon: '105.00',
        vatRatePct: '21.00',
        vatRon: '22.05',
        ...line,
      },
    ],
    sources: [],
  });
  const open = async (answers: Values = {}) => {
    const view = showScreen(<CustomsDeclarationPage />, {
      permissions,
      path: '/achizitii/dvi/:id',
      at: '/achizitii/dvi/5',
      reads: { ...me(permissions), [CUSTOMS]: customsOf(), '/api/core/document-links/trail': { links: [], numbers: [] } },
      writes: { [CUSTOMS]: { id: 5, rowVersion: 'NOU', warnings: [] }, ...answers },
    });
    openForm(await screen.findByRole('button', { name: t('purch.imp.customsEdit') }));
    await expectClean();
    return view;
  };
  const openForm = (button: HTMLElement) => fireEvent.click(button);
  const notes = () => field(t('purch.imp.notes'));
  const mass = () => field(`${t('purch.customs.mass')} 1`);
  const save = () => press(t('purch.imp.save'));

  it('câmpurile scrise întreabă la plecare, se salvează cu versiunea citită și închid formularul', async () => {
    const { router } = await open();
    type(notes(), 'Colet');
    type(mass(), '12');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(notes()).toHaveValue('Colet');
    await expectSaveCycle(save);
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${CUSTOMS}`, body: { rowVersion: 'V1', notes: 'Colet', lines: [{ netMassKg: '12' }] } });
    await waitFor(() => expect(screen.queryByLabelText(t('purch.imp.notes'))).toBeNull());
  });

  it('cursul „4.975” nu pleacă, iar câmpul arată cele două scrieri', async () => {
    await open();
    type(field(t('purch.customs.rate')), '4.975');
    save();
    expect(await screen.findByText('„4.975” se poate citi în două feluri. Scrieți 4975 sau 4,975.')).toBeInTheDocument();
    expect(writes).toEqual([]);
  });

  it('cu avertismente formularul rămâne curat, iar a doua salvare are versiunea nouă și când recitirea eșuează', async () => {
    await open({ [CUSTOMS]: { id: 5, rowVersion: 'NOU', warnings: ['Taxa diferă'] } });
    type(notes(), 'Colet');
    changeReads({ [CUSTOMS]: refuse });
    save();
    expect(await screen.findByText('Taxa diferă')).toBeInTheDocument();
    await expectClean();
    await settle();
    type(notes(), 'Colet mare');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ rowVersion: 'NOU', notes: 'Colet mare' });
  });

  it('un câmp neatins schimbat de un coleg se preia; DVI-ul validat de el închide formularul', async () => {
    const { client } = await open();
    type(notes(), 'Colet');
    changeReads({ [CUSTOMS]: customsOf({ rowVersion: 'V2' }, { netMassKg: '30.000' }) });
    await rereadAll(client);
    expect(notes()).toHaveValue('Colet');
    expect((mass() as HTMLInputElement).value).toMatch(/^30/);
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ rowVersion: 'V2', lines: [{ netMassKg: '30' }] });
    await settle();
    press(t('purch.imp.customsEdit'));
    type(notes(), 'Altul');
    await expectDirty();
    changeReads({ [CUSTOMS]: customsOf({ rowVersion: 'V3', status: 3, number: 'DVI-5' }) });
    await rereadAll(client);
    await expectClean();
    expect(screen.queryByLabelText(t('purch.imp.notes'))).toBeNull();
    expect(screen.getByRole('button', { name: t('purch.customs.act.reverse') })).toBeInTheDocument();
  });

  it('validarea lipsește cât se editează, iar avertismentele ei se văd', async () => {
    await open({ '/api/purchasing/customs-declarations/{id}/validate': { id: 5, rowVersion: 'V2', warnings: ['Curs vechi'] } });
    expect(screen.queryByRole('button', { name: t('purch.customs.act.validate') })).toBeNull();
    press(t('purch.imp.cancel'));
    press(t('purch.customs.act.validate'));
    expect(await screen.findByText('Curs vechi')).toBeInTheDocument();
  });

  it('avertismentele validării pleacă de pe ecran la stornare', async () => {
    await open({
      '/api/purchasing/customs-declarations/{id}/validate': { id: 5, rowVersion: 'V2', warnings: ['Curs vechi'] },
      '/api/purchasing/customs-declarations/{id}/reverse': true,
    });
    press(t('purch.imp.cancel'));
    changeReads({ [CUSTOMS]: customsOf({ status: 3, number: 'DVI-5', rowVersion: 'V2' }) });
    press(t('purch.customs.act.validate'));
    const reverse = await screen.findByRole('button', { name: t('purch.customs.act.reverse') });
    expect(screen.getByText('Curs vechi')).toBeInTheDocument();
    fireEvent.click(reverse);
    await waitFor(() => expect(screen.queryByText('Curs vechi')).toBeNull());
  });
});

describe('comerțul exterior al facturii', () => {
  const TRADE = '/api/purchasing/invoices/{id}/trade';
  const permissions = ['Purch.Invoice.Edit', 'Purch.Invoice.EditVat', 'Purch.Customs.Edit'];
  const tradeOf = (values: Values = {}) => ({
    invoiceId: 8,
    partnerIsEu: true,
    incoterm: null,
    incotermPlace: null,
    transportModeCode: null,
    transactionNatureCode: null,
    containerOrVehicleNo: null,
    dispatchCountryCode: 'DE',
    supplyDate: null,
    vatExigibilityDate: null,
    reverseChargeReason: null,
    viesCheck: { id: 1, countryCode: 'DE', vatNumber: '1', requestDate: '2026-12-20', isValid: false },
    lines: [{ lineId: 80, lineNumber: 1, vatOperationType: 'S', cnCode: '85171300', originCountryCode: 'DE', netMassKg: null, supplementaryQty: null }],
    ...values,
  });
  const show = async (panel: { readonly draft: boolean; readonly validatedImport: boolean }, trade: unknown = tradeOf()) => {
    const view = showScreen(<InvoiceTradePanel invoiceId={8} {...panel} />, {
      permissions,
      reads: { ...me(permissions), [TRADE]: trade, [NOMENCLATURES]: nomenclatures },
    });
    await screen.findByRole(trade === refuse ? 'alert' : 'heading', trade === refuse ? {} : { name: t('purch.trade.title') });
    await expectClean();
    return view;
  };
  const place = () => field(t('purch.imp.incotermPlace'));
  const save = () => press(t('purch.imp.save'));

  it('datele scrise întreabă la plecare și rămân, cu eroarea la vedere, când recitirea eșuează', async () => {
    const { router, client } = await show({ draft: true, validatedImport: false });
    press(t('purch.imp.edit'));
    type(place(), 'Constanța');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    changeReads({ [TRADE]: refuse });
    await rereadAll(client);
    expect(place()).toHaveValue('Constanța');
    expect(screen.getByText(t('app.loadError'))).toBeInTheDocument();
    await expectSaveCycle(save);
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${TRADE}`, body: { incotermPlace: 'Constanța' } });
    await waitFor(() => expect(screen.queryByLabelText(t('purch.imp.incotermPlace'))).toBeNull());
  });

  it('refuzul unei linii are numărul ei din factură (R260)', async () => {
    const line = (lineId: number, lineNumber: number) => ({ ...tradeOf().lines[0], lineId, lineNumber });
    showScreen(<InvoiceTradePanel invoiceId={8} draft validatedImport={false} />, {
      permissions,
      reads: { ...me(permissions), [TRADE]: tradeOf({ lines: [line(80, 1), line(81, 4)] }), [NOMENCLATURES]: nomenclatures },
      writes: { [TRADE]: refusedRow({ 'lines[1].cnCode': 'Linia 2: Codul NC: cel mult 8 caractere.' }) },
    });
    await screen.findByRole('heading', { name: t('purch.trade.title') });
    press(t('purch.imp.edit'));
    type(place(), 'Constanța');
    save();
    expect(await screen.findByText(/Linia 4: Codul NC: cel mult 8 caractere\./)).toBeInTheDocument();
  });

  it('același câmp schimbat de un coleg oprește salvarea; un alt câmp se preia', async () => {
    const { client } = await show({ draft: true, validatedImport: false });
    press(t('purch.imp.edit'));
    type(place(), 'Constanța');
    changeReads({ [TRADE]: tradeOf({ containerOrVehicleNo: 'MSCU1' }) });
    await rereadAll(client);
    expect(field(t('purch.shipment.container'))).toHaveValue('MSCU1');
    expect(place()).toHaveValue('Constanța');
    changeReads({ [TRADE]: tradeOf({ containerOrVehicleNo: 'MSCU1', incotermPlace: 'Agigea' }) });
    await rereadAll(client);
    save();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('prima citire eșuată se vede, cu reîncercare', async () => {
    await show({ draft: true, validatedImport: false }, refuse);
    changeReads({ [TRADE]: tradeOf() });
    press(t('app.retry'));
    expect(await screen.findByRole('heading', { name: t('purch.trade.title') })).toBeInTheDocument();
    expect(screen.queryByText(t('app.loadError'))).toBeNull();
  });

  it('factura furnizorului din România nu are date de comerț exterior, deci nici panou, nici eroare; nici după ce ciorna trece la el (R315)', async () => {
    const { client } = await show({ draft: true, validatedImport: false });
    changeReads({ [TRADE]: null });
    await rereadAll(client);
    await waitFor(() => expect(screen.queryByRole('heading', { name: t('purch.trade.title') })).toBeNull());
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('nomenclatoarele necitite se văd în formular', async () => {
    await show({ draft: true, validatedImport: false });
    changeReads({ [NOMENCLATURES]: refuse });
    press(t('purch.imp.edit'));
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
  });

  it('motivul taxării inverse se golește după salvare, chiar dacă recitirea eșuează', async () => {
    await show({ draft: true, validatedImport: false });
    type(field(t('purch.trade.keepReason')), 'Serviciu');
    changeReads({ [TRADE]: refuse });
    press(t('purch.trade.keep'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(field(t('purch.trade.keepReason'))).toHaveValue(''));
  });

  it('DVI-ul din factură: datele scrise întreabă la plecare, iar generarea îl deschide fără întrebare', async () => {
    const { router } = await show({ draft: false, validatedImport: true });
    type(field('MRN'), '26ROBU1234567890A1');
    type(field(t('purch.customs.date')), '2026-12-20');
    type(field(t('purch.customs.rate')), '4,5');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    await expectSaveCycle(() => press(t('purch.customs.act.generate')));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/dvi/900'));
    noQuestion();
    expect(writes.at(-1)?.body).toMatchObject({ invoiceId: 8, mrn: '26ROBU1234567890A1', customsExchangeRate: '4.5' });
  });
});

describe('tariful vamal', () => {
  const RATES = '/api/purchasing/customs-duty-rates';
  const GROUPS = '/api/purchasing/customs-country-groups';
  const rate = (id: number, values: Values = {}) => ({
    id,
    cnCode: `8517130${id}`,
    countryCode: null,
    countryGroupId: null,
    preferenceCode: '100',
    measureType: 1,
    ratePct: '5.00',
    proofOfOriginType: null,
    validFrom: '2026-01-01',
    validTo: null,
    source: 1,
    ...values,
  });
  const group = (id: number, values: Values = {}) => ({ id, code: `G${id}`, name: `Grup ${id}`, isActive: true, countries: ['CN'], ...values });
  const open = async () => {
    const permissions = ['Purch.CustomsTariff.Manage'];
    const view = showScreen(<CustomsTariffPage />, {
      permissions,
      reads: { ...me(permissions), [RATES]: [rate(1), rate(2)], [GROUPS]: [group(1), group(2)] },
      writes: { [RATES]: 1, [GROUPS]: 1 },
    });
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('purch.imp.edit') })).toHaveLength(4));
    await expectClean();
    return view;
  };
  // Rândurile, în ordinea din pagină: două rate, două grupuri.
  const edit = (i: number) => press(t('purch.imp.edit'), i);
  const rateForm = () => within(document.querySelector(`[aria-label="${t('purch.imp.rateEdit')}"]`) as HTMLElement);
  const groupForm = () => within(document.querySelector(`[aria-label="${t('purch.imp.groupEdit')}"]`) as HTMLElement);
  const pct = () => rateForm().getByLabelText(t('purch.imp.ratePct'));
  const name = () => groupForm().getByLabelText(t('purch.imp.groupName'));

  it('altă rată peste cea începută întreabă numai de ea; grupul început alături rămâne', async () => {
    await open();
    edit(0);
    edit(2);
    type(name(), 'Asia');
    type(pct(), '7');
    await expectDirty();
    edit(0);
    noQuestion();
    expect(pct()).toHaveValue('7');
    edit(1);
    await answerLeave(false);
    expect(pct()).toHaveValue('7');
    edit(1);
    await answerLeave(true);
    expect(rateForm().getByLabelText(t('purch.customs.cn'))).toHaveValue('85171302');
    expect(name()).toHaveValue('Asia');
    // Rata curată se înlocuiește fără întrebare, deși grupul e început.
    edit(0);
    noQuestion();
    expect(rateForm().getByLabelText(t('purch.customs.cn'))).toHaveValue('85171301');
    edit(3);
    await answerLeave(true);
    expect(name()).toHaveValue('Grup 2');
  });

  it('rata și grupul se salvează și închid formularul chiar dacă recitirea eșuează', async () => {
    const { router } = await open();
    edit(0);
    type(pct(), '7');
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    changeReads({ [RATES]: refuse, [GROUPS]: refuse });
    await expectSaveCycle(() => {
      fireEvent.click(rateForm().getByRole('button', { name: t('purch.imp.save') }));
    });
    expect(writes.at(-1)).toMatchObject({ call: `POST ${RATES}`, body: { id: 1, ratePct: '7' } });
    await waitFor(() => expect(document.querySelector(`[aria-label="${t('purch.imp.rateEdit')}"]`)).toBeNull());
    edit(2);
    type(name(), 'Asia');
    await expectSaveCycle(() => {
      fireEvent.click(groupForm().getByRole('button', { name: t('purch.imp.save') }));
    });
    expect(writes.at(-1)).toMatchObject({ call: `POST ${GROUPS}`, body: { id: 1, name: 'Asia' } });
    await waitFor(() => expect(document.querySelector(`[aria-label="${t('purch.imp.groupEdit')}"]`)).toBeNull());
  });

  it('câmpul neatins schimbat de un coleg se preia, iar același câmp oprește salvarea', async () => {
    const { client } = await open();
    edit(0);
    type(pct(), '7');
    changeReads({ [RATES]: [rate(1, { validTo: '2026-12-31' }), rate(2)] });
    await rereadAll(client);
    expect(rateForm().getByLabelText(t('purch.imp.validTo'))).toHaveValue('2026-12-31');
    changeReads({ [RATES]: [rate(1, { validTo: '2026-12-31', ratePct: '9.00' }), rate(2)] });
    await rereadAll(client);
    expect(pct()).toHaveValue('7');
    fireEvent.click(rateForm().getByRole('button', { name: t('purch.imp.save') }));
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    edit(2);
    type(name(), 'Asia');
    changeReads({ [GROUPS]: [group(1, { name: 'Alt nume' }), group(2)] });
    await rereadAll(client);
    fireEvent.click(groupForm().getByRole('button', { name: t('purch.imp.save') }));
    await waitFor(() => expect(screen.getAllByText(t('app.changedByOther'))).toHaveLength(2));
    expect(writes).toHaveLength(0);
  });
});

describe('dosarul de import', () => {
  const SHIPMENT = '/api/purchasing/import-shipments/{id}';
  const shipment = (values: Values = {}) => ({
    id: 6,
    number: 'IMP-6',
    partnerId: 9,
    partnerName: 'Furnizor',
    incoterm: null,
    incotermPlace: null,
    transportModeCode: null,
    containerOrVehicleNo: null,
    uit: null,
    etd: null,
    eta: null,
    arrivedAt: null,
    status: 1,
    notes: null,
    documents: [],
    expectedCosts: [],
    rowVersion: 'V1',
    ...values,
  });
  const open = async (id: string, reads: Values = {}) => {
    const view = showScreen(<ImportShipmentPage />, {
      path: '/achizitii/importuri/:id',
      at: `/achizitii/importuri/${id}`,
      reads: { ...me([]), [SHIPMENT]: shipment(), [NOMENCLATURES]: nomenclatures, ...reads },
      writes: { '/api/purchasing/import-shipments': 6 },
    });
    await screen.findByLabelText('UIT');
    await expectClean();
    return view;
  };
  const save = () => press(t('purch.imp.save'));

  it('dosarul nou se deschide după salvare fără întrebare', async () => {
    const { router } = await open('nou');
    type(screen.getByLabelText('partener'), '9');
    press(t('purch.imp.addCost'));
    type(field(`${t('purch.imp.description')} 1`), 'Transport');
    await expectSaveCycle(save);
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/importuri/6'));
    noQuestion();
    expect(writes.at(-1)?.body).toMatchObject({ id: null, rowVersion: null, partnerId: 9, expectedCosts: [{ description: 'Transport' }] });
    await waitFor(() => expect(field(t('purch.shipment.number'))).toHaveValue('IMP-6'));
  });

  it('dosarul salvat rămâne curat pe ecran; „Înapoi la importuri” întreabă de ce s-a scris după', async () => {
    const { router } = await open('6');
    type(field('UIT'), 'U1');
    changeReads({ [SHIPMENT]: shipment({ uit: 'U1', rowVersion: 'V2' }) });
    await expectSaveCycle(save);
    await settle();
    expect(field('UIT')).toHaveValue('U1');
    type(field('UIT'), 'U2');
    await expectDirty();
    fireEvent.click(screen.getByRole('link', { name: t('purch.imp.back') }));
    await answerLeave(false);
    expect(router.state.location.pathname).toBe('/achizitii/importuri/6');
    save();
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ rowVersion: 'V2', uit: 'U2' }));
  });

  it('același câmp schimbat de un coleg lasă salvarea pe versiunea dinaintea lui, pe care serverul o refuză', async () => {
    const { client } = await open('6');
    type(field('UIT'), 'U1');
    changeReads({ [SHIPMENT]: shipment({ uit: 'ALT', notes: 'De la coleg', rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(field('UIT')).toHaveValue('U1');
    expect(field(t('purch.imp.notes'))).toHaveValue('De la coleg');
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ rowVersion: 'V1' });
  });

  it('nomenclatoarele necitite se văd, nu lasă doar liste goale', async () => {
    await open('6', { [NOMENCLATURES]: refuse });
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
  });
});

describe('costurile', () => {
  const LINES = '/api/purchasing/cost-sources/invoices/{id}/lines';
  const line = (id: number, values: Values = {}) => ({
    id,
    lineNumber: id - 500,
    variantName: `Cost ${id}`,
    netAmountRon: '100.00',
    consumerKind: null,
    consumerId: null,
    consumerNumber: null,
    consumerDate: null,
    ...values,
  });
  const sources = {
    '/api/purchasing/cost-sources/invoices': {
      total: 1,
      rows: [{ id: 41, number: 'FF 41', supplierDocNo: 'T', partnerName: 'TRANS', documentDate: '2026-12-02' }],
    },
    '/api/purchasing/cost-sources/customs-declarations': {
      total: 1,
      rows: [{ id: 3, number: 'DVI 3', mrn: '26ROBU1', partnerName: 'COS', declarationDate: '2026-12-01' }],
    },
    '/api/purchasing/cost-sources/receipts': {
      total: 1,
      rows: [{ id: 7, number: 'NIR 7', partnerName: 'COS', receiptDate: '2026-12-01', supplierDocNo: 'A', netAmountRon: '1.00' }],
    },
    [LINES]: [line(501), line(502)],
  };
  const permissions = ['Purch.Receipt.Edit'];
  const pick = async (label: string, option: RegExp, value: string) => {
    await screen.findByRole('option', { name: option });
    type(field(label), value);
  };
  const COSTS = '/api/purchasing/receipts/{id}/costs';
  const openPanel = async (reads: Values = {}) => {
    const view = showScreen(<ReceiptCostsPanel receiptId={7} draft />, { permissions, reads: { ...me(permissions), ...sources, ...reads } });
    await screen.findByRole('button', { name: t('purch.cost.apply') });
    await expectClean();
    return view;
  };

  it('costurile NIR-ului: factura singură nu e o modificare; linia bifată întreabă și rămâne după aplicare', async () => {
    const { router } = await openPanel();
    await pick(t('purch.cost.invoice'), /FF 41/, '41');
    const first = await screen.findByLabelText(/1\. Cost 501/);
    await expectClean();
    fireEvent.click(first);
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(first).toBeChecked();
    changeReads({ [COSTS]: refuse });
    await expectSaveCycle(() => press(t('purch.cost.apply')));
    expect(writes.at(-1)?.body).toMatchObject({ receiptId: 7, declarationId: null, costLines: [{ invoiceLineId: 501, component: 9 }] });
    await settle();
    expect(screen.getByLabelText(/1\. Cost 501/)).toBeChecked();
    fireEvent.click(screen.getByLabelText(/2\. Cost 502/));
    await expectDirty();
  });

  it('refuzul serverului recitește liniile facturii: cea luată de alt document iese din alegere și nu mai păzește nimic', async () => {
    showScreen(<ReceiptCostsPanel receiptId={7} draft />, {
      permissions,
      reads: { ...me(permissions), ...sources },
      writes: {
        '/api/purchasing/receipts/{id}/import-costs': refuse,
      },
    });
    await pick(t('purch.cost.invoice'), /FF 41/, '41');
    fireEvent.click(await screen.findByLabelText(/1\. Cost 501/));
    await expectDirty();
    changeReads({ [LINES]: [line(501, { consumerKind: 2, consumerId: 9, consumerNumber: 'CA-9', consumerDate: '2026-12-21' }), line(502)] });
    press(t('purch.cost.apply'));
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText(/1\. Cost 501/)).toBeDisabled());
    expect(screen.getByLabelText(/1\. Cost 501/)).not.toBeChecked();
    await expectClean();
  });

  it('prima citire eșuată a costurilor se vede', async () => {
    await openPanel({ [COSTS]: refuse });
    expect(await screen.findByText('Refuzat.')).toBeInTheDocument();
  });

  it('repartizarea: alegerile întreabă la plecare, iar după salvare formularul pornește de la capăt', async () => {
    const { router } = showScreen(<LandedCostPage />, {
      reads: { ...me([]), ...sources },
      writes: { '/api/purchasing/landed-costs': { basis: 1, amountRon: '100.00', targets: [] } },
    });
    fireEvent.click(await screen.findByLabelText('NIR 7'));
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    await pick(t('purch.cost.invoice'), /FF 41/, '41');
    const first = await screen.findByLabelText(/1\. Cost 501/);
    await waitFor(() => expect(first).toBeEnabled());
    fireEvent.click(first);
    changeReads({ '/api/purchasing/cost-sources/receipts': refuse });
    await expectSaveCycle(() => press(t('purch.cost.allocate')));
    expect(writes.at(-1)?.body).toMatchObject({ invoiceId: 41, invoiceLineIds: [501], receiptIds: [7] });
    await waitFor(() => expect(screen.getByLabelText('NIR 7')).not.toBeChecked());
  });
});

describe('nomenclatoarele INS', () => {
  const xls = () => new File(['x'], 'cn.xls');
  const choose = (file: File) => fireEvent.change(field(t('nomen.ins.file')), { target: { files: [file] } });

  it('anul și nomenclatoarele alese întreabă la plecare; analiza reușită le încheie', async () => {
    const { router } = showScreen(<NomenclatureImportPage />, {
      reads: { ...me([]), '/api/core/trade-nomenclatures/imports/{id}': { id: 900, year: 2027, fileName: 'cn.xls', status: 1, lines: [] } },
    });
    type(screen.getByLabelText(t('nomen.ins.year')), '2027');
    fireEvent.click(screen.getByRole('checkbox', { name: t('nomen.ins.nomenclature.TM') }));
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    choose(xls());
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ year: 2027, fileName: 'cn.xls', nomenclatures: ['CN', 'DT', 'TN'] });
    await expectClean();
    expect(await screen.findByRole('heading', { name: t('nomen.ins.batch', { file: 'cn.xls', year: '2027' }) })).toBeInTheDocument();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    press(t('nomen.ins.apply'));
    await waitFor(() => expect(calls().at(-1)).toBe('POST /api/core/trade-nomenclatures/imports/{id}/apply'));
  });

  it('fișierul necitibil spune de ce și nu trimite nimic', async () => {
    showScreen(<NomenclatureImportPage />, { reads: me([]) });
    const broken = xls();
    vi.spyOn(broken, 'arrayBuffer').mockRejectedValue(new Error('citire'));
    choose(broken);
    expect(await screen.findByText(t('purch.import.unreadable'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
  });

  it('fișierul ales se golește din câmp, ca același fișier să poată fi ales din nou', () => {
    showScreen(<NomenclatureImportPage />, { reads: me([]) });
    const input = field(t('nomen.ins.file'));
    const cleared = vi.spyOn(input as HTMLInputElement, 'value', 'set');
    choose(xls());
    expect(cleared).toHaveBeenCalledWith('');
  });

  it('marcajul termenului de livrare se salvează cu ecranul blocat până la recitire', async () => {
    const { gate, open } = held();
    const permissions = ['Core.CnNomenclature.Manage'];
    const terms = { ...nomenclatures, deliveryTerms: [{ code: 'CIF', nameRo: 'CIF', mainCarriagePaidBySeller: false, insurancePaidBySeller: false }] };
    showScreen(<TradeNomenclaturesPage />, { permissions, reads: { ...me(permissions), [NOMENCLATURES]: terms } });
    const box = await screen.findByLabelText(t('nomen.trade.carriage'));
    await waitFor(() => expect(box).toBeEnabled());
    changeReads({ [NOMENCLATURES]: () => gate.then(() => terms) });
    fireEvent.click(box);
    await expectLockedUntil(open);
    expect(writes).toHaveLength(1);
  });
});

describe('importul din Excel', () => {
  it('fișierul ales se golește din câmp, ca același fișier, corectat, să poată fi ales din nou', async () => {
    showScreen(<ImportRunner template={() => Promise.reject(new Error('fără șablon'))} run={() => Promise.resolve(answer)} onImported={() => undefined} />, {
      reads: me([]),
    });
    const input = field(t('purch.import.choose'));
    const cleared = vi.spyOn(input as HTMLInputElement, 'value', 'set');
    fireEvent.change(input, { target: { files: [new File(['x'], 'preturi.xlsx')] } });
    expect(cleared).toHaveBeenCalledWith('');
    await waitFor(() => expect(screen.getByRole('button', { name: t('purch.import.check') })).toBeEnabled());
  });

  const answer: ImportResult = {
    totalRows: 1,
    validRows: 1,
    updatedRows: 0,
    errorRows: 0,
    importedRows: 1,
    errors: [],
    warnings: [],
  } as unknown as ImportResult;

  it('verificarea și importul se trimit o dată fiecare, cu ecranul blocat până la recitirea datelor', async () => {
    const { gate, open } = held();
    const sentKinds: boolean[] = [];
    const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
    const { clientMock } = await import('../testing/formHarness');
    const send = async (_: unknown, confirm: boolean) => {
      sentKinds.push(confirm);
      await clientMock.api.POST('/import');
      return answer;
    };
    const onImported = vi.fn(async () => {
      await gate;
    });
    showScreen(<ImportRunner template={() => Promise.reject(new Error('fără șablon'))} run={send} onImported={onImported} />, { reads: me([]) });
    fireEvent.change(field(t('purch.import.choose')), { target: { files: [new File(['x'], 'preturi.xlsx')] } });
    const check = () => press(t('purch.import.check'));
    await waitFor(() => expect(screen.getByRole('button', { name: t('purch.import.check') })).toBeEnabled());
    check();
    check();
    await waitFor(() => expect(screen.getByRole('button', { name: t('purch.import.run') })).toBeEnabled());
    expect(sentKinds).toEqual([false]);
    press(t('purch.import.run'));
    press(t('purch.import.run'));
    await waitFor(() => expect(onImported).toHaveBeenCalledTimes(1));
    await expectLockedUntil(open);
    expect(sentKinds).toEqual([false, true]);
    expect(notify).toHaveBeenCalledWith(t('purch.import.notify', { count: 1 }));
  });
});

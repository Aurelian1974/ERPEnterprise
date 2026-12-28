import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { PartnersPage } from './PartnersPage';

// Fișa partenerului cu taburile ei (UI-18, R236-7).

const download = vi.hoisted(() => vi.fn());

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', () => ({ downloadFile: download }));
// Utilizatorul din harness nu are noduri și module: aici vede toată firma, cu Vânzări și Achiziții licențiate.
vi.mock('react-router', async (original) => {
  const router = await original<typeof import('react-router')>();
  return { ...router, useOutletContext: () => ({ ...router.useOutletContext<object>(), companies: [], nodes: [], modules: ['Sales', 'Purchasing'] }) };
});
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Field', async (original) => {
  const { fieldMock } = await import('../testing/formHarness');
  // Butoanele de lângă câmp („Preia de la ANAF”) vin prin `hint`, pe care câmpul simplu din harness nu îl desenează.
  const TextField = ({ hint, ...field }: Parameters<typeof fieldMock.TextField>[0] & { hint?: ReactNode }) => (
    <>
      <fieldMock.TextField {...field} />
      {hint}
    </>
  );
  return { ...(await original<object>()), ...fieldMock, TextField };
});
// Localitatea se alege din lista județului; aici alegerea e scrisă direct, cu codul ei SIRUTA.
vi.mock('../org/CityField', () => ({
  CityField: ({ form, label }: { form: { setValue: (name: string, value: unknown, options: object) => void }; label: string }) => (
    <input
      aria-label={label}
      onChange={(e) => {
        form.setValue('city', e.target.value, { shouldDirty: true });
        form.setValue('citySirutaCode', 54975, { shouldDirty: true });
      }}
    />
  ),
}));
// Lista Syncfusion nu se desenează în jsdom: fiecare rând e un buton care îl alege.
vi.mock('@syncfusion/ej2-react-grids', async (original) => ({
  ...(await original<object>()),
  GridComponent: ({ dataSource, rowSelected }: { dataSource: readonly { id: number }[]; rowSelected: (args: { data: unknown }) => void }) => (
    <ul>
      {dataSource.map((row) => (
        <li key={row.id}>
          <button type="button" onClick={() => rowSelected({ data: row })}>{`rândul ${String(row.id)}`}</button>
        </li>
      ))}
    </ul>
  ),
}));
// Taburile altor module: aici contează numai că fișa le ține montate.
const foreignTab = vi.hoisted(() => (label: string) => {
  const Tab = () => <input aria-label={label} defaultValue="" />;
  return Tab;
});
vi.mock('../sales/CustomerTermsPanel', () => ({ CustomerTermsPanel: foreignTab('vânzări') }));
vi.mock('../purchasing/SupplierTermsPanel', () => ({ SupplierTermsPanel: foreignTab('achiziții') }));
vi.mock('../dimensions/DefaultDimensions', () => ({ DefaultDimensionsTab: foreignTab('dimensiuni') }));

beforeEach(() => download.mockReset());
afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(key) }));
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const broken = () => {
  throw new Error('citire eșuată');
};
const pressIn = (scope: HTMLElement, key: TextKey) => {
  fireEvent.click(within(scope).getByRole('button', { name: t(key) }));
};
const settled = async (count: number) => {
  await waitFor(() => expect(writes).toHaveLength(count));
  await waitFor(() => expect(screenLock.isLocked()).toBe(false));
};

const orgLookups = {
  countries: [
    { code: 'RO', name: 'România', isEu: true },
    { code: 'DE', name: 'Germania', isEu: true },
  ],
  counties: [
    { countryCode: 'RO', code: 'CJ', name: 'Cluj' },
    { countryCode: 'RO', code: 'B', name: 'București' },
  ],
  precisionPolicies: [],
  documentTypes: [],
  addressTypes: [{ id: 1, code: 'LIV', name: 'Livrare', isActive: true }],
};
const lookups = {
  groups: [],
  properties: [
    { id: 10, code: 'ZONA', name: 'Zona', dataType: 1, appliesTo: 3, section: 'Comercial', sortOrder: 10, isRequired: false, isFilterable: false },
    { id: 11, code: 'AGENT', name: 'Agent', dataType: 1, appliesTo: 3, section: 'Comercial', sortOrder: 20, isRequired: false, isFilterable: false },
  ],
  options: [],
  users: [],
  companies: [],
};
const office = { countryCode: 'RO', countyCode: 'CJ', city: 'Cluj-Napoca', citySirutaCode: 54975, postalCode: null, phone: null, email: null };
const address = (id: number, street: string) => ({
  id,
  partnerId: 5,
  addressType: 1,
  name: null,
  address: street,
  ...office,
  isDefault: false,
  isActive: true,
  rowVersion: 'A1',
});
const account = (id: number, bankName: string) => ({
  id,
  partnerId: 5,
  iban: `RO49AAAA1B3100759384000${String(id)}`,
  bankName,
  currency: 'RON',
  isDefault: false,
  isActive: true,
  rowVersion: 'C1',
});
const contact = (id: number, name: string) => ({
  id,
  partnerId: 5,
  name,
  role: null,
  phone: '0700000000',
  email: null,
  notes: null,
  isActive: true,
  rowVersion: 'P1',
});
const partner = (patch: object = {}) => ({
  id: 5,
  code: 'P5',
  name: 'Alfa SRL',
  partnerType: 1,
  fiscalCode: 'RO123',
  isCustomer: true,
  isSupplier: true,
  partnerGroupId: null,
  vatPayer: true,
  vatOnCollection: false,
  anafInactive: false,
  anafCheckedAt: null,
  tradeRegisterNo: null,
  address: 'Strada 1',
  ...office,
  intraGroupCompanyId: null,
  documentLanguage: null,
  hasPersonalId: false,
  isActive: true,
  createdAt: '2026-01-01T08:00:00Z',
  modifiedByName: 'Ana',
  lastChangedAt: '2026-12-01T08:00:00Z',
  rowVersion: 'V1',
  ownerLevel: 0,
  ownerNodeId: null,
  ownerName: null,
  properties: [],
  addresses: [address(21, 'Depozit A'), address(22, 'Depozit B')],
  bankAccounts: [account(31, 'Banca A'), account(32, 'Banca B')],
  contacts: [contact(41, 'Ion'), contact(42, 'Maria')],
  ...patch,
});
const free = { partnerId: 5, blockedFor: 0, reason: null, blockedAt: null, blockedByName: null, blockRowVersion: 'B1' };

interface Options {
  readonly reads?: Readonly<Record<string, unknown>>;
  readonly at?: string;
  readonly writes?: Readonly<Record<string, unknown>>;
  readonly permissions?: readonly string[];
}
const MANAGE = 'Core.Partner.Manage';
const show = ({ reads = {}, at = '/?id=5', writes: answers = {}, permissions = [MANAGE] }: Options = {}) =>
  showScreen(<PartnersPage />, {
    reads: {
      '/api/core/owner-options/{entity}': { companyName: 'Demo', nodes: [] },
      '/api/core/org/lookups': orgLookups,
      '/api/core/partners/lookups': lookups,
      '/api/core/partners': {
        items: [5, 6].map((id) => ({
          id,
          code: `P${String(id)}`,
          name: `Partenerul ${String(id)}`,
          partnerType: 1,
          fiscalCode: 'RO1',
          isCustomer: true,
          isSupplier: false,
          vatPayer: true,
          anafInactive: false,
          anafCheckedAt: null,
          blockedFor: 0,
          isActive: true,
          ownerLevel: 0,
          ownerName: null,
        })),
        total: 2,
        activeCount: 2,
      },
      '/api/core/partners/{id}': (init: { params: { path: { id: number } } }) => partner({ id: init.params.path.id }),
      '/api/core/partners/{id}/block': free,
      '/api/core/currencies': [{ code: 'RON', name: 'Leu', isActive: true }],
      '/api/sales/customers/{partnerId}/terms': { creditLimitAmount: null, effectiveCreditCheckMode: 1 },
      ...reads,
    },
    permissions: ['Core.Dimension.Manage', 'Sales.CustomerTerms.View', 'Purch.SupplierTerms.View', ...permissions],
    path: '/',
    at,
    writes: answers,
  });
const openPartner = async (options?: Options) => {
  const view = show(options);
  await screen.findByRole('form', { name: 'Alfa SRL' });
  return view;
};
const card = () => document.querySelector<HTMLElement>('#partner-form form') as HTMLElement;
const nameField = () => within(card()).getByLabelText(`${t('partner.field.name')} *`);
const street = () => within(card()).getByLabelText(`${t('field.address')} *`);
const save = () => pressIn(card(), 'common.save');

describe('fișa partenerului: datele generale și proprietățile', () => {
  it('se păzește de la prima editare, iar salvarea eșuată păstrează ce s-a scris', async () => {
    await openPartner();
    await expectClean();
    type(nameField(), 'Alfa SA');
    await expectSaveCycle(save);
    expect(writes.at(-1)?.call).toBe('PUT /api/core/partners/{id}');
    expect(lastBody()).toMatchObject({ id: 5, name: 'Alfa SA', rowVersion: 'V1' });
  });

  it('salvarea oprită de un câmp din alt tab deschide tab-ul lui (R232)', async () => {
    await openPartner();
    type(nameField(), '');
    openTab('partner.tab.properties');
    save();
    await waitFor(() => expect(screen.getByRole('tab', { name: t('partner.tab.general') })).toHaveAttribute('aria-selected', 'true'));
    expect(nameField()).toBeInvalid();
    expect(writes).toHaveLength(0);
  });

  it('salvare reușită cu recitirea eșuată: ce se scrie apoi rămâne și pleacă cu versiunea nouă', async () => {
    const { client } = await openPartner();
    type(nameField(), 'Alfa SA');
    changeReads({ '/api/core/partners/{id}': broken });
    save();
    await settled(1);
    await expectClean();
    type(street(), 'Strada 2');
    await expectDirty();
    // „Anulează” revine la ce s-a salvat, nu la ce era pe ecran înaintea salvării.
    pressIn(card(), 'common.cancel');
    await expectClean();
    expect(nameField()).toHaveValue('Alfa SA');
    type(street(), 'Strada 2');
    save();
    await settled(2);
    expect(lastBody()).toMatchObject({ name: 'Alfa SA', address: 'Strada 2', rowVersion: 'NOU' });
    type(street(), 'Strada 3');
    changeReads({ '/api/core/partners/{id}': partner({ name: 'Alfa SA', address: 'Strada 2', rowVersion: 'NOU' }) });
    await rereadAll(client);
    expect(street()).toHaveValue('Strada 3');
    save();
    await settled(3);
    expect(lastBody()).toMatchObject({ address: 'Strada 3', rowVersion: 'NOU' });
  });

  it('un coleg schimbă alt câmp: valoarea lui intră în formular, iar ce s-a scris aici rămâne', async () => {
    const { client } = await openPartner();
    type(street(), 'Strada mea');
    type(within(card()).getByLabelText('Zona'), 'Vest');
    changeReads({
      '/api/core/partners/{id}': partner({ name: 'Al colegului', properties: [{ propertyDefinitionId: 11, valueText: 'Dan' }], rowVersion: 'V2' }),
    });
    await rereadAll(client);
    expect(nameField()).toHaveValue('Al colegului');
    expect(shown('Dan')).toBe(true);
    expect(street()).toHaveValue('Strada mea');
    await expectDirty();
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Al colegului', address: 'Strada mea', rowVersion: 'V2' });
    expect(lastBody().properties).toMatchObject([
      { propertyDefinitionId: 10, valueText: 'Vest' },
      { propertyDefinitionId: 11, valueText: 'Dan' },
    ]);
  });

  it('un coleg schimbă același câmp: salvarea pleacă cu versiunea veche; „Anulează” aduce datele lui', async () => {
    const { client } = await openPartner();
    type(nameField(), 'Al meu');
    changeReads({ '/api/core/partners/{id}': partner({ name: 'Al colegului', rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(nameField()).toHaveValue('Al meu');
    failWrites(true);
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ name: 'Al meu', rowVersion: 'V1' });
    expect(await within(card()).findByRole('alert')).toBeInTheDocument();
    failWrites(false);
    pressIn(card(), 'common.cancel');
    await expectClean();
    expect(nameField()).toHaveValue('Al colegului');
    type(street(), 'Strada 2');
    save();
    await settled(2);
    expect(lastBody()).toMatchObject({ name: 'Al colegului', address: 'Strada 2', rowVersion: 'V2' });
  });

  it('CNP-ul scris nu mai pleacă a doua oară după recitire', async () => {
    const person = { partnerType: 4, fiscalCode: null, hasPersonalId: true };
    await openPartner({ reads: { '/api/core/partners/{id}': partner(person) } });
    pressIn(card(), 'partner.personalId.change');
    await expectDirty();
    type(within(card()).getByLabelText(t('partner.field.personalId')), '1800101123456');
    changeReads({ '/api/core/partners/{id}': partner({ ...person, rowVersion: 'NOU' }) });
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ changePersonalId: true, personalId: '1800101123456' });
    await waitFor(() => expect(shown('1800101123456')).toBe(false));
    await expectClean();
    type(street(), 'Strada 2');
    save();
    await settled(2);
    expect(lastBody()).toMatchObject({ changePersonalId: false, personalId: null, rowVersion: 'NOU' });
  });

  it('un câmp gol completat și golit la loc nu e o modificare', async () => {
    await openPartner({ reads: { '/api/core/partners/{id}': partner({ phone: null }) } });
    const phone = within(card()).getByLabelText(t('field.phone'));
    type(phone, '0722');
    await expectDirty();
    type(phone, '');
    await expectClean();
  });

  it('un coleg schimbă și el CNP-ul: salvarea pleacă cu versiunea veche; „păstrează” renunță la cel scris', async () => {
    const person = { partnerType: 4, fiscalCode: null, hasPersonalId: true };
    const { client } = await openPartner({ reads: { '/api/core/partners/{id}': partner(person) } });
    pressIn(card(), 'partner.personalId.change');
    type(within(card()).getByLabelText(t('partner.field.personalId')), '1800101123456');
    changeReads({ '/api/core/partners/{id}': partner({ ...person, rowVersion: 'V2' }) });
    await rereadAll(client);
    failWrites(true);
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ changePersonalId: true, personalId: '1800101123456', rowVersion: 'V1' });
    failWrites(false);
    pressIn(card(), 'partner.personalId.keep');
    await expectClean();
    type(street(), 'Strada 2');
    save();
    await settled(2);
    expect(lastBody()).toMatchObject({ changePersonalId: false, personalId: null, rowVersion: 'V2' });
  });

  it('un coleg adaugă CNP-ul care lipsea: cel scris aici rămâne pe ecran și nu se pierde cu mesaj de reușită', async () => {
    const person = { partnerType: 4, fiscalCode: null, hasPersonalId: false };
    const { client } = await openPartner({ reads: { '/api/core/partners/{id}': partner(person) } });
    type(within(card()).getByLabelText(t('partner.field.personalId')), '1800101123456');
    changeReads({ '/api/core/partners/{id}': partner({ ...person, hasPersonalId: true, rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(within(card()).getByLabelText(t('partner.field.personalId'))).toHaveValue('1800101123456');
    failWrites(true);
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ changePersonalId: true, personalId: '1800101123456', rowVersion: 'V1' });
  });

  it('un coleg adaugă CNP-ul care lipsea, iar aici nu s-a scris: al lui rămâne', async () => {
    const person = { partnerType: 4, fiscalCode: null, hasPersonalId: false };
    const { client } = await openPartner({ reads: { '/api/core/partners/{id}': partner(person) } });
    changeReads({ '/api/core/partners/{id}': partner({ ...person, hasPersonalId: true, rowVersion: 'V2' }) });
    await rereadAll(client);
    expect(within(card()).getByText(t('partner.personalId.hidden'))).toBeInTheDocument();
    type(street(), 'Strada 2');
    save();
    await settled(1);
    expect(lastBody()).toMatchObject({ changePersonalId: false, personalId: null, rowVersion: 'V2' });
  });

  it('alt partener și partenerul nou întreabă', async () => {
    await openPartner();
    type(nameField(), 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'Partenerul 6' }));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: t('partner.new') }));
    await answerLeave(true);
    expect(await screen.findByRole('form', { name: t('partner.newTitle') })).toBeInTheDocument();
    expect(shown('Scris')).toBe(false);
  });

  it('partener nou: „Anulează” nu întreabă, iar salvarea deschide fișa lui', async () => {
    const { router } = show({ at: '/?nou=1', writes: { '/api/core/partners': { id: 6, rowVersion: 'V1' } } });
    await screen.findByRole('form', { name: t('partner.newTitle') });
    type(nameField(), 'Nou');
    await expectDirty();
    pressIn(card(), 'common.cancel');
    noQuestion();
    await waitFor(() => expect(router.state.location.search).toBe(''));
    fireEvent.click(screen.getByRole('button', { name: t('partner.new') }));
    await screen.findByRole('form', { name: t('partner.newTitle') });
    type(nameField(), 'Nou');
    type(within(card()).getByLabelText(`${t('partner.field.fiscalCode.1')} *`), 'RO7');
    type(street(), 'Strada 7');
    type(within(card()).getByLabelText(t('field.county')), 'CJ');
    type(within(card()).getByLabelText(`${t('field.city')} *`), 'Cluj-Napoca');
    await expectSaveCycle(save);
    expect(writes.at(-1)?.call).toBe('POST /api/core/partners');
    await waitFor(() => expect(router.state.location.search).toBe('?id=6'));
    noQuestion();
  });

  it('datele de la ANAF se așteaptă cu ecranul blocat, apoi se păzesc', async () => {
    const answer = held();
    const company = {
      fiscalCode: 'RO123',
      name: 'Alfa din registru',
      tradeRegisterNo: null,
      vatPayer: true,
      vatOnCollection: false,
      anafInactive: false,
      splitVat: false,
      eInvoiceRegistered: true,
      registrationState: null,
      address: 'Strada ANAF',
      city: 'Cluj-Napoca',
      countyCode: 'CJ',
      postalCode: null,
      phone: null,
      checkedAt: '2026-12-26T08:00:00Z',
      citySirutaCode: 54975,
    };
    await openPartner({ reads: { '/api/core/anaf/companies/{fiscalCode}': () => answer.gate.then(() => company) } });
    pressIn(card(), 'partner.anaf.fetch');
    await waitFor(() => expect(screenLock.isLocked()).toBe(true));
    await answer.open();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(nameField()).toHaveValue('Alfa din registru');
    expect(within(card()).getByText(t('partner.anaf.eInvoice'))).toBeInTheDocument();
    await expectDirty();
    pressIn(card(), 'common.cancel');
    expect(nameField()).toHaveValue('Alfa SRL');
    expect(within(card()).queryByText(t('partner.anaf.eInvoice'))).toBeNull();
    await expectClean();
  });

  it('afișarea CNP-ului se trimite o singură dată și nu atinge ce s-a scris', async () => {
    await openPartner({
      reads: { '/api/core/partners/{id}': partner({ partnerType: 4, fiscalCode: null, hasPersonalId: true }) },
      writes: { '/api/core/partners/{id}/personal-id': { personalId: '1800101123456' } },
      permissions: [MANAGE, 'Core.Partner.ViewPersonalData'],
    });
    type(street(), 'Strada mea');
    const reveal = within(card()).getByRole('button', { name: t('partner.personalId.show') });
    fireEvent.click(reveal);
    fireEvent.click(reveal);
    expect(await within(card()).findByText('1800101123456')).toBeInTheDocument();
    await settled(1);
    expect(street()).toHaveValue('Strada mea');
    await expectDirty();
  });

  it('cât se așteaptă răspunsul salvării, ecranul e blocat', async () => {
    const answer = held();
    await openPartner({ writes: { '/api/core/partners/{id}': () => answer.gate } });
    type(nameField(), 'Alfa SA');
    save();
    await expectLockedUntil(answer.open);
  });

  it('fără drept de modificare nimic nu se păzește și nu se salvează', async () => {
    await openPartner({ permissions: [] });
    expect(within(card()).queryByRole('button', { name: t('common.save') })).toBeNull();
    type(nameField(), 'Scris');
    await expectClean();
    openTab('partner.tab.addresses');
    fireEvent.click(screen.getByRole('button', { name: 'rândul 21' }));
    expect(screen.queryByRole('form', { name: t('address.edit') })).toBeNull();
  });

  it('trecerea prin toate taburile păstrează ce s-a scris, și în cele ale altor module', async () => {
    await openPartner();
    type(nameField(), 'Scris în fișă');
    openTab('partner.tab.contacts');
    fireEvent.click(screen.getByRole('button', { name: 'rândul 41' }));
    type(within(screen.getByRole('form', { name: t('contact.edit') })).getByLabelText(t('field.contactName')), 'Scris la contact');
    const foreign = [
      ['partner.tab.sales', 'vânzări'],
      ['partner.tab.purchasing', 'achiziții'],
      ['tab.dimensions', 'dimensiuni'],
    ] as const;
    for (const [tab, label] of foreign) {
      openTab(tab);
      type(screen.getByLabelText(label), `scris la ${label}`);
    }
    for (const tab of screen.getAllByRole('tab')) {
      fireEvent.click(tab);
      noQuestion();
    }
    openTab('partner.tab.general');
    expect(nameField()).toHaveValue('Scris în fișă');
    expect(shown('Scris la contact')).toBe(true);
    for (const [, label] of foreign) {
      expect(shown(`scris la ${label}`)).toBe(true);
    }
  });

  it('clientul și furnizorul debifați: taburile lor deschise rămân, cu ce e scris în ele', async () => {
    const { client } = await openPartner();
    openTab('partner.tab.purchasing');
    type(screen.getByLabelText('achiziții'), 'început');
    changeReads({ '/api/core/partners/{id}': partner({ isCustomer: false, isSupplier: false }) });
    await rereadAll(client);
    // Tabul nedeschis dispare, cel deschis își păstrează butonul.
    await waitFor(() => expect(screen.queryByRole('tab', { name: t('partner.tab.sales') })).toBeNull());
    openTab('partner.tab.general');
    openTab('partner.tab.purchasing');
    expect(screen.getByLabelText('achiziții')).toBeVisible();
    expect(shown('început')).toBe(true);
  });

  it('salvarea fișei nu ia rândul început în alt tab', async () => {
    await openPartner();
    type(nameField(), 'Alfa SA');
    openTab('partner.tab.contacts');
    fireEvent.click(screen.getByRole('button', { name: t('contact.add') }));
    type(within(screen.getByRole('form', { name: t('contact.edit') })).getByLabelText(t('field.contactName')), 'Început');
    openTab('partner.tab.general');
    save();
    await settled(1);
    expect(shown('Început')).toBe(true);
    await expectDirty();
  });

  it('exportul se vede numai cu dreptul lui, nu cu cel de modificare (R229)', async () => {
    await openPartner();
    expect(screen.queryByRole('button', { name: t('partner.export') })).toBeNull();
  });

  it('exportul nu blochează ecranul și nu întreabă', async () => {
    let finish: () => void = () => undefined;
    download.mockReturnValue(new Promise<void>((resolve) => (finish = resolve)));
    await openPartner({ permissions: [MANAGE, 'Core.Partner.Export'] });
    type(nameField(), 'Scris');
    fireEvent.click(screen.getByRole('button', { name: t('partner.export') }));
    await waitFor(() => expect(download).toHaveBeenCalledTimes(1));
    expect(screenLock.isLocked()).toBe(false);
    noQuestion();
    await act(async () => {
      finish();
      await Promise.resolve();
    });
    expect(shown('Scris')).toBe(true);
  });
});

/** Taburile cu listă și formular sub ea: același comportament, fiecare cu garda lui. */
const rowTabs = [
  {
    what: 'adresele',
    tab: 'partner.tab.addresses',
    add: 'address.add',
    edit: 'address.edit',
    field: 'field.address',
    rows: [21, 22],
    values: ['Depozit A', 'Depozit B'],
    path: 'PUT /api/core/partners/{partnerId}/addresses/{id}',
    body: { address: 'Scris aici', rowVersion: 'A1' },
  },
  {
    what: 'conturile',
    tab: 'partner.tab.bank',
    add: 'bank.add',
    edit: 'bank.edit',
    field: 'field.bank',
    rows: [31, 32],
    values: ['Banca A', 'Banca B'],
    path: 'PUT /api/core/partners/{partnerId}/bank-accounts/{id}',
    body: { bankName: 'Scris aici', rowVersion: 'C1' },
  },
  {
    what: 'contactele',
    tab: 'partner.tab.contacts',
    add: 'contact.add',
    edit: 'contact.edit',
    field: 'field.contactName',
    rows: [41, 42],
    values: ['Ion', 'Maria'],
    path: 'PUT /api/core/partners/{partnerId}/contacts/{id}',
    body: { name: 'Scris aici', rowVersion: 'P1' },
  },
] as const;

describe.each(rowTabs)('$what partenerului', ({ tab, add, edit, field, rows, values, path, body }) => {
  const form = () => screen.getByRole('form', { name: t(edit) });
  const input = () => within(form()).getByLabelText(t(field));
  const row = (id: number) => fireEvent.click(screen.getByRole('button', { name: `rândul ${String(id)}` }));

  it('alt rând și „adaugă” întreabă numai de rândul început, nu și de fișă', async () => {
    await openPartner();
    type(nameField(), 'Scris în fișă');
    openTab(tab);
    row(rows[0]);
    noQuestion();
    row(rows[1]);
    noQuestion();
    expect(input()).toHaveValue(values[1]);
    type(input(), 'Scris aici');
    row(rows[1]);
    noQuestion();
    expect(input()).toHaveValue('Scris aici');
    row(rows[0]);
    await answerLeave(false);
    expect(input()).toHaveValue('Scris aici');
    row(rows[0]);
    await answerLeave(true);
    await waitFor(() => expect(input()).toHaveValue(values[0]));
    type(input(), 'Scris aici');
    fireEvent.click(screen.getByRole('button', { name: t(add) }));
    await answerLeave(true);
    await waitFor(() => expect(input()).toHaveValue(''));
    expect(nameField()).toHaveValue('Scris în fișă');
    await expectDirty();
  });

  it('salvarea: eșuată păstrează, reușită închide formularul și cu recitirea eșuată', async () => {
    await openPartner();
    openTab(tab);
    row(rows[0]);
    type(input(), 'Scris aici');
    changeReads({ '/api/core/partners/{id}': broken });
    await expectSaveCycle(() => pressIn(form(), 'common.save'));
    expect(writes.at(-1)?.call).toBe(path);
    expect(lastBody()).toMatchObject({ id: rows[0], partnerId: 5, ...body });
    expect(screen.queryByRole('form', { name: t(edit) })).toBeNull();
  });

  it('un coleg schimbă rândul: ce s-a scris rămâne, iar salvarea pleacă cu versiunea de la deschidere', async () => {
    const { client } = await openPartner();
    openTab(tab);
    row(rows[0]);
    type(input(), 'Scris aici');
    const changed = <T extends { id: number }>(list: readonly T[]) => list.map((r) => (r.id === rows[0] ? { ...r, rowVersion: 'ALTA' } : r));
    const { addresses, bankAccounts, contacts } = partner();
    changeReads({
      '/api/core/partners/{id}': partner({ addresses: changed(addresses), bankAccounts: changed(bankAccounts), contacts: changed(contacts), rowVersion: 'V2' }),
    });
    await rereadAll(client);
    expect(input()).toHaveValue('Scris aici');
    failWrites(true);
    pressIn(form(), 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject(body);
    expect(await within(form()).findByRole('alert')).toBeInTheDocument();
    // Eroarea lui nu rămâne peste rândul deschis după el.
    row(rows[1]);
    await answerLeave(true);
    await waitFor(() => expect(input()).toHaveValue(values[1]));
    expect(within(form()).queryByRole('alert')).toBeNull();
  });

  it('„Anulează” nu întreabă', async () => {
    await openPartner();
    openTab(tab);
    fireEvent.click(screen.getByRole('button', { name: t(add) }));
    type(input(), 'Scris aici');
    await expectDirty();
    pressIn(form(), 'common.cancel');
    noQuestion();
    await expectClean();
    expect(screen.queryByRole('form', { name: t(edit) })).toBeNull();
  });
});

it('valutele necitite se văd ca eroare la contul bancar', async () => {
  await openPartner({ reads: { '/api/core/currencies': broken } });
  openTab('partner.tab.bank');
  fireEvent.click(screen.getByRole('button', { name: t('bank.add') }));
  expect(await within(screen.getByRole('form', { name: t('bank.edit') })).findByRole('alert')).toBeInTheDocument();
});

describe('blocarea partenerului', () => {
  const openBlock = async (options?: Options) => {
    const view = await openPartner(options);
    openTab('partner.tab.block');
    const panel = await screen.findByRole('region', { name: t('block.title') });
    return { ...view, panel };
  };
  const flag = (panel: HTMLElement, key: TextKey) => within(panel).getByRole('checkbox', { name: t(key) });
  const reason = (panel: HTMLElement) => within(panel).getByLabelText(`${t('block.reason')} *`);
  const blocked = (patch: object = {}) => ({ ...free, blockedFor: 1, reason: 'Datorii', blockedAt: '2026-12-01T08:00:00Z', blockedByName: 'Ana', ...patch });

  it('ciclul de salvare, iar după recitirea eșuată a doua salvare pleacă cu versiunea nouă', async () => {
    const { panel } = await openBlock();
    fireEvent.click(flag(panel, 'block.partner.1'));
    type(reason(panel), 'Datorii');
    changeReads({ '/api/core/partners/{id}/block': broken });
    await expectSaveCycle(() => pressIn(panel, 'common.save'));
    expect(lastBody()).toMatchObject({ blockedFor: 1, reason: 'Datorii', rowVersion: 'B1' });
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    fireEvent.click(flag(panel, 'block.partner.4'));
    await expectDirty();
    writes.length = 0;
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ blockedFor: 5, reason: 'Datorii', rowVersion: 'NOU' });
  });

  it('motivul scris revine după scoaterea și punerea la loc a bifei', async () => {
    const { panel } = await openBlock();
    fireEvent.click(flag(panel, 'block.partner.1'));
    type(reason(panel), 'Datorii');
    fireEvent.click(flag(panel, 'block.partner.1'));
    // Fără bife și fără motiv, nu e nimic de salvat.
    await expectClean();
    fireEvent.click(flag(panel, 'block.partner.2'));
    expect(reason(panel)).toHaveValue('Datorii');
    await expectDirty();
  });

  it('deblocarea pleacă fără motiv', async () => {
    const { panel } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    fireEvent.click(flag(panel, 'block.partner.1'));
    await expectDirty();
    changeReads({ '/api/core/partners/{id}/block': { ...free, blockRowVersion: 'NOU' } });
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ blockedFor: 0, reason: null, rowVersion: 'B1' });
    await expectClean();
  });

  it('un coleg schimbă blocarea: neatinsă se actualizează, scrisă pleacă cu versiunea veche', async () => {
    const { panel, client } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    changeReads({ '/api/core/partners/{id}/block': blocked({ reason: 'Litigiu', blockRowVersion: 'B2' }) });
    await rereadAll(client);
    expect(reason(panel)).toHaveValue('Litigiu');
    await expectClean();
    type(reason(panel), 'Motivul meu');
    changeReads({ '/api/core/partners/{id}/block': blocked({ reason: 'Al colegului', blockRowVersion: 'B3' }) });
    await rereadAll(client);
    expect(reason(panel)).toHaveValue('Motivul meu');
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ reason: 'Motivul meu', rowVersion: 'B2' });
  });

  it('un coleg schimbă blocarea, iar aici se scot toate bifele: salvarea pleacă tot cu versiunea veche', async () => {
    const { panel, client } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    fireEvent.click(flag(panel, 'block.partner.2'));
    await expectDirty();
    changeReads({ '/api/core/partners/{id}/block': blocked({ blockedFor: 4, blockRowVersion: 'B3' }) });
    await rereadAll(client);
    fireEvent.click(flag(panel, 'block.partner.2'));
    fireEvent.click(flag(panel, 'block.partner.1'));
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ blockedFor: 0, rowVersion: 'B1' });
  });

  it('deblocarea nu șterge motivul schimbat între timp de un coleg: salvarea pleacă cu versiunea veche', async () => {
    const { panel, client } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    fireEvent.click(flag(panel, 'block.partner.1'));
    changeReads({ '/api/core/partners/{id}/block': blocked({ reason: 'Litigiu', blockRowVersion: 'B2' }) });
    await rereadAll(client);
    pressIn(panel, 'common.save');
    await settled(1);
    expect(lastBody()).toMatchObject({ blockedFor: 0, reason: null, rowVersion: 'B1' });
  });

  it('motivul scris peste al colegului nu mai revine după scoaterea și punerea la loc a bifei', async () => {
    const { panel, client } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    type(reason(panel), 'Motivul meu');
    changeReads({ '/api/core/partners/{id}/block': blocked({ reason: 'Al colegului', blockRowVersion: 'B2' }) });
    await rereadAll(client);
    fireEvent.click(flag(panel, 'block.partner.1'));
    fireEvent.click(flag(panel, 'block.partner.1'));
    expect(reason(panel)).toHaveValue('Al colegului');
    await expectClean();
  });

  it.each([
    ['neatins', undefined],
    ['scris', 'Motivul meu'],
  ])('un coleg schimbă motivul cât bifele sunt scoase: motivul %s nu revine peste al lui', async (_, typed) => {
    const { panel, client } = await openBlock({ reads: { '/api/core/partners/{id}/block': blocked() } });
    if (typed !== undefined) type(reason(panel), typed);
    fireEvent.click(flag(panel, 'block.partner.1'));
    changeReads({ '/api/core/partners/{id}/block': blocked({ reason: 'Al colegului', blockRowVersion: 'B2' }) });
    await rereadAll(client);
    fireEvent.click(flag(panel, 'block.partner.1'));
    expect(reason(panel)).toHaveValue('Al colegului');
    await expectClean();
  });

  it('blocarea salvată nu ia ce e scris în fișă', async () => {
    await openPartner();
    type(nameField(), 'Scris în fișă');
    openTab('partner.tab.block');
    const panel = await screen.findByRole('region', { name: t('block.title') });
    fireEvent.click(flag(panel, 'block.all'));
    type(reason(panel), 'Datorii');
    changeReads({ '/api/core/partners/{id}': partner({ rowVersion: 'V2' }) });
    pressIn(panel, 'common.save');
    await settled(1);
    expect(nameField()).toHaveValue('Scris în fișă');
    await expectDirty();
  });
});

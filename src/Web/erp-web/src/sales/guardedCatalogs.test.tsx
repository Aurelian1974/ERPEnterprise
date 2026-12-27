import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, rereadAll, showScreen, writes } from '../testing/formHarness';
import { AgentsPage } from './AgentsPage';
import { CustomerCatalogPage } from './CustomerCatalogPage';
import { CustomerTermsPanel } from './CustomerTermsPanel';
import { PriceChangesPage } from './PriceChangesPage';
import { PriceListsPage } from './PriceListsPage';
import { SalesNomenclaturesTab } from './SalesNomenclaturesTab';

// Nomenclatoarele, agenții, catalogul clienților și prețurile: alt rând, „nou”, altă filă sau alt client întreabă (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../format/date', async (original) => ({ ...(await original<object>()), todayIso: () => '2026-12-26' }));
vi.mock('../purchasing/UomSelect', () => ({ UomSelect: () => null }));
vi.mock('../inventory/LotPickers', async (original) => {
  const { useState } = await import('react');
  type Pick = { readonly id: number; readonly label: string; readonly name: string; readonly itemId: number };
  type Props = { readonly value: Pick | undefined; readonly onChange: (v: Pick | undefined) => void };
  /** Ca selectorul adevărat: ține singur textul scris, deci numai recrearea lui îl golește. */
  const picker = (label: string) =>
    function Picker({ value, onChange }: Props) {
      const [text, setText] = useState('');
      return (
        <input
          aria-label={label}
          value={value?.id ?? text}
          onChange={(e) => {
            const next = e.target.value;
            setText(next);
            onChange(next === '' ? undefined : { id: Number(next), label: next, name: `Client ${next}`, itemId: 1 });
          }}
        />
      );
    };
  return { ...(await original<object>()), VariantPicker: picker('varianta'), PartnerPicker: picker('partener') };
});

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (key: TextKey, index = 0) => {
  const target = screen.getAllByRole('button', { name: t(key) })[index];
  if (target === undefined) throw new Error(t(key));
  fireEvent.click(target);
};
const openTab = (key: TextKey) => fireEvent.click(screen.getByRole('tab', { name: t(key) }));
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const calls = () => writes.map((w) => w.call);
const user = {
  companyId: 1,
  userId: 1,
  modules: ['Sales'],
  permissions: [
    'Core.Nomenclature.Manage',
    'Sales.Nomenclature.Manage',
    'Sales.Agent.Manage',
    'Sales.CustomerItem.Manage',
    'Sales.CustomerTerms.Manage',
    'Sales.PriceList.Manage',
    'Sales.PriceList.View',
    'Sales.PriceChange.Prepare',
  ],
} as unknown as CurrentUser;

const row = (id: number, name: string, patch: object = {}) => ({ id, code: `C${String(id)}`, name, isActive: true, rowVersion: 'V1', ...patch });

/** Un formular început: `go` cere altceva; „Rămân” păstrează ce s-a scris, „Renunț” deschide ce s-a cerut. */
const expectAsks = async (go: () => void, written: string, opened: () => boolean) => {
  await expectDirty();
  go();
  await answerLeave(false);
  expect(shown(written)).toBe(true);
  go();
  await answerLeave(true);
  await waitFor(() => expect(opened()).toBe(true));
  expect(shown(written)).toBe(false);
  await expectClean();
};

describe('nomenclatoarele Vânzărilor', () => {
  const show = async () => {
    const nomenclature = { isSystem: false, isUsed: false };
    showScreen(<SalesNomenclaturesTab user={user} />, {
      reads: {
        '/api/core/payment-methods': {
          methods: [row(1, 'Metoda unu', nomenclature), row(2, 'Metoda doi', nomenclature)],
          meansCodes: [{ code: '10', nameRo: 'Bani' }],
        },
        '/api/sales/nomenclatures/{kind}': [row(1, 'Prima', nomenclature), row(2, 'A doua', nomenclature)],
      },
    });
    await screen.findByText('Metoda unu');
  };

  it('metodele de plată: altă metodă, „nou” și altă filă', async () => {
    await show();
    fireEvent.click(screen.getByText('Metoda unu'));
    type(screen.getByDisplayValue('Metoda unu'), 'Scris');
    fireEvent.click(screen.getByRole('cell', { name: 'Metoda unu' }));
    noQuestion();
    expect(shown('Scris')).toBe(true);
    await expectAsks(
      () => fireEvent.click(screen.getByText('Metoda doi')),
      'Scris',
      () => shown('Metoda doi'),
    );
    type(screen.getByDisplayValue('Metoda doi'), 'Scris');
    await expectAsks(
      () => press('sales.nom.addPayment'),
      'Scris',
      () => !shown('Metoda doi'),
    );
    type(screen.getByLabelText(t('field.name')), 'Scris');
    openTab('sales.nom.payment');
    noQuestion();
    await expectAsks(
      () => openTab('sales.nom.kind.2'),
      'Scris',
      () => screen.queryByText('Prima') !== null,
    );
  });

  it('nomenclatorul: altă valoare și „nou”; fără modificări nu întreabă', async () => {
    await show();
    openTab('sales.nom.kind.2');
    fireEvent.click(await screen.findByText('Prima'));
    fireEvent.click(screen.getByText('A doua'));
    noQuestion();
    expect(shown('A doua')).toBe(true);
    type(screen.getByDisplayValue('A doua'), 'Scris');
    await expectAsks(
      () => fireEvent.click(screen.getByText('Prima')),
      'Scris',
      () => shown('Prima'),
    );
    type(screen.getByDisplayValue('Prima'), 'Scris');
    await expectAsks(
      () => press('sales.nom.add'),
      'Scris',
      () => screen.queryByRole('heading', { name: t('sales.nom.add') }) !== null,
    );
  });
});

describe('agenții și zonele', () => {
  const portfolio = (id: number, partnerName: string) => ({
    id,
    partnerId: id,
    partnerName,
    isPrimary: true,
    validFrom: '2026-01-01',
    validTo: null,
    rowVersion: 'V1',
  });
  const show = async () => {
    showScreen(<AgentsPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/agents': [row(1, 'Ana', { agentKind: 1, validFrom: '2026-01-01' }), row(2, 'Bogdan', { agentKind: 1, validFrom: '2026-01-01' })],
        '/api/sales/portfolio': [portfolio(11, 'Alfa'), portfolio(12, 'Beta')],
        '/api/sales/zones': [row(21, 'Nord', { level: 1 }), row(22, 'Sud', { level: 1 })],
      },
    });
    await screen.findByText('Alfa');
    await expectClean();
  };
  const until = () => screen.getAllByLabelText('data').at(-1) as HTMLInputElement;

  it('altă filă întreabă cât fișa agentului e începută', async () => {
    await show();
    type(screen.getByDisplayValue('Ana'), 'Scris');
    openTab('sales.ag.tab.agents');
    noQuestion();
    await expectAsks(
      () => openTab('sales.ag.tab.zones'),
      'Scris',
      () => screen.queryByText('Nord') !== null,
    );
  });

  it('portofoliul: alt rând și „nou” întreabă de rândul început, nu și de fișa agentului', async () => {
    await show();
    type(screen.getByDisplayValue('Ana'), 'Agent scris');
    fireEvent.click(screen.getByText('Alfa'));
    noQuestion();
    expect(shown('Alfa')).toBe(true);
    fireEvent.click(screen.getByText('Beta'));
    noQuestion();
    expect(shown('Beta')).toBe(true);
    fireEvent.click(screen.getByText('Alfa'));
    noQuestion();
    expect(shown('Agent scris')).toBe(true);
    type(screen.getByDisplayValue('Agent scris'), 'Ana');
    await expectClean();

    type(until(), '2027-05-05');
    await expectAsks(
      () => fireEvent.click(screen.getByText('Beta')),
      '2027-05-05',
      () => shown('Beta'),
    );
    type(until(), '2027-05-05');
    await expectAsks(
      () => press('sales.pf.add'),
      '2027-05-05',
      () => !shown('Beta'),
    );
  });

  it('mutarea portofoliului: și data e păzită, până la salvare', async () => {
    await show();
    press('sales.pf.move');
    await expectClean();
    type(until(), '2027-05-05');
    await expectDirty();
    type(until(), '2026-12-26');
    await expectClean();
    const to = screen.getAllByRole('combobox').find((s) => within(s).queryByText(t('common.choose')) !== null);
    if (to === undefined) throw new Error('agentul de destinație');
    type(to, '2');
    await expectSaveCycle(() => press('sales.pf.moveSave'));
  });

  it('zonele: altă zonă și „nou”', async () => {
    await show();
    openTab('sales.ag.tab.zones');
    const zone = (name: string) => screen.getByText((_, element) => element?.tagName === 'TD' && (element.textContent ?? '').endsWith(name));
    await screen.findByText('C21');
    fireEvent.click(zone('Nord'));
    type(screen.getByDisplayValue('Nord'), 'Scris');
    await expectAsks(
      () => fireEvent.click(zone('Sud')),
      'Scris',
      () => shown('Sud'),
    );
    type(screen.getByDisplayValue('Sud'), 'Scris');
    await expectAsks(
      () => press('sales.zone.add'),
      'Scris',
      () => screen.queryByRole('heading', { name: t('sales.zone.add') }) !== null,
    );
  });
});

describe('catalogul clienților', () => {
  const customer = (id: number, name: string) => ({ partnerId: id, partnerCode: `P${String(id)}`, partnerName: name });
  const item = (id: number, name: string) => ({
    id,
    itemVariantId: id,
    variantCode: `ART${String(id)}`,
    variantName: 'Articol',
    customerCode: `X${String(id)}`,
    customerName: name,
    orderUomId: 1,
    isListed: true,
    isActive: true,
    source: 1,
    rowVersion: 'V1',
  });
  const point = (address: number, name: string) => ({
    id: null,
    partnerId: 1,
    partnerAddressId: address,
    addressName: name,
    address: name,
    isDefault: false,
    isActive: false,
    rowVersion: null,
  });
  const show = async () => {
    const view = showScreen(<CustomerCatalogPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/customers': [customer(1, 'Alfa'), customer(2, 'Beta')],
        '/api/sales/customer-items': [item(1, 'Cod unu'), item(2, 'Cod doi')],
        '/api/sales/customers/{partnerId}/delivery-points': [point(31, 'Depozit'), point(32, 'Magazin')],
      },
    });
    await screen.findByText('Cod unu');
    await expectClean();
    return view;
  };
  const client = () => screen.getByRole('heading', { level: 2 }).textContent;
  const search = () => screen.getByLabelText<HTMLInputElement>(t('sales.cust.search'));
  const code = () => screen.getByLabelText<HTMLInputElement>(t('sales.cat.customerName'));

  it('codurile: alt rând și „nou” întreabă', async () => {
    await show();
    fireEvent.click(screen.getByText('Cod unu'));
    type(code(), 'Scris');
    await expectAsks(
      () => fireEvent.click(screen.getByText('Cod doi')),
      'Scris',
      () => code().value === 'Cod doi',
    );
    type(code(), 'Scris');
    await expectAsks(
      () => press('sales.cat.add'),
      'Scris',
      () => code().value === '',
    );
  });

  it('alt client întreabă, din listă și din căutare; clientul deschis, nu', async () => {
    await show();
    fireEvent.click(screen.getByText('Cod unu'));
    type(code(), 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'Alfa' }));
    noQuestion();
    type(screen.getByLabelText('partener'), '9');
    await answerLeave(false);
    expect([client(), code().value]).toEqual(['Alfa', 'Scris']);
    await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>('partener').value).toBe(''));
    fireEvent.click(screen.getByRole('button', { name: 'Beta' }));
    await answerLeave(false);
    expect([client(), code().value]).toEqual(['Alfa', 'Scris']);
    type(screen.getByLabelText('partener'), '9');
    await answerLeave(true);
    await waitFor(() => expect(client()).toBe('Client 9'));
    expect(shown('Scris')).toBe(false);
    await expectClean();
  });

  it('filtrarea: clientul implicit urmează lista, dar rămâne cât are modificări; cel ales rămâne', async () => {
    await show();
    type(search(), 'Beta');
    await waitFor(() => expect(client()).toBe('Beta'));
    type(search(), '');
    await waitFor(() => expect(client()).toBe('Alfa'));

    fireEvent.click(await screen.findByText('Cod unu'));
    type(code(), 'Scris');
    await expectDirty();
    type(search(), 'Beta');
    noQuestion();
    expect([client(), code().value]).toEqual(['Alfa', 'Scris']);
    await expectSaveCycle(() => press('common.save'));
    expect(client()).toBe('Alfa');

    fireEvent.click(screen.getByRole('button', { name: 'Beta' }));
    await waitFor(() => expect(client()).toBe('Beta'));
    type(search(), 'Alfa');
    expect(client()).toBe('Beta');
  });

  it('clientul ieșit din listă la reîncărcare rămâne deschis, cu numele lui, cât are modificări', async () => {
    const { client: queries } = await show();
    fireEvent.click(screen.getByText('Cod unu'));
    type(code(), 'Scris');
    await expectDirty();
    changeReads({ '/api/sales/customers': [customer(2, 'Beta')] });
    await queries.invalidateQueries();
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Alfa' })).toBeNull());
    expect([client(), code().value]).toEqual(['Alfa', 'Scris']);
  });

  it('cealaltă filă a clientului păstrează formularul; alt client pornește de la coduri', async () => {
    await show();
    fireEvent.click(screen.getByText('Cod unu'));
    type(code(), 'Scris');
    openTab('sales.cat.tab.points');
    noQuestion();
    fireEvent.click(await screen.findByText('Depozit', { selector: 'td' }));
    noQuestion();
    expect(screen.getByRole('heading', { name: 'Depozit' })).toBeTruthy();
    openTab('sales.cat.tab.items');
    expect(code().value).toBe('Scris');
    openTab('sales.cat.tab.points');
    expect(screen.getByRole('heading', { name: 'Depozit' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Beta' }));
    await answerLeave(true);
    await waitFor(() => expect(client()).toBe('Beta'));
    expect(screen.getByRole('tab', { name: t('sales.cat.tab.items') }).getAttribute('aria-selected')).toBe('true');
    expect(shown('Scris')).toBe(false);
  });

  it('punctele de livrare: alt punct neconfigurat întreabă, același nu', async () => {
    await show();
    openTab('sales.cat.tab.points');
    fireEvent.click(await screen.findByText('Depozit', { selector: 'td' }));
    const window = () => screen.getByPlaceholderText('08:00–12:00');
    type(window(), 'Scris');
    fireEvent.click(screen.getByText('Depozit', { selector: 'td' }));
    noQuestion();
    await expectAsks(
      () => fireEvent.click(screen.getByText('Magazin', { selector: 'td' })),
      'Scris',
      () => screen.queryByRole('heading', { name: 'Magazin' }) !== null,
    );
  });

  it('formularul început într-o filă nu e pus în discuție de rândurile celeilalte', async () => {
    await show();
    fireEvent.click(screen.getByText('Cod unu'));
    openTab('sales.cat.tab.points');
    fireEvent.click(await screen.findByText('Depozit', { selector: 'td' }));
    const window = () => screen.getByPlaceholderText('08:00–12:00');
    type(window(), 'Scris');
    await expectDirty();
    openTab('sales.cat.tab.items');
    fireEvent.click(screen.getByText('Cod doi'));
    noQuestion();
    expect(code().value).toBe('Cod doi');
    type(code(), 'Cod scris');
    openTab('sales.cat.tab.points');
    fireEvent.click(screen.getByText('Magazin', { selector: 'td' }));
    await answerLeave(true);
    await screen.findByRole('heading', { name: 'Magazin' });
    fireEvent.click(screen.getByText('Depozit', { selector: 'td' }));
    noQuestion();
    openTab('sales.cat.tab.items');
    expect(code().value).toBe('Cod scris');
    await expectDirty();
  });
});

describe('prețurile', () => {
  const list = (id: number, name: string) =>
    row(id, name, { kind: 1, currencyCode: 'RON', pricesIncludeVat: false, parentAdjustPct: '0', lineCount: 0, validFrom: '2026-01-01' });
  const showLists = async () => {
    showScreen(<PriceListsPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/price-lists': [list(1, 'Prima'), list(2, 'A doua')],
        '/api/sales/nomenclatures/{kind}': [row(3, 'Grupa', { reasonKind: 6 }), row(4, 'Alta', { reasonKind: 6 })],
      },
    });
    await screen.findByDisplayValue('Prima');
    await screen.findByRole('option', { name: /Grupa/ });
    await expectClean();
  };

  it('linia de preț: fiecare câmp e păzit până la salvare', async () => {
    await showLists();
    press('sales.pl.addLine');
    await expectClean();
    const form = screen.getByLabelText('varianta').closest('form');
    if (form === null) throw new Error('formularul liniei');
    const tick = within(form).getByLabelText(t('sales.pl.temporaryLine'));
    fireEvent.click(tick);
    await expectDirty();
    fireEvent.click(tick);
    await expectClean();
    const quantity = within(form).getByLabelText<HTMLInputElement>(t('sales.pl.col.minQty'));
    type(quantity, '5');
    await expectDirty();
    type(quantity, '0');
    await expectClean();
    await within(form).findByRole('option', { name: /Grupa/ });
    type(within(form).getByRole('combobox'), '3');
    await expectDirty();
    type(within(form).getByLabelText('varianta'), '7');
    type(
      within(form).getByLabelText((text) => text.startsWith(`${t('sales.pl.col.price')} (RON`)),
      '12',
    );
    await expectSaveCycle(() => {
      fireEvent.click(within(form).getByRole('button', { name: t('common.save') }));
    });
    // Garda se încheie la răspuns, iar formularul se închide după recitire.
    await waitFor(() => expect(screen.queryByLabelText('varianta')).toBeNull());
  });

  it('grupa aleasă și neatribuită: altă listă întreabă; după atribuire nu mai e o modificare', async () => {
    await showLists();
    const group = () => screen.getByLabelText<HTMLSelectElement>(t('sales.pl.group'));
    type(group(), '3');
    await expectSaveCycle(() => press('sales.pl.assign'));
    expect(group().value).toBe('3');
    // Altă grupă aleasă după atribuire e din nou o modificare.
    type(group(), '4');
    await expectDirty();
    type(group(), '');
    await expectClean();

    fireEvent.click(screen.getByRole('button', { name: 'C2' }));
    await waitFor(() => expect(shown('A doua')).toBe(true));
    type(group(), '3');
    await expectDirty();
    fireEvent.click(screen.getByRole('button', { name: 'C1' }));
    await answerLeave(false);
    expect(group().value).toBe('3');
    fireEvent.click(screen.getByRole('button', { name: 'C1' }));
    await answerLeave(true);
    await waitFor(() => expect(shown('Prima')).toBe(true));
    expect(group().value).toBe('');
    await expectClean();
  });

  it('modificarea de prețuri: varianta aleasă și neadăugată e păzită, și la acțiunile pe modificarea salvată', async () => {
    const change = row(5, 'Modificare', { number: 'MP5', status: 1, priceListId: 7, method: 1, value: '5', lineCount: 1, effectiveFrom: '2027-01-01' });
    showScreen(<PriceChangesPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/price-changes': [change],
        '/api/sales/price-changes/{id}': { header: change, lines: [] },
      },
    });
    const variant = await screen.findByLabelText<HTMLInputElement>('varianta');
    await expectClean();
    type(variant, '7');
    await expectDirty();
    for (const key of ['sales.pc.submit', 'sales.pc.cancel'] as const) {
      press(key);
      await answerLeave(false);
      expect(writes).toHaveLength(0);
      expect(variant.value).toBe('7');
    }
    press('sales.pc.submit');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toHaveLength(1));
  });
});

describe('modificarea de prețuri în ciornă', () => {
  const change = row(5, 'Modificare', { number: 'MP5', status: 1, priceListId: 7, method: 2, value: '5', lineCount: 1, effectiveFrom: '2027-01-01' });
  const priced = { itemVariantId: 1, itemId: null, variantCode: 'A1', variantName: 'Articol', minQty: '0', oldPrice: '4', calculatedPrice: '5', newPrice: '5' };
  const readsOf = (header: object) => ({
    '/api/core/me': user,
    '/api/sales/price-changes': [header],
    '/api/sales/price-changes/{id}': { header, lines: [{ ...priced, minPrice: null, isExcluded: false }] },
  });
  const open = async () => {
    const { client } = showScreen(<PriceChangesPage />, { reads: readsOf(change), writes: { '/api/sales/price-changes/preview': [] } });
    await screen.findByLabelText('varianta');
    await expectClean();
    return client;
  };
  const price = () => screen.getByLabelText<HTMLInputElement>(t('sales.pc.col.new'));

  it('„Calculează” întreabă numai când liniile sunt corectate de mână', async () => {
    await open();
    type(price(), '6');
    press('sales.pc.calculate');
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    expect(price().value).toBe('6');
    type(price(), '5');
    type(screen.getByDisplayValue('Modificare'), 'Alt nume');
    await expectDirty();
    press('sales.pc.calculate');
    noQuestion();
    await waitFor(() => expect(calls()).toHaveLength(1));
  });

  it('prețul ambiguu la care s-a renunțat nu oprește calculul (R239)', async () => {
    await open();
    type(price(), '1.500');
    press('sales.pc.calculate');
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/sales/price-changes/preview']));
  });

  it('acțiunea pe modificarea salvată readuce ce e pe server, după „Renunț”', async () => {
    await open();
    type(price(), '6');
    type(screen.getByLabelText('varianta'), '7');
    press('sales.pc.cancel');
    await answerLeave(false);
    expect(price().value).toBe('6');
    press('sales.pc.cancel');
    await answerLeave(true);
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: 'POST /api/sales/price-changes/{id}/cancel', body: { rowVersion: 'V1' } }));
    expect(price().value).toBe('5');
    expect(screen.queryByText(t('common.addChosenFirst'))).toBeNull();
    await expectClean();
  });

  it('modificarea aprobată de altcineva: varianta aleasă și neadăugată nu mai e pe ecran și nu se mai întreabă de ea', async () => {
    const client = await open();
    type(screen.getByLabelText('varianta'), '7');
    await expectDirty();
    changeReads(readsOf({ ...change, status: 3, rowVersion: 'V2' }));
    await rereadAll(client);
    expect(screen.queryByLabelText('varianta')).toBeNull();
    expect(screen.queryByText(t('common.addChosenFirst'))).toBeNull();
    await expectClean();
  });

  it('salvarea așteaptă ca varianta aleasă să fie adăugată sau golită', async () => {
    await open();
    type(price(), '6');
    const save = () => screen.getByRole<HTMLButtonElement>('button', { name: t('common.save') });
    expect(save().disabled).toBe(false);
    type(screen.getByLabelText('varianta'), '7');
    expect(save().disabled).toBe(true);
    expect(screen.getByText(t('common.addChosenFirst'))).toBeTruthy();
    press('sales.pc.addRow');
    expect(screen.queryByText(t('common.addChosenFirst'))).toBeNull();
    expect(screen.getAllByLabelText(t('sales.pc.col.new'))).toHaveLength(2);
  });
});

describe('condițiile clientului', () => {
  it('atribuirea listei de prețuri păstrează ce s-a scris în condiții, iar salvarea pleacă de la versiunea nouă', async () => {
    const terms = {
      partnerId: 3,
      isCustomer: true,
      isBlocked: false,
      customerGroupId: 1,
      currencyCode: 'RON',
      invoiceGrouping: 1,
      reservationPriority: 5,
      priceListId: null as number | null,
      notes: 'Notă veche',
      rowVersion: 'V1',
    };
    showScreen(<CustomerTermsPanel partnerId={3} user={user} />, {
      reads: {
        '/api/core/payment-methods': { methods: [] },
        '/api/sales/customers/{partnerId}/terms': terms,
        '/api/sales/price-lists': [row(7, 'Lista', { currencyCode: 'RON', partnerId: null })],
      },
    });
    const notes = await screen.findByDisplayValue('Notă veche');
    type(notes, 'Notă nouă');
    const option = await screen.findByRole('option', { name: /Lista/ });
    type(option.closest('select') as HTMLElement, '7');
    changeReads({ '/api/sales/customers/{partnerId}/terms': { ...terms, priceListId: 7, rowVersion: 'V2' } });
    press('sales.pl.assign');
    await waitFor(() => expect(calls()).toHaveLength(1));
    await waitFor(() => expect(screen.getByRole<HTMLButtonElement>('button', { name: t('sales.pl.assign') }).disabled).toBe(true));
    noQuestion();
    expect(shown('Notă nouă')).toBe(true);
    await expectSaveCycle(() => press('common.save'));
    expect(writes.at(-1)?.body).toMatchObject({ notes: 'Notă nouă', rowVersion: 'V2' });
  });

  it('„Anulează” readuce condițiile citite', async () => {
    showScreen(<CustomerTermsPanel partnerId={3} user={user} />, {
      reads: {
        '/api/core/payment-methods': { methods: [] },
        '/api/sales/customers/{partnerId}/terms': {
          partnerId: 3,
          isCustomer: true,
          isBlocked: false,
          customerGroupId: 1,
          currencyCode: 'RON',
          invoiceGrouping: 1,
          reservationPriority: 5,
          notes: 'Notă veche',
          rowVersion: 'V1',
        },
      },
    });
    type(await screen.findByDisplayValue('Notă veche'), 'Notă nouă');
    await expectDirty();
    press('common.cancel');
    expect(shown('Notă veche')).toBe(true);
    await expectClean();
  });
});

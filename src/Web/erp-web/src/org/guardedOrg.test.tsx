import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { EmployeesPage } from '../employees/EmployeesPage';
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
import { AddressCityPage } from './AddressCityPage';
import { OrgPage } from './OrgPage';

// Firmele și structura, cu listele fișei firmei, angajații și adresele fără localitate: nimic scris nu se pierde fără întrebare (UI-18, R236-7).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/useDebounced', () => ({ useDebounced: (value: unknown) => value }));
vi.mock('../components/Field', async (original) => {
  const { fieldMock } = await import('../testing/formHarness');
  const { useController } = await import('react-hook-form');
  const SwitchField = ({ control, name, label }: { control: never; name: string; label: string }) => {
    const { field } = useController({ control, name });
    return <input type="checkbox" aria-label={label} checked={field.value === true} onChange={(e) => field.onChange(e.target.checked)} />;
  };
  return { ...(await original<object>()), ...fieldMock, SwitchField, NumberField: fieldMock.TextField };
});
vi.mock('./CityField', async () => {
  const { useController } = await import('react-hook-form');
  return {
    CityField: ({ form, label }: { form: { control: never }; label: string }) => {
      const { field } = useController({ control: form.control, name: 'city' });
      return <input aria-label={label} value={(field.value as string | null) ?? ''} onChange={(e) => field.onChange(e.target.value)} />;
    },
  };
});
vi.mock('../roles/CompanyUsersTab', () => ({ CompanyUsersTab: () => null }));
vi.mock('@syncfusion/ej2-react-inputs', () => ({
  TextBoxComponent: ({ value, input, htmlAttributes }: { value: string; input: (args: { value: string }) => void; htmlAttributes?: object }) => (
    <input {...htmlAttributes} value={value} onChange={(e) => input({ value: e.target.value })} />
  ),
}));
vi.mock('@syncfusion/ej2-react-grids', () => ({
  ColumnDirective: () => null,
  ColumnsDirective: () => null,
  GridComponent: ({ dataSource, rowSelected }: { dataSource: { id: number }[]; rowSelected?: (args: { data: unknown }) => void }) => (
    <div role="grid">
      {dataSource.map((row) => (
        <button key={row.id} type="button" onClick={() => rowSelected?.({ data: row })}>{`rând ${String(row.id)}`}</button>
      ))}
    </div>
  ),
}));
/** Arborele: un clic cere întâi voie (`nodeSelecting`), ca TreeView; nodul se marchează numai dacă cererea nu e anulată. */
const marked: string[] = [];
vi.mock('@syncfusion/ej2-react-navigations', () => ({
  TreeViewComponent: ({ fields, nodeSelecting }: { fields: { dataSource: { id: string }[] }; nodeSelecting: (args: { cancel: boolean }) => void }) => (
    <ul>
      {fields.dataSource.map((node) => (
        <li key={node.id}>
          <button
            type="button"
            onClick={() => {
              const args = { cancel: false, isInteracted: true, nodeData: { id: node.id } };
              nodeSelecting(args);
              if (!args.cancel) marked.push(node.id);
            }}
          >{`nod ${node.id}`}</button>
        </li>
      ))}
    </ul>
  ),
}));

afterEach(() => {
  unsavedChanges.clear();
  marked.length = 0;
});

const type = (label: TextKey, value: string, index = 0) => {
  const field = screen.getAllByLabelText(t(label))[index];
  if (field === undefined) throw new Error(t(label));
  fireEvent.change(field, { target: { value } });
};
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const shown = (value: string) => screen.queryByDisplayValue(value) !== null;
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const failed = () => {
  throw new Error('Rețea');
};

const address = {
  address: 'Str. Unu 1',
  city: 'Berlin',
  citySirutaCode: null,
  countyCode: null,
  countryCode: 'DE',
  postalCode: null,
  phone: null,
  email: null,
};
const company = {
  ...address,
  id: 5,
  groupId: null,
  code: 'EXD',
  name: 'Exemplu SRL',
  fiscalCode: '12345674',
  vatPayer: true,
  vatOnCollection: false,
  tradeRegisterNo: 'J40/1234/2015',
  shareCapital: '200.00',
  functionalCurrency: 'RON',
  defaultPrecisionPolicyId: 1,
  includeInConsolidation: true,
  isActive: true,
  modifiedByName: 'Ion',
  lastChangedAt: '2026-11-12T10:24:00Z',
  rowVersion: 'V1',
  bankAccounts: [
    { id: 1, iban: 'RO01', bankName: 'Banca unu', currency: 'RON', isDefault: true, isActive: true, rowVersion: 'V1' },
    { id: 2, iban: 'RO02', bankName: 'Banca doi', currency: 'EUR', isDefault: true, isActive: true, rowVersion: 'V1' },
  ],
  addresses: [
    { ...address, id: 1, addressType: 1, name: 'Adresa unu', isDefault: false, isActive: true, rowVersion: 'V1' },
    { ...address, id: 2, addressType: 1, name: 'Adresa doi', isDefault: false, isActive: true, rowVersion: 'V1' },
  ],
  contacts: [
    { id: 1, name: 'Persoana unu', role: null, phone: null, email: 'a@b.ro', notes: null, isActive: true, rowVersion: 'V1', branchId: null, locationId: null },
    { id: 2, name: 'Persoana doi', role: null, phone: null, email: 'c@d.ro', notes: null, isActive: true, rowVersion: 'V1', branchId: null, locationId: null },
  ],
};
const node = { ...address, isActive: true, rowVersion: 'V1' };
const holder = {
  heldCompanyId: 5,
  holderCompanyId: null,
  externalHolderCountryCode: 'DE',
  externalHolderFiscalCode: null,
  capitalPercent: '40.00',
  rowVersion: 'V1',
};
const tree = {
  groups: [{ id: 1, code: 'G1', name: 'Grup unu', parentGroupId: null, parentCompanyId: null, isActive: true, rowVersion: 'V1' }],
  companies: [{ ...address, id: 5, groupId: null, code: 'EXD', name: 'Exemplu SRL', isActive: true, rowVersion: 'V1', vatPayer: true, fiscalCode: '1' }],
  branches: [
    {
      ...node,
      id: 7,
      companyId: 5,
      code: 'PL1',
      name: 'Punct unu',
      branchKind: 2,
      parentBranchId: null,
      fiscalCode: null,
      tradeRegisterNo: null,
      employeeCount: 0,
      isDesignatedSeat: false,
    },
  ],
  locations: [{ ...node, id: 9, companyId: 5, branchId: null, code: 'L1', name: 'Locatia unu', locationType: 2, isInUseStorage: false }],
  contacts: [{ ...company.contacts[0], branchId: 7 }],
  shareholdings: [
    { ...holder, id: 1, holderName: 'Asociat unu' },
    { ...holder, id: 2, holderName: 'Asociat doi' },
  ],
  fiscalStatuses: [],
};
const lookups = {
  countries: [{ code: 'DE', name: 'Germania' }],
  counties: [],
  precisionPolicies: [{ id: 1, code: 'STANDARD', name: 'Standard' }],
  documentTypes: [],
  addressTypes: [{ id: 1, name: 'Livrare', isActive: true }],
};
const manage = ['Core.Company.Manage'];

const showOrg = (
  at: string,
  permissions: readonly string[] = manage,
  more: Readonly<Record<string, unknown>> = {},
  answers: Readonly<Record<string, unknown>> = {},
) =>
  showScreen(<OrgPage />, {
    reads: { '/api/core/org/tree': tree, '/api/core/org/lookups': lookups, '/api/core/companies/{id}': company, ...more },
    writes: answers,
    permissions,
    path: '/firme',
    at: `/firme?${at}`,
  });
const showCompany = async (tab?: TextKey) => {
  const view = showOrg('nod=c-5');
  await screen.findByDisplayValue('Exemplu SRL');
  if (tab !== undefined) fireEvent.click(screen.getByRole('tab', { name: t(tab) }));
  return view;
};
const inForm = (label: TextKey) => within(screen.getByRole('form', { name: t(label) }));

describe('listele fișei firmei: cont, adresă, contact, asociat', () => {
  const lists = [
    {
      name: 'conturile',
      tab: 'org.tab.bank',
      form: 'bank.edit',
      add: 'bank.add',
      field: 'field.bank',
      rows: ['Banca unu', 'Banca doi'],
      path: 'bank-accounts',
    },
    {
      name: 'adresele',
      tab: 'org.tab.addresses',
      form: 'address.edit',
      add: 'address.add',
      field: 'field.addressName',
      rows: ['Adresa unu', 'Adresa doi'],
      path: 'addresses',
    },
    {
      name: 'contactele',
      tab: 'org.tab.contacts',
      form: 'contact.edit',
      add: 'contact.add',
      field: 'field.contactName',
      rows: ['Persoana unu', 'Persoana doi'],
      path: 'contacts',
    },
    {
      name: 'asociații',
      tab: 'org.tab.legal',
      form: 'shareholding.edit',
      add: 'shareholding.add',
      field: 'shareholding.externalName',
      rows: ['Asociat unu', 'Asociat doi'],
      path: 'shareholdings',
    },
  ] as const;

  it.each(lists)('$name: salvarea, alt rând, „Adaugă” și „Anulează”', async ({ tab, form, add, field, rows, path }) => {
    await showCompany(tab);
    const openRow = (index: 0 | 1) => {
      const name = path === 'shareholdings' ? t('common.edit') : `rând ${String(index + 1)}`;
      const button = screen.getAllByRole('button', { name })[path === 'shareholdings' ? index : 0];
      if (button === undefined) throw new Error(name);
      fireEvent.click(button);
    };
    const save = () => {
      fireEvent.click(inForm(form).getByRole('button', { name: t('common.save') }));
    };
    openRow(0);
    await waitFor(() => expect(shown(rows[0])).toBe(true));
    await expectClean();
    type(field, 'Scris');
    await expectDirty();

    // Același rând nu întreabă; alt rând și „Adaugă”, da.
    openRow(0);
    noQuestion();
    openRow(1);
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    press(t(add));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    openRow(1);
    await answerLeave(true);
    await waitFor(() => expect(shown(rows[1])).toBe(true));
    await expectClean();

    type(field, 'Scris');
    await expectSaveCycle(save);
    expect(writes.at(-1)?.call).toBe(`PUT /api/core/companies/{companyId}/${path}/{id}`);
    expect(lastBody()).toMatchObject({ id: 2, rowVersion: 'V1' });
    await waitFor(() => expect(screen.queryByRole('form', { name: t(form) })).toBeNull());

    press(t(add));
    type(path === 'shareholdings' ? 'shareholding.percent' : field, '12');
    await expectDirty();
    fireEvent.click(inForm(form).getByRole('button', { name: t('common.cancel') }));
    noQuestion();
    await expectClean();
    expect(screen.queryByRole('form', { name: t(form) })).toBeNull();
  });

  it('întrebarea privește numai formularul listei în care se alege; celelalte rămân, și la alt tab', async () => {
    await showCompany('org.tab.bank');
    press('rând 1');
    type('field.bank', 'Bancă scrisă');
    await expectDirty();
    fireEvent.click(screen.getByRole('tab', { name: t('org.tab.contacts') }));
    noQuestion();
    const contacts = within(screen.getByRole('tabpanel', { name: t('org.tab.contacts') }));
    fireEvent.click(contacts.getByRole('button', { name: 'rând 1' }));
    fireEvent.click(contacts.getByRole('button', { name: 'rând 2' }));
    noQuestion();
    expect(shown('Persoana doi')).toBe(true);
    expect(shown('Bancă scrisă')).toBe(true);
    fireEvent.click(screen.getByRole('tab', { name: t('org.tab.legal') }));
    const holders = within(screen.getByRole('tabpanel', { name: t('org.tab.legal') }));
    fireEvent.click(holders.getAllByRole('button', { name: t('common.edit') })[0] as HTMLElement);
    fireEvent.click(holders.getAllByRole('button', { name: t('common.edit') })[1] as HTMLElement);
    noQuestion();
    expect(shown('Asociat doi')).toBe(true);
    expect(shown('Bancă scrisă')).toBe(true);
    await expectDirty();
  });

  it('eroarea unui rând nu trece la alt rând, iar ecranul e blocat cât se salvează', async () => {
    const answer = held();
    showOrg('nod=c-5', manage);
    await screen.findByDisplayValue('Exemplu SRL');
    fireEvent.click(screen.getByRole('tab', { name: t('org.tab.bank') }));
    press('rând 1');
    type('field.bank', 'Scris');
    failWrites(true);
    const save = () => {
      fireEvent.click(inForm('bank.edit').getByRole('button', { name: t('common.save') }));
    };
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    press('rând 2');
    await answerLeave(true);
    await waitFor(() => expect(shown('Banca doi')).toBe(true));
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    failWrites(false);
    writes.length = 0;
    changeReads({ '/api/core/companies/{id}': () => answer.gate.then(() => company) });
    type('field.bank', 'Scris');
    save();
    await expectLockedUntil(answer.open);
  });

  it('ștergerea unui asociat închide numai formularul lui', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await showCompany('org.tab.legal');
    const button = (name: TextKey, index: number) => screen.getAllByRole('button', { name: t(name) })[index] as HTMLElement;
    fireEvent.click(button('common.edit', 0));
    type('shareholding.externalName', 'Scris');
    await expectDirty();
    fireEvent.click(button('common.delete', 1));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]).toMatchObject({ call: 'POST /api/core/companies/{companyId}/shareholdings/{id}/delete', body: { rowVersion: 'V1' } });
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(shown('Scris')).toBe(true);
    fireEvent.click(button('common.delete', 0));
    await expectClean();
    expect(shown('Scris')).toBe(false);
  });

  it('firma dezactivată de altcineva închide formularul asociatului', async () => {
    const { client } = await showCompany('org.tab.legal');
    press(t('shareholding.add'));
    type('shareholding.percent', '10');
    await expectDirty();
    changeReads({ '/api/core/companies/{id}': { ...company, isActive: false, rowVersion: 'V2' } });
    await rereadAll(client);
    await expectClean();
    expect(screen.queryByRole('form', { name: t('shareholding.edit') })).toBeNull();
  });
});

describe('fișele structurii', () => {
  const save = () => press(t('common.save'));
  const nodes = [
    { name: 'firma', at: 'nod=c-5', was: 'Exemplu SRL', field: 'field.legalName', path: '/api/core/companies/{id}' },
    { name: 'grupul', at: 'nod=g-1', was: 'Grup unu', field: 'field.name', path: '/api/core/groups/{id}' },
    { name: 'punctul de lucru', at: 'nod=b-7', was: 'Punct unu', field: 'field.name', path: '/api/core/companies/{companyId}/branches/{id}' },
    { name: 'locația', at: 'nod=l-9', was: 'Locatia unu', field: 'field.name', path: '/api/core/companies/{companyId}/locations/{id}' },
  ] as const;
  const reread = (name: string, rowVersion: string, failing = false) => {
    const patch = <T extends object>(rows: readonly T[]) => rows.map((row) => ({ ...row, name, rowVersion }));
    changeReads(
      failing
        ? { '/api/core/org/tree': failed, '/api/core/companies/{id}': failed }
        : {
            '/api/core/org/tree': { ...tree, groups: patch(tree.groups), branches: patch(tree.branches), locations: patch(tree.locations) },
            '/api/core/companies/{id}': { ...company, name, rowVersion },
          },
    );
  };

  it.each(nodes)('$name: salvarea, apoi recitirea eșuată și a doua salvare cu versiunea nouă', async ({ at, was, field, path }) => {
    const { client } = showOrg(at, manage, {}, { [path]: { id: Number(at.split('-')[1]), rowVersion: 'NOU' } });
    await screen.findByDisplayValue(was);
    await expectClean();
    type(field, 'Nume nou');
    reread('', '', true);
    await expectSaveCycle(save);
    expect(writes.at(-1)).toMatchObject({ call: `PUT ${path}`, body: { name: 'Nume nou', rowVersion: 'V1' } });

    type(field, 'Nume si mai nou');
    await expectDirty();
    // Serverul a curățat valoarea salvată: diferența nu e a altcuiva, iar ce s-a scris după salvare rămâne.
    reread('NUME NOU', 'NOU');
    await rereadAll(client);
    expect(shown('Nume si mai nou')).toBe(true);
    await expectDirty();
    reread('', '', true);
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Nume si mai nou', rowVersion: 'NOU' });
    expect(shown('Nume si mai nou')).toBe(true);
  });

  it.each(nodes)('$name: modificarea altcuiva e refuzată prin versiunea veche; „Anulează” o aduce', async ({ at, was, field, path }) => {
    const { client } = showOrg(at, manage, {}, { [path]: { id: Number(at.split('-')[1]), rowVersion: 'NOU' } });
    await screen.findByDisplayValue(was);
    type(field, 'Al meu');
    await expectDirty();
    reread('Al colegului', 'V2');
    await rereadAll(client);
    expect(shown('Al meu')).toBe(true);
    failWrites(true);
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(lastBody()).toMatchObject({ rowVersion: 'V1' });
    press(t('common.cancel'));
    noQuestion();
    await waitFor(() => expect(shown('Al colegului')).toBe(true));
    await expectClean();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
    failWrites(false);
    type(field, 'Al meu');
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ rowVersion: 'V2' });
  });

  it('alt nod întreabă și nu se marchează în arbore până nu se deschide', async () => {
    showOrg('nod=g-1');
    await screen.findByDisplayValue('Grup unu');
    type('field.name', 'Scris');
    await expectDirty();
    press('nod b-7');
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    expect(marked).toEqual([]);
    press('nod b-7');
    await answerLeave(true);
    await screen.findByDisplayValue('Punct unu');
    await expectClean();
  });

  it.each([
    ['grup', 'nou=group'],
    ['firmă', 'nou=company'],
    ['punct de lucru', 'nou=branch&parinte=c-5'],
    ['locație', 'nou=location&parinte=c-5'],
  ] as const)('%s nou: „Anulează” nu întreabă, iar altă înregistrare nouă pornește goală', async (_name, at) => {
    const { router } = showOrg(at);
    await waitFor(() => expect(screen.getAllByLabelText(t('field.code')).length).toBeGreaterThan(0));
    type('field.code', 'COD-SCRIS');
    await expectDirty();
    press(`+ ${t(at === 'nou=group' ? 'org.addCompany' : 'org.addGroup')}`);
    await answerLeave(false);
    expect(shown('COD-SCRIS')).toBe(true);
    press(t('common.cancel'));
    noQuestion();
    await waitFor(() => expect(router.state.location.search).not.toContain('nou='));
    await expectClean();
  });

  it.each([
    ['grup', 'nod=g-1', 'nod=g-2', 'Grup doi'],
    ['punct de lucru', 'nod=b-7', 'nod=b-8', 'Punct doi'],
    ['locație', 'nod=l-9', 'nod=l-10', 'Locatia doi'],
    ['grup nou', 'nou=group', 'nou=group&parinte=g-1', ''],
    ['firmă nouă', 'nou=company', 'nou=company&parinte=g-1', ''],
    ['locație nouă', 'nou=location&parinte=c-5', 'nou=location&parinte=b-7', ''],
    ['punct de lucru nou', 'nou=branch&parinte=c-5', 'nou=branch&parinte=c-6', ''],
  ])('%s: altă înregistrare de același fel nu primește ce s-a scris în cea dinainte', async (_name, at, next, name) => {
    const { router } = showOrg(at, manage, {
      '/api/core/org/tree': {
        ...tree,
        groups: [...tree.groups, ...tree.groups.map((g) => ({ ...g, id: 2, name: 'Grup doi' }))],
        companies: [...tree.companies, ...tree.companies.map((c) => ({ ...c, id: 6, name: 'A doua firmă' }))],
        branches: [...tree.branches, ...tree.branches.map((b) => ({ ...b, id: 8, name: 'Punct doi' }))],
        locations: [...tree.locations, ...tree.locations.map((l) => ({ ...l, id: 10, name: 'Locatia doi' }))],
      },
    });
    await waitFor(() => expect(screen.getAllByLabelText(t('field.code')).length).toBeGreaterThan(0));
    type('field.code', 'COD-SCRIS');
    await expectDirty();
    act(() => void router.navigate(`/firme?${next}`));
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.search).toBe(`?${next}`));
    await waitFor(() => expect(shown('COD-SCRIS')).toBe(false));
    expect(screen.getAllByDisplayValue(name).length).toBeGreaterThan(0);
    await expectClean();
  });

  it('grupul nou se salvează și se deschide după recitire', async () => {
    const { router } = showOrg('nou=group');
    await waitFor(() => expect(screen.getAllByLabelText(t('field.code')).length).toBeGreaterThan(0));
    type('field.code', 'G9');
    type('field.name', 'Grup nou');
    await expectSaveCycle(save);
    expect(writes.at(-1)).toMatchObject({ call: 'POST /api/core/groups', body: { id: null, rowVersion: null } });
    await waitFor(() => expect(router.state.location.search).toBe('?nod=g-900'));
    noQuestion();
  });

  it('data de la care se aplică e o modificare; „Anulează” o readuce la azi', async () => {
    await showCompany();
    type('company.effectiveFrom', '2099-01-01');
    await expectDirty();
    press(t('common.cancel'));
    await expectClean();
    expect(shown('2099-01-01')).toBe(false);
  });

  it('datele legale programate nu rămân în formular dacă recitirea eșuează, deci a doua salvare nu le aplică de azi', async () => {
    await showCompany();
    type('field.legalName', 'Denumire de la anul');
    type('field.phone', '0264123456');
    type('company.effectiveFrom', '2099-01-01');
    reread('', '', true);
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ name: 'Denumire de la anul', effectiveFrom: '2099-01-01' });
    expect(shown('Exemplu SRL')).toBe(true);
    expect(shown('0264123456')).toBe(true);
    type('field.email', 'a@b.ro');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(lastBody()).toMatchObject({ name: 'Exemplu SRL', phone: '0264123456', effectiveFrom: null, rowVersion: 'NOU' });
  });

  it('salvarea unui cont recitește firma fără să atingă datele ei generale', async () => {
    await showCompany();
    type('field.legalName', 'Scris');
    fireEvent.click(screen.getByRole('tab', { name: t('org.tab.bank') }));
    press('rând 1');
    type('field.bank', 'Altă bancă');
    changeReads({ '/api/core/companies/{id}': { ...company, name: 'Al colegului', rowVersion: 'V2' } });
    fireEvent.click(inForm('bank.edit').getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(screen.queryByRole('form', { name: t('bank.edit') })).toBeNull());
    expect(shown('Scris')).toBe(true);
    await expectDirty();
  });

  it('fără dreptul de administrare nu e nimic de păzit', async () => {
    showOrg('nod=g-1', []);
    await screen.findByDisplayValue('Grup unu');
    type('field.name', 'Scris');
    await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    expect(unsavedChanges.any()).toBe(false);
  });
});

describe('angajații', () => {
  const employee = (id: number, lastName: string) => ({
    id,
    companyId: 1,
    companyName: 'Firma',
    branchId: null,
    branchName: null,
    employeeNo: `M${String(id)}`,
    firstName: 'Ana',
    lastName,
    department: null,
    jobTitle: null,
    workEmail: null,
    phone: null,
    hireDate: null,
    leaveDate: null,
    userId: null,
    userName: null,
    isActive: true,
    modifiedByName: 'Ion',
    lastChangedAt: '2026-11-12T10:24:00Z',
    rowVersion: 'V1',
  });
  const people = [employee(1, 'Popescu'), employee(2, 'Ionescu')];
  const list = { items: people, total: 2, activeCount: 2 };
  const show = async (at = 'id=1') => {
    const view = showScreen(<EmployeesPage />, {
      reads: {
        '/api/core/employees/lookups': { companies: [{ id: 1, name: 'Firma' }], branches: [] },
        '/api/core/employees': list,
        '/api/core/employees/{id}': (init: { params: { path: { id: number } } }) => people.find((p) => p.id === init.params.path.id),
      },
      permissions: ['Core.Employee.Manage'],
      path: '/angajati',
      at: `/angajati?${at}`,
    });
    await screen.findByText('Popescu Ana');
    return view;
  };
  const last = `${t('user.field.lastName')} *`;
  const write = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
  const save = () => press(t('common.save'));

  it('fișa: alt angajat întreabă, tabul „Istoric” și lista filtrată fără succes nu pierd nimic', async () => {
    await show();
    await waitFor(() => expect(shown('Popescu')).toBe(true));
    write(last, 'Scris');
    await expectDirty();
    fireEvent.click(screen.getByRole('tab', { name: t('partner.tab.history') }));
    fireEvent.click(screen.getByRole('tab', { name: t('employee.tab.general') }));
    noQuestion();
    changeReads({ '/api/core/employees': failed });
    press(t('employee.filter.withoutUser'));
    expect(await screen.findByText(t('app.loadError'))).toBeInTheDocument();
    expect(shown('Scris')).toBe(true);
    changeReads({ '/api/core/employees': list });
    press(t('employee.filter.withoutUser'));
    fireEvent.click(await screen.findByText('Ionescu Ana'));
    await answerLeave(false);
    expect(shown('Scris')).toBe(true);
    fireEvent.click(screen.getByText('Ionescu Ana'));
    await answerLeave(true);
    await waitFor(() => expect(shown('Ionescu')).toBe(true));
    await expectClean();
  });

  it('salvare reușită, recitire eșuată, a doua salvare cu versiunea nouă', async () => {
    const { client } = await show();
    await waitFor(() => expect(shown('Popescu')).toBe(true));
    write(last, 'Prima');
    changeReads({ '/api/core/employees/{id}': failed });
    await expectSaveCycle(save);
    write(last, 'Între timp');
    await expectDirty();
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ lastName: 'Între timp', rowVersion: 'NOU' });
    write(last, 'A doua');
    changeReads({ '/api/core/employees/{id}': { ...employee(1, 'Prima'), rowVersion: 'NOU' } });
    await rereadAll(client);
    expect(shown('A doua')).toBe(true);
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ lastName: 'A doua', rowVersion: 'NOU' });
  });

  it('punctul de lucru dezactivat între timp rămâne al angajatului: fișa nu se deschide modificată, iar salvarea nu îl scoate', async () => {
    showScreen(<EmployeesPage />, {
      reads: {
        '/api/core/employees/lookups': { companies: [{ id: 1, name: 'Firma' }], branches: [{ id: 8, companyId: 1, name: 'Depozit' }] },
        '/api/core/employees': list,
        '/api/core/employees/{id}': { ...employee(1, 'Popescu'), branchId: 7, branchName: 'Magazin închis' },
      },
      permissions: ['Core.Employee.Manage'],
      path: '/angajati',
      at: '/angajati?id=1',
    });
    await waitFor(() => expect(shown('Popescu')).toBe(true));
    await expectClean();
    write(last, 'Scris');
    await expectDirty();
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ lastName: 'Scris', branchId: 7 });
  });

  it('angajatul mutat de un coleg la altă firmă arată firma și punctul de lucru noi și nu devine modificat', async () => {
    const { client } = showScreen(<EmployeesPage />, {
      reads: {
        '/api/core/employees/lookups': {
          companies: [
            { id: 1, name: 'Firma' },
            { id: 2, name: 'A doua' },
          ],
          branches: [
            { id: 5, companyId: 1, name: 'Depozit' },
            { id: 9, companyId: 2, name: 'Magazin' },
          ],
        },
        '/api/core/employees': list,
        '/api/core/employees/{id}': { ...employee(1, 'Popescu'), branchId: 5, branchName: 'Depozit' },
      },
      permissions: ['Core.Employee.Manage'],
      path: '/angajati',
      at: '/angajati?id=1',
    });
    await waitFor(() => expect(shown('Popescu')).toBe(true));
    changeReads({
      '/api/core/employees/{id}': { ...employee(1, 'Popescu'), companyId: 2, companyName: 'A doua', branchId: 9, branchName: 'Magazin', rowVersion: 'V2' },
    });
    await rereadAll(client);
    await expectClean();
    write(last, 'Scris');
    await expectDirty();
    save();
    await expectClean();
    expect(lastBody()).toMatchObject({ companyId: 2, branchId: 9, rowVersion: 'V2' });
    // Altă firmă aleasă aici golește punctul celei dinainte.
    write(`${t('employee.field.company')} *`, '1');
    await waitFor(() => expect(screen.getByLabelText(t('field.branch'))).toHaveValue(''));
  });

  it('angajatul nou: „Anulează” nu întreabă, salvarea deschide fișa lui', async () => {
    const { router } = await show('nou=1');
    write(last, 'Scris');
    await expectDirty();
    press(t('common.cancel'));
    noQuestion();
    await waitFor(() => expect(router.state.location.search).toBe(''));
    press(t('employee.new'));
    write(last, 'Nou');
    write(`${t('user.field.firstName')} *`, 'Dan');
    write(`${t('employee.field.employeeNo')} *`, 'M9');
    await expectSaveCycle(save);
    await waitFor(() => expect(router.state.location.search).toBe('?id=900'));
  });
});

describe('adresele fără localitate', () => {
  it('alegerea propunerii trimite o singură cerere, cu ecranul blocat', async () => {
    const answer = held();
    const unresolved = { kind: 1, id: 41, ownerId: 5, ownerCode: null, ownerName: 'Exemplu', label: null, address: 'Str. 1', countyCode: 'SV', city: 'Suceva' };
    showScreen(<AddressCityPage />, {
      reads: {
        '/api/core/me': { companyId: 1, permissions: manage, modules: [] },
        '/api/core/addresses/unresolved/organization': [{ ...unresolved, proposals: [{ sirutaCode: 146272, name: 'Suceava' }] }],
      },
      writes: { '/api/core/addresses/organization-city': () => answer.gate },
    });
    const choose = await screen.findByRole('button', { name: 'Suceava' });
    fireEvent.click(choose);
    fireEvent.click(choose);
    await expectLockedUntil(answer.open);
    expect(writes).toHaveLength(1);
  });
});

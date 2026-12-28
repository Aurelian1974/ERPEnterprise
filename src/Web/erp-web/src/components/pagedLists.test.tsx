import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { EmployeesPage } from '../employees/EmployeesPage';
import { AssetsPage } from '../fixedAssets/AssetsPage';
import { ItemsPage } from '../items/ItemsPage';
import { PartnersPage } from '../partners/PartnersPage';
import { CustomsDeclarationsPage } from '../purchasing/ImportPages';
import { InvoicesPage } from '../purchasing/InvoicePages';
import { OrdersPage } from '../purchasing/OrdersPage';
import { UsersPage } from '../users/UsersPage';

// Cele opt liste paginate pe server au aceleași reguli (R227): filtrul nou începe de la prima pagină, textul de listă goală vine numai din
// răspunsul filtrului ales, iar de pe o pagină rămasă fără rânduri se revine la cea care există.

const get = vi.fn();

vi.mock('../api/client', () => ({ api: { GET: (path: string, init: unknown) => get(path, init) as unknown } }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
const failed = { error: { title: 'Eroare internă' }, response: new Response(null, { status: 500 }) };
const PAGE = 50;

type Query = Readonly<Record<string, unknown>>;

interface PagedList {
  readonly name: string;
  readonly element: ReactElement;
  readonly path: string;
  /** Filtrul al doilea: cum se alege, cum se renunță la el și cum îl recunoaște serverul. */
  readonly choose: () => Promise<void>;
  readonly leave: () => Promise<void>;
  readonly isChosen: (query: Query) => boolean;
  readonly emptyTexts: readonly string[];
}

const click = (name: string) => () => userEvent.click(screen.getByRole('button', { name }));

const lists: readonly PagedList[] = [
  {
    name: 'Parteneri',
    element: <PartnersPage />,
    path: '/api/core/partners',
    choose: click('Clienți'),
    leave: click('Toți'),
    isChosen: (query) => query.Role === 1,
    emptyTexts: ['Niciun partener nu corespunde filtrelor.'],
  },
  {
    name: 'Articole',
    element: <ItemsPage />,
    path: '/api/core/items',
    choose: click('Stocabile'),
    leave: click('Toate'),
    isChosen: (query) => query.IsStockable === true,
    emptyTexts: ['Niciun articol nu corespunde filtrelor.'],
  },
  {
    name: 'Angajați',
    element: <EmployeesPage />,
    path: '/api/core/employees',
    choose: click('Fără cont de utilizator'),
    leave: click('Fără cont de utilizator'),
    isChosen: (query) => query.WithoutUser === true,
    emptyTexts: ['Niciun angajat nu corespunde filtrelor.'],
  },
  {
    name: 'Utilizatori',
    element: <UsersPage />,
    path: '/api/core/users',
    choose: click('Externi'),
    leave: click('Toți'),
    isChosen: (query) => query.Kind === 2,
    emptyTexts: ['Niciun utilizator nu corespunde filtrelor.'],
  },
  {
    name: 'Fișele mijloacelor fixe',
    element: <AssetsPage />,
    path: '/api/fixed-assets/assets',
    choose: click('Ieșite'),
    leave: click('Active'),
    isChosen: (query) => query.Scope === 2,
    emptyTexts: ['Nicio fișă nu corespunde filtrului.'],
  },
  {
    name: 'Facturi de furnizor',
    element: <InvoicesPage />,
    path: '/api/purchasing/invoices/register',
    choose: click('Validate'),
    leave: click('Toate'),
    isChosen: (query) => query.Status === 3,
    emptyTexts: ['Nu există facturi.', 'Nicio factură pentru filtrul ales.'],
  },
  {
    name: 'DVI-uri',
    element: <CustomsDeclarationsPage />,
    path: '/api/purchasing/customs-declarations/register',
    choose: () => userEvent.type(screen.getByRole('searchbox'), '26ro'),
    leave: () => userEvent.clear(screen.getByRole('searchbox')),
    isChosen: (query) => query.Search === '26ro',
    emptyTexts: ['Nu există DVI-uri.', 'Niciun DVI pentru căutarea făcută.'],
  },
  {
    name: 'Comenzi la furnizori',
    element: <OrdersPage />,
    path: '/api/purchasing/orders',
    choose: click('De aprobat'),
    leave: click('Toate'),
    isChosen: (query) => query.View === 1,
    emptyTexts: ['Nicio comandă în această vedere.'],
  },
];

const label = (id: number) => `Rând ${id}`;

/** Un rând cu toate câmpurile citite de cele opt ecrane. */
const row = (id: number) => ({
  id,
  code: `C${id}`,
  name: label(id),
  displayName: label(id),
  lastName: 'Rând',
  firstName: String(id),
  number: label(id),
  inventoryNumber: `MF${id}`,
  userName: `u${id}`,
  employeeNo: String(id),
  partnerType: 1,
  itemType: 1,
  docKind: 1,
  status: 3,
  isActive: true,
  isCustomer: true,
  ownerLevel: 1,
  blockedFor: 0,
  roles: [],
  companyName: 'ALFA',
  partnerName: 'COS 2000',
  assetGroupCode: '2.1',
  baseUomCode: 'BUC',
  countryCode: 'RO',
  documentDate: '2026-12-02',
  declarationDate: '2026-12-02',
  currencyCode: 'RON',
  totalAmount: '119.00',
  customsValueRon: '1000.00',
  dutyRon: '37.00',
  vatRon: '217.77',
  vatPercent: '21',
  vatPaymentMode: 1,
  docDate: '2026-12-02',
  netAmount: '100.00',
  nextExpectedDate: null,
  receivedPct: '0',
  invoicedPct: '0',
});

/** Câte înregistrări are serverul fără filtru și pentru filtrul al doilea; testele le schimbă între două citiri. */
let all = 0;
let chosen = 0;

/** Pagina a cărei citire eșuează. */
let failing: number | null = null;

/** Răspunsurile unei pagini, ținute în așteptare până le eliberează testul: așa se vede ce arată ecranul cât cererea e pe drum. */
let held: { readonly page: number; readonly until: Promise<void> } | null = null;

function holdPage(page: number): () => void {
  let release: () => void = () => undefined;
  held = {
    page,
    until: new Promise<void>((resolve) => {
      release = resolve;
    }),
  };
  return () => {
    held = null;
    release();
  };
}

const pageOf = (query: Query) => (query.Page as number | undefined) ?? (query.Skip as number) / PAGE + 1;

const answer = (list: PagedList, query: Query) => {
  const total = list.isChosen(query) ? chosen : all;
  const before = (pageOf(query) - 1) * PAGE;
  const rows = Array.from({ length: Math.max(0, Math.min(PAGE, total - before)) }, (_, i) => row(total - before - i));
  return {
    rows,
    items: rows,
    // Totalul e al filtrului, și pentru o pagină de dincolo de capăt.
    total,
    activeCount: total,
    counters: { activeCount: total, licensedUsers: null, employeeCount: 0, externalCount: 0, expiringCount: 0, withoutTwoFactorCount: 0 },
    withoutCommissioning: 0,
    belowThreshold: 0,
    warrantyExpiring: 0,
    valuesVisible: true,
    bookGross: '7777.00',
    bookDepreciation: '0.00',
    bookNet: '7777.00',
  };
};

/** Nomenclatoarele tuturor ecranelor, goale: listele nu depind de ele. */
const lookups = {
  groups: [],
  properties: [],
  options: [],
  users: [],
  companies: [],
  countries: [],
  counties: [],
  documentTypes: [],
  addressTypes: [],
  vatRates: [],
  units: [],
  uomSets: [],
  branches: [],
  roles: [],
  sponsors: [],
  locations: [],
  employees: [],
};

const user = { userId: 1, companyId: 1, companies: [], wholeCompany: true, nodes: [], permissions: [], modules: [] } as unknown as CurrentUser;

function renderList(list: PagedList) {
  get.mockImplementation((path: string, init: { params?: { query?: Query } } | undefined) => {
    switch (path) {
      case list.path: {
        const query = init?.params?.query ?? {};
        const page = pageOf(query);
        const send = () => (page === failing ? failed : ok(answer(list, query)));
        return held?.page === page ? held.until.then(send) : Promise.resolve(send());
      }
      case '/api/core/me':
        return Promise.resolve(ok(user));
      case '/api/core/owner-options/{entity}':
        return Promise.resolve(ok(null));
      case '/api/purchasing/orders/counters':
      case '/api/fixed-assets/groups':
        return Promise.resolve(ok([]));
      default:
        return Promise.resolve(ok(lookups));
    }
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: list.element }] }]);
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return client;
}

const requests = (list: PagedList) =>
  get.mock.calls.filter(([path]) => path === list.path).map(([, init]) => (init as { params: { query: Query } }).params.query);

const lastRequest = (list: PagedList) => {
  const query = requests(list).at(-1) ?? {};
  return { chosen: list.isChosen(query), page: pageOf(query) };
};

const nextPage = click('Pagina următoare');

function expectNoVerdict(list: PagedList) {
  for (const text of list.emptyTexts) expect(screen.queryByText(text)).toBeNull();
  expect(screen.queryByText('Se încarcă…')).toBeNull();
}

beforeEach(() => {
  all = 120;
  chosen = 70;
  held = null;
  failing = null;
  get.mockReset();
});

describe.each(lists)('$name: lista paginată pe server', (list) => {
  it('revenirea la filtrul dinainte începe de la prima pagină, nu de la cea rămasă de atunci', async () => {
    renderList(list);
    await screen.findByText('1–50 din 120');
    await nextPage();
    await screen.findByText('51–100 din 120');

    await list.choose();
    expect(await screen.findByText('1–50 din 70')).toBeInTheDocument();

    // Prima pagină a filtrului dinainte e încă în memorie: apare pe loc, iar serverul o reîmprospătează.
    const release = holdPage(1);
    await list.leave();
    expect(await screen.findByText('1–50 din 120')).toBeInTheDocument();
    expect(screen.getByText(label(120))).toBeInTheDocument();
    await waitFor(() => expect(lastRequest(list)).toEqual({ chosen: false, page: 1 }));
    release();
  });

  it('după un filtru fără rezultate nu spune nimic despre filtrul nou până nu răspunde serverul', async () => {
    all = 0;
    renderList(list);
    expect(await screen.findByText(list.emptyTexts[0] ?? '')).toBeInTheDocument();

    const release = holdPage(1);
    await list.choose();
    await waitFor(() => expect(lastRequest(list)).toEqual({ chosen: true, page: 1 }));
    expectNoVerdict(list);
    expect(screen.getByRole('table')).toHaveAttribute('aria-busy', 'true');
    // Nici totalurile filtrului dinainte nu trec drept ale celui nou.
    expect(screen.queryByText(/7\.777,00/)).toBeNull();

    release();
    expect(await screen.findByText('1–50 din 70')).toBeInTheDocument();
    expect(screen.getByText(label(70))).toBeInTheDocument();
  });

  it('spune că filtrul nu are rezultate după ce a răspuns serverul', async () => {
    chosen = 0;
    renderList(list);
    await screen.findByText('1–50 din 120');
    await list.choose();
    expect(await screen.findByText(list.emptyTexts.at(-1) ?? '')).toBeInTheDocument();
    expect(screen.queryByText(label(120))).toBeNull();
  });

  it('de pe o pagină rămasă fără rânduri revine la cea care există', async () => {
    all = 51;
    const client = renderList(list);
    await screen.findByText('1–50 din 51');
    await nextPage();
    expect(await screen.findByText('51–51 din 51')).toBeInTheDocument();

    // Ultima înregistrare iese din listă. Pagina întâi nu mai e în memorie (ca după o ședere lungă pe a doua), iar răspunsul ei întârzie.
    all = 50;
    client.removeQueries({ type: 'inactive' });
    const release = holdPage(1);
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(lastRequest(list)).toEqual({ chosen: false, page: 1 }));
    expectNoVerdict(list);
    release();
    expect(await screen.findByText(label(50))).toBeInTheDocument();
    expect(screen.getByText('1–50 din 50')).toBeInTheDocument();
  });

  it('o pagină golită, apoi reumplută, se redeschide fără răspunsul ei vechi: cu eroarea citirii, apoi cu rândurile dinainte până vine cel nou', async () => {
    all = 51;
    const client = renderList(list);
    await screen.findByText('1–50 din 51');
    await nextPage();
    await screen.findByText('51–51 din 51');
    all = 50;
    await act(() => client.invalidateQueries());
    await screen.findByText('1–50 din 50');
    all = 51;
    await act(() => client.invalidateQueries());
    await screen.findByText('1–50 din 51');

    // Răspunsul vechi, fără rânduri, ar trimite tăcut înapoi la prima pagină.
    failing = 2;
    await nextPage();
    const retry = await screen.findByRole('button', { name: 'Reîncearcă' });

    failing = null;
    const release = holdPage(2);
    await userEvent.click(retry);
    expect(await screen.findByText('51–51 din 51')).toBeInTheDocument();
    expect(screen.getByText(label(51))).toBeInTheDocument();
    release();
    expect(await screen.findByText(label(1))).toBeInTheDocument();
  });
});

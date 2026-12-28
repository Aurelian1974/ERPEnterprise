import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { customsQuery } from './importApi';
import { CustomsDeclarationsPage } from './ImportPages';
import { InvoicesPage } from './InvoicePages';
import { invoiceKeys, invoiceQuery } from './invoicesApi';
import { ReceiptStatus } from './receiptsApi';
import { PurchaseReceiptsPage } from './ReceiptsPage';

// Registrele din Achiziții citite de pe server (R141): paginile, filtrele și căutarea ajung în cerere, iar „Recepții de azi” arată ce a numărat serverul.

const get = vi.fn();

vi.mock('../api/client', () => ({ api: { GET: (path: string, init: unknown) => get(path, init) as unknown } }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

interface Query {
  Status?: number;
  BlockedOnly?: boolean;
  Search?: string;
  Skip: number;
  Take: number;
}

const invoice = (id: number) => ({
  id,
  docKind: 1,
  number: `FF ${String(id).padStart(4, '0')}`,
  supplierDocNo: `F-${id}`,
  partnerId: 1,
  partnerName: 'COS 2000',
  documentDate: '2026-12-02',
  accountingDate: '2026-12-02',
  status: 3,
  currencyCode: 'RON',
  netAmount: '100.00',
  totalAmount: '119.00',
  totalAmountRon: '119.00',
  matchStatus: 0,
  approvalStatus: 0,
  paymentBlockReason: id % 2 === 0 ? 2 : null,
  eInvoiceStatus: 5,
  transactionCode: 'FF-MAN',
  rowVersion: 'AA==',
});

const declaration = (id: number) => ({
  id,
  number: `DVI ${String(id).padStart(4, '0')}`,
  mrn: `26ROBU${String(id).padStart(12, '0')}`,
  declarationDate: '2026-12-01',
  partnerId: 1,
  partnerName: 'NINGBO TOOLS',
  vatPaymentMode: 1,
  customsValueRon: '1000.00',
  dutyRon: '37.00',
  vatRon: '217.77',
  status: 3,
});

const receipt = (id: number, status: number, over: object = {}) => ({
  id,
  number: status === ReceiptStatus.validated ? `NIR ${id}` : null,
  partnerId: 1,
  partnerName: 'COS 2000',
  warehouseId: 2,
  receiptDate: '2026-12-02',
  status,
  currencyCode: 'RON',
  netAmount: '100.00',
  netAmountRon: '100.00',
  vatAmountRon: '21.00',
  supplierDocNo: `AV ${id}`,
  invoicedPct: '0.0000',
  rowVersion: 'AA==',
  ...over,
});

/** Câte documente are serverul fără filtre; un test îl schimbă ca să iasă documente din registru între două citiri. */
let all = 120;

/** Serverul: întoarce pagina cerută și totalul numărat separat (și pentru o pagină de dincolo de capăt); căutarea și filtrele restrâng totalul. */
const serve = <T,>(make: (id: number) => T, query: Query) => {
  const total = query.Search !== undefined ? 3 : query.BlockedOnly === true ? 60 : query.Status !== undefined ? 70 : all;
  const rows = Array.from({ length: Math.max(0, Math.min(query.Take, total - query.Skip)) }, (_, i) => make(total - query.Skip - i));
  return { total, rows };
};

/** Comenzile așteptate până azi și contoarele lor, așa cum le dă serverul. */
let awaited: object = { total: 0, rows: [] };
let counters: readonly object[] = [];

let today: object = { working: [], workingTotal: 0, countingTotal: 0, validatedCount: 0, validatedTotals: [], recent: [] };

/** Răspunsul unei pagini ținut în așteptare până îl eliberează testul: așa se vede ce arată ecranul cât cererea e pe drum. */
let held: { skip: number; promise: Promise<void> } | null = null;

function hold(skip: number): () => void {
  let release: () => void = () => undefined;
  held = {
    skip,
    promise: new Promise<void>((resolve) => {
      release = resolve;
    }),
  };
  return release;
}

const paged = <T,>(make: (id: number) => T, query: Query) => {
  const answer = () => ok(serve(make, query));
  return held?.skip === query.Skip ? held.promise.then(answer) : Promise.resolve(answer());
};

const queries = (path: string) => get.mock.calls.filter(([p]) => p === path).map(([, init]) => (init as { params: { query: Query } }).params.query);

function renderAt(element: React.ReactElement) {
  const router = createMemoryRouter([{ path: '/', element }]);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return client;
}

beforeEach(() => {
  all = 120;
  held = null;
  awaited = { total: 0, rows: [] };
  counters = [];
  get.mockReset();
  get.mockImplementation((path: string, init: { params?: { query?: Query } } | undefined) => {
    const query = init?.params?.query;
    switch (path) {
      case '/api/purchasing/invoices/register':
        return paged(invoice, query ?? { Skip: 0, Take: 50 });
      case '/api/purchasing/customs-declarations/register':
        return paged(declaration, query ?? { Skip: 0, Take: 50 });
      case '/api/purchasing/orders':
        return Promise.resolve(ok(awaited));
      case '/api/purchasing/orders/counters':
        return Promise.resolve(ok(counters));
      case '/api/purchasing/receipts/today':
        return Promise.resolve(ok(today));
      case '/api/core/me':
        return Promise.resolve(ok({ companyId: 1, permissions: [], modules: ['Purchasing'] }));
      case '/api/inventory/warehouses':
        return Promise.resolve(ok({ warehouses: [{ id: 2, code: 'DEP-01' }] }));
      default:
        return Promise.resolve(ok([]));
    }
  });
});

describe('cererile registrelor', () => {
  it('pagina, filtrele și textul căutat ajung în cerere și în cheia interogării (UI-20)', () => {
    expect(invoiceQuery({ status: undefined, blockedOnly: false, search: '  ', page: 1 })).toEqual({ Skip: 0, Take: 50 });
    expect(invoiceQuery({ status: 3, blockedOnly: true, search: ' cos ', page: 3 })).toEqual({
      Status: 3,
      BlockedOnly: true,
      Search: 'cos',
      Skip: 100,
      Take: 50,
    });
    expect(customsQuery('', 1)).toEqual({ Skip: 0, Take: 50 });
    expect(customsQuery(' 26ro ', 2)).toEqual({ Search: '26ro', Skip: 50, Take: 50 });
    const key = invoiceKeys.list({ status: 3, blockedOnly: true, search: 'cos', page: 3 });
    expect(key).toEqual([...invoiceKeys.all, 'list', 3, true, 'cos', 3]);
    expect(invoiceKeys.list({ status: 3, blockedOnly: true, search: 'cos', page: 4 })).not.toEqual(key);
  });
});

describe('Facturi de furnizor (a5-05)', () => {
  const path = '/api/purchasing/invoices/register';

  it('arată o pagină de 50 cu totalul și cere pagina următoare fără să golească tabelul', async () => {
    renderAt(<InvoicesPage />);
    expect(await screen.findByText('1–50 din 120')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'FF 0120' })).toBeInTheDocument();
    expect(screen.getAllByRole('row')).toHaveLength(51);

    // Răspunsul paginii a doua e ținut în așteptare: cât e pe drum, rândurile paginii întâi rămân pe ecran (UI-12).
    const release = hold(50);
    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    await waitFor(() => expect(queries(path).at(-1)).toEqual({ Skip: 50, Take: 50 }));
    expect(screen.queryByText('Se încarcă…')).toBeNull();
    expect(screen.getByRole('link', { name: 'FF 0120' })).toBeInTheDocument();
    expect(screen.getAllByRole('row')).toHaveLength(51);
    expect(screen.queryByRole('link', { name: 'FF 0070' })).toBeNull();

    release();
    expect(await screen.findByRole('link', { name: 'FF 0070' })).toBeInTheDocument();
    expect(screen.getByText('51–100 din 120')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'FF 0120' })).toBeNull();

    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    expect(await screen.findByText('101–120 din 120')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Pagina următoare' })).toBeDisabled();
  });

  it('starea, „blocate la plată” și căutarea se trimit serverului și readuc prima pagină', async () => {
    renderAt(<InvoicesPage />);
    await screen.findByText('1–50 din 120');
    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    await screen.findByText('51–100 din 120');

    await userEvent.click(screen.getByRole('button', { name: 'Validate' }));
    expect(await screen.findByText('1–50 din 70')).toBeInTheDocument();
    expect(queries(path).at(-1)).toEqual({ Status: 3, Skip: 0, Take: 50 });

    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    await screen.findByText('51–70 din 70');
    await userEvent.click(screen.getByLabelText('Doar cele blocate la plată'));
    expect(await screen.findByText('1–50 din 60')).toBeInTheDocument();
    expect(queries(path).at(-1)).toEqual({ Status: 3, BlockedOnly: true, Skip: 0, Take: 50 });

    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    await screen.findByText('51–60 din 60');
    await userEvent.type(screen.getByRole('searchbox', { name: 'Număr, numărul furnizorului sau furnizor…' }), 'cos');
    expect(await screen.findByText('1–3 din 3')).toBeInTheDocument();
    // Căutarea e întârziată: literele tastate pe rând fac o singură cerere, cu textul întreg.
    expect(queries(path).filter((q) => q.Search !== undefined)).toEqual([{ Status: 3, BlockedOnly: true, Search: 'cos', Skip: 0, Take: 50 }]);
  });

  it('revine la ultima pagină care există când pagina cerută rămâne goală după reîncărcare', async () => {
    all = 51;
    const client = renderAt(<InvoicesPage />);
    await screen.findByText('1–50 din 51');
    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    expect(await screen.findByText('51–51 din 51')).toBeInTheDocument();

    // O factură iese din registru: pagina a doua rămâne fără rânduri, dar totalul spune că mai sunt 50.
    all = 50;
    // Răspunsul paginii întâi e ținut în așteptare: cât e pe drum, ecranul are rândurile (zero) ale paginii rămase goale,
    // dar nu spune că nu există facturi, fiindcă totalul nu e zero.
    // Pagina întâi nu mai e în memorie (ca după o ședere lungă pe pagina a doua), deci ecranul are numai datele paginii goale.
    client.removeQueries({ type: 'inactive' });
    const release = hold(0);
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(queries(path).at(-1)).toEqual({ Skip: 0, Take: 50 }));
    expect(screen.queryByText('Nu există facturi.')).toBeNull();
    expect(screen.queryByText('Se încarcă…')).toBeNull();

    release();
    expect(await screen.findByRole('link', { name: 'FF 0050' })).toBeInTheDocument();
    expect(screen.getByText('1–50 din 50')).toBeInTheDocument();
    expect(screen.queryByText('Nu există facturi.')).toBeNull();
    expect(queries(path).at(-1)).toEqual({ Skip: 0, Take: 50 });
  });

  it('spune că nu e nicio factură numai când totalul e zero', async () => {
    all = 0;
    renderAt(<InvoicesPage />);
    expect(await screen.findByText('Nu există facturi.')).toBeInTheDocument();
  });
});

describe('Registrul DVI (a6-01)', () => {
  const path = '/api/purchasing/customs-declarations/register';

  it('paginează pe server, iar căutarea readuce prima pagină', async () => {
    renderAt(<CustomsDeclarationsPage />);
    expect(await screen.findByText('1–50 din 120')).toBeInTheDocument();
    expect(screen.getByRole('table')).toHaveClass('simple');
    expect(screen.getByRole('link', { name: 'DVI 0120' })).toBeInTheDocument();

    // Răspunsul paginii a doua e ținut în așteptare: cât e pe drum, rândurile paginii întâi rămân pe ecran (UI-12).
    const release = hold(50);
    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    await waitFor(() => expect(queries(path).at(-1)).toEqual({ Skip: 50, Take: 50 }));
    expect(screen.queryByText('Se încarcă…')).toBeNull();
    expect(screen.getByRole('link', { name: 'DVI 0120' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'DVI 0070' })).toBeNull();

    release();
    expect(await screen.findByRole('link', { name: 'DVI 0070' })).toBeInTheDocument();
    expect(screen.getByText('51–100 din 120')).toBeInTheDocument();

    await userEvent.type(screen.getByRole('searchbox', { name: 'Număr, MRN sau furnizor…' }), '26ro');
    expect(await screen.findByText('1–3 din 3')).toBeInTheDocument();
    expect(queries(path).at(-1)).toEqual({ Search: '26ro', Skip: 0, Take: 50 });
  });

  it('revine la ultima pagină care există când pagina cerută rămâne goală după reîncărcare', async () => {
    all = 51;
    const client = renderAt(<CustomsDeclarationsPage />);
    await screen.findByText('1–50 din 51');
    await userEvent.click(screen.getByRole('button', { name: 'Pagina următoare' }));
    expect(await screen.findByText('51–51 din 51')).toBeInTheDocument();

    all = 50;
    // Ca la facturi: cât răspunsul paginii întâi e pe drum, ecranul nu spune că nu există DVI-uri.
    // Pagina întâi nu mai e în memorie (ca după o ședere lungă pe pagina a doua), deci ecranul are numai datele paginii goale.
    client.removeQueries({ type: 'inactive' });
    const release = hold(0);
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(queries(path).at(-1)).toEqual({ Skip: 0, Take: 50 }));
    expect(screen.queryByText('Nu există DVI-uri.')).toBeNull();
    expect(screen.queryByText('Se încarcă…')).toBeNull();

    release();
    expect(await screen.findByRole('link', { name: 'DVI 0050' })).toBeInTheDocument();
    expect(screen.getByText('1–50 din 50')).toBeInTheDocument();
    expect(screen.queryByText('Nu există DVI-uri.')).toBeNull();
  });

  it('spune că nu e niciun DVI numai când totalul e zero', async () => {
    all = 0;
    renderAt(<CustomsDeclarationsPage />);
    expect(await screen.findByText('Nu există DVI-uri.')).toBeInTheDocument();
  });
});

describe('Recepții de azi (a4-01)', () => {
  it('arată NIR-urile în lucru, indicatorii și ultimele NIR-uri așa cum le-a dat serverul', async () => {
    today = {
      working: [receipt(11, ReceiptStatus.counting), receipt(12, ReceiptStatus.draft)],
      workingTotal: 2,
      countingTotal: 1,
      validatedCount: 3,
      validatedTotals: [
        { currencyCode: 'EUR', receiptCount: 1, netAmount: '50.05' },
        { currencyCode: 'RON', receiptCount: 2, netAmount: '300.30' },
      ],
      recent: [receipt(21, ReceiptStatus.validated, { invoicedPct: '100.0000' }), receipt(20, ReceiptStatus.reversed, { number: 'NIR 20' })],
    };
    renderAt(<PurchaseReceiptsPage />);

    const working = (await screen.findAllByText('NIR în lucru'))[0]?.closest('button') ?? null;
    expect(working).not.toBeNull();
    await waitFor(() => expect(within(working as HTMLElement).getByText('2')).toBeInTheDocument());
    const validated = screen.getByText('NIR validate azi').closest('div') as HTMLElement;
    expect(within(validated).getByText('3')).toBeInTheDocument();
    expect(within(validated).getByText('50,05 EUR + 300,30 RON')).toBeInTheDocument();

    expect(screen.getByRole('row', { name: /AV 11.*În numărare/ })).toBeInTheDocument();
    const recent = screen.getByRole('region', { name: 'NIR validate recent' });
    expect(within(recent).getAllByRole('row')).toHaveLength(3);
    expect(within(recent).getByRole('link', { name: 'NIR 21' })).toBeInTheDocument();
    expect(within(recent).getByRole('row', { name: /NIR 20/ })).toHaveTextContent('Stornat');
    expect(screen.queryByText(/se arată cele mai noi/)).toBeNull();
    expect(get.mock.calls.some(([p]) => p === '/api/purchasing/receipts')).toBe(false);
  });

  it('spune câte NIR-uri în lucru sunt când serverul aduce numai o parte', async () => {
    // Numerele vin de la server pe toate NIR-urile în lucru, nu pe rândul adus, și se scriu românește (UI-06).
    today = { working: [receipt(11, ReceiptStatus.draft)], workingTotal: 1500, countingTotal: 1200, validatedCount: 0, validatedTotals: [], recent: [] };
    renderAt(<PurchaseReceiptsPage />);
    expect(await screen.findByText('Sunt 1.500 NIR-uri în lucru; se arată cele mai noi 1.')).toBeInTheDocument();
    const working = screen.getAllByText('NIR în lucru')[0]?.closest('button') as HTMLElement;
    expect(within(working).getByText('1.500')).toBeInTheDocument();
    expect(within(working).getByText('1.200 în numărare')).toBeInTheDocument();
    expect(within(screen.getByText('NIR validate azi').closest('div') as HTMLElement).getByText('niciunul')).toBeInTheDocument();
  });

  it('comenzile așteptate se numără pe server; când sunt mai multe decât rândurile aduse, ecranul o spune (R258)', async () => {
    awaited = { total: 1300, rows: [{ id: 5, number: 'CF 0005', partnerName: 'COS 2000', status: 3, nextExpectedDate: '2026-01-05' }] };
    counters = [
      { view: 8, currencyCode: 'EUR', count: 300, amount: '20.00' },
      { view: 8, currencyCode: 'RON', count: 1000, amount: '10.00' },
      { view: 5, currencyCode: 'RON', count: 1200, amount: '10.00' },
    ];
    renderAt(<PurchaseReceiptsPage />);
    expect(await screen.findByText(/Sunt 1\.300 comenzi așteptate până azi; se arată cele mai întârziate 1\./)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Toate, în Comenzi' })).toHaveAttribute('href', '/achizitii/comenzi');
    const expected = screen.getByText('Așteptate azi și întârziate').closest('button') as HTMLElement;
    expect(within(expected).getByText('1.300')).toBeInTheDocument();
    expect(within(expected).getByText('1.200 întârziate')).toBeInTheDocument();
    expect(expected).toHaveClass('bad');
    expect(queries('/api/purchasing/orders')).toEqual([{ View: 8, Take: 100 }]);
  });

  it('scrie românește și numărul NIR-urilor validate azi', async () => {
    today = {
      working: [],
      workingTotal: 0,
      countingTotal: 0,
      validatedCount: 1234,
      validatedTotals: [{ currencyCode: 'RON', receiptCount: 1234, netAmount: '300.30' }],
      recent: [],
    };
    renderAt(<PurchaseReceiptsPage />);
    const validated = (await screen.findByText('NIR validate azi')).closest('div') as HTMLElement;
    await waitFor(() => expect(within(validated).getByText('1.234')).toBeInTheDocument());
  });
});

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LandedCostPage, ReceiptCostsPanel } from './ImportPages';

// Lista Syncfusion nu se randează în jsdom: o casetă de căutare și un <select> care cheamă aceleași proprietăți (căutarea pe server și alegerea).
vi.mock('@syncfusion/ej2-react-dropdowns', async () => {
  const { useState } = await import('react');
  interface Item {
    value: string;
    text: string;
  }
  return {
    MultiSelectComponent: () => null,
    CheckBoxSelection: {},
    Inject: () => null,
    DropDownListComponent: (props: {
      id: string;
      dataSource: Item[];
      value: string | null;
      filtering?: (args: { text: string; updateData: (items: Item[]) => void; preventDefaultAction?: boolean }) => void;
      select: (args: { itemData: Item }) => void;
      htmlAttributes: { 'aria-label': string };
    }) => {
      const [found, setFound] = useState<Item[] | undefined>();
      const items = found ?? props.dataSource;
      return (
        <>
          {props.filtering !== undefined && (
            <input
              aria-label={`caută ${props.htmlAttributes['aria-label']}`}
              onChange={(e) => props.filtering?.({ text: e.target.value, updateData: setFound })}
            />
          )}
          <select
            aria-label={props.htmlAttributes['aria-label']}
            value={props.value ?? ''}
            onChange={(e) => {
              const item = items.find((x) => x.value === e.target.value);
              if (item !== undefined) props.select({ itemData: item });
            }}
          >
            <option value="" />
            {items
              .filter((x) => x.value !== '')
              .map((x) => (
                <option key={x.value} value={x.value}>
                  {x.text}
                </option>
              ))}
          </select>
        </>
      );
    },
  };
});

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: (path: string, init: unknown) => post(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const invoiceRow = { id: 41, number: 'FF 0041', supplierDocNo: 'TR-9', partnerName: 'TRANS CARGO', documentDate: '2026-12-02' };
const line = (id: number, lineNumber: number, lineKind: number, variantName: string) => ({ id, lineNumber, lineKind, variantName, netAmountRon: '1200.00' });
const receipt = (id: number, number: string, partnerName: string) => ({
  id,
  number,
  partnerName,
  receiptDate: '2026-12-01',
  supplierDocNo: `AV ${id}`,
  netAmountRon: '5000.00',
});
const page = <T,>(rows: T[], total = rows.length) => ({ total, rows });

const data: Record<string, unknown> = {
  '/api/core/me': { companyId: 1, permissions: ['Purch.Receipt.Edit'], modules: ['Purchasing'] },
  '/api/purchasing/cost-sources/invoices': page([invoiceRow, { ...invoiceRow, id: 42, number: 'FF 0042' }]),
  '/api/purchasing/invoices/{id}': {
    lines: [line(501, 1, 1, 'Marfă paletizată'), line(502, 2, 3, 'Transport extern'), line(503, 3, 3, 'Manipulare'), line(504, 4, 2, 'Consultanță')],
  },
  '/api/purchasing/cost-sources/customs-declarations': page([
    { id: 3, number: 'DVI 0003', mrn: '26ROBU1', partnerName: 'COS 2000', declarationDate: '2026-12-01' },
  ]),
  '/api/purchasing/receipts/{id}/costs': [],
};

function renderAt(element: React.ReactElement) {
  const router = createMemoryRouter([{ path: '/', element }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

const receipts = [receipt(7, 'NIR 0007', 'COS 2000'), receipt(8, 'NIR 0008', 'DELTA IMPEX')];
interface Query {
  Search?: string;
  Skip: number;
  Take: number;
}
/** Serverul: caută după furnizor și întoarce pagina cerută. */
const searchReceipts = (all: typeof receipts, { Search, Skip, Take }: Query) => {
  const found = all.filter((r) => Search === undefined || r.partnerName.toLowerCase().startsWith(Search));
  return page(found.slice(Skip, Skip + Take), found.length);
};
let offered = receipts;
const lastQuery = (path: string) => (get.mock.calls.filter(([p]) => p === path).at(-1)?.[1] as { params: { query: Query } } | undefined)?.params.query;

describe('costurile de import: alegerea din liste', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    offered = receipts;
    get.mockImplementation((path: string, init: { params?: { query?: Query } } | undefined) =>
      Promise.resolve(
        ok(
          path === '/api/purchasing/cost-sources/receipts' && init?.params?.query !== undefined
            ? searchReceipts(offered, init.params.query)
            : (data[path] ?? []),
        ),
      ),
    );
    post.mockResolvedValue(ok({ basis: 1, amountRon: '1200.00', targets: [] }));
  });

  it('a6-03: fără alegeri arată ce lipsește pe fiecare câmp și nu trimite nimic', async () => {
    renderAt(<LandedCostPage />);
    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    expect(await screen.findByText('Alege factura de cost.')).toBeInTheDocument();
    expect(screen.getByText('Alege cel puțin un NIR.')).toBeInTheDocument();

    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    await waitFor(() => expect(screen.queryByText('Alege factura de cost.')).toBeNull());
    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    expect(await screen.findByText('Alege cel puțin o linie de cost.')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();
  });

  it('a6-03: repartizează liniile bifate pe NIR-ul căutat pe server, iar cel bifat rămâne la vedere la altă căutare', async () => {
    renderAt(<LandedCostPage />);
    await userEvent.type(screen.getByLabelText('caută Factura de cost'), 'tr9');
    await waitFor(() => expect(lastQuery('/api/purchasing/cost-sources/invoices')).toEqual({ Search: 'tr9', Skip: 0, Take: 50 }));
    await userEvent.selectOptions(
      screen.getByLabelText('Factura de cost'),
      await screen.findByRole('option', { name: /FF 0041 · TRANS CARGO · 02\.12\.2026/ }),
    );
    // Numai liniile de cost de achiziție (felul 3): marfa și serviciile nu se repartizează.
    const lines = within(await screen.findByRole('table', { name: 'Liniile de cost' }));
    expect(lines.queryByText(/Marfă paletizată/)).toBeNull();
    expect(lines.queryByText(/Consultanță/)).toBeNull();
    await userEvent.click(lines.getByLabelText(/2\. Transport extern/));

    // Liniile sunt ale facturii alese: la altă factură se aleg din nou.
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), '42');
    await waitFor(() => expect(screen.getByLabelText(/2\. Transport extern/)).not.toBeChecked());
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), '41');
    await userEvent.click(await screen.findByLabelText(/2\. Transport extern/));

    const search = screen.getByRole('searchbox', { name: 'NIR-urile' });
    await userEvent.type(search, 'delta{Enter}');
    await waitFor(() => expect(screen.queryByLabelText('NIR 0007')).toBeNull());
    expect(lastQuery('/api/purchasing/cost-sources/receipts')).toEqual({ Search: 'delta', Skip: 0, Take: 50 });
    await userEvent.click(screen.getByLabelText('NIR 0008'));
    await userEvent.clear(search);
    await userEvent.type(search, 'cos');
    expect(await screen.findByLabelText('NIR 0007')).not.toBeChecked();
    expect(screen.getByLabelText('NIR 0008')).toBeChecked();

    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/landed-costs', {
      body: { invoiceId: 41, invoiceLineIds: [502], receiptIds: [8], component: 4, basis: null, manualAmounts: null, allocationDate: null },
    });
    // După repartizare formularul pornește de la capăt.
    await waitFor(() => expect(screen.queryByRole('table', { name: 'Liniile de cost' })).toBeNull());
    expect(screen.getByLabelText('NIR 0007')).not.toBeChecked();
  });

  it('a6-03: NIR-urile vin pe pagini; „arată mai multe” aduce pagina următoare', async () => {
    offered = Array.from({ length: 60 }, (_, i) => receipt(i + 1, `NIR ${String(i + 1).padStart(4, '0')}`, 'COS 2000'));
    renderAt(<LandedCostPage />);
    expect(await screen.findByText(/Sunt afișate 50 din 60 NIR-uri/)).toBeInTheDocument();
    expect(screen.queryByLabelText('NIR 0051')).toBeNull();
    await userEvent.click(screen.getByRole('button', { name: 'arată mai multe' }));
    expect(await screen.findByLabelText('NIR 0060')).toBeInTheDocument();
    expect(lastQuery('/api/purchasing/cost-sources/receipts')).toEqual({ Skip: 50, Take: 50 });
    expect(screen.queryByRole('button', { name: 'arată mai multe' })).toBeNull();
  });

  it('a6-03: lipsa dreptului pe facturi se vede, nu lasă doar o listă goală', async () => {
    const answer = get.getMockImplementation();
    get.mockImplementation((path: string, init: unknown) =>
      path === '/api/purchasing/cost-sources/invoices'
        ? Promise.resolve({ error: { detail: 'Nu ai dreptul Purch.Invoice.View.' }, response: new Response(null, { status: 403 }) })
        : (answer?.(path, init) as unknown),
    );
    renderAt(<LandedCostPage />);
    expect(await screen.findByText('Nu ai dreptul Purch.Invoice.View.')).toBeInTheDocument();
  });

  it('a6-02: cere DVI-ul sau o linie, apoi aplică pe NIR DVI-ul ales și liniile de cost cu componenta lor', async () => {
    renderAt(<ReceiptCostsPanel receiptId={7} draft />);
    const apply = await screen.findByRole('button', { name: 'Aplică costurile de import' });
    await userEvent.click(apply);
    expect(await screen.findByText('Alege DVI-ul sau cel puțin o linie de cost.')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();

    await userEvent.selectOptions(screen.getByLabelText('DVI'), await screen.findByRole('option', { name: /DVI 0003/ }));
    await waitFor(() => expect(screen.queryByText('Alege DVI-ul sau cel puțin o linie de cost.')).toBeNull());
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    await userEvent.click(await screen.findByLabelText(/2\. Transport extern/));
    await userEvent.selectOptions(screen.getByLabelText('Componenta liniei 2'), 'Transport extern');
    await userEvent.click(screen.getByLabelText(/3\. Manipulare/));
    expect(screen.getByText('Linii de cost alese: 2')).toBeInTheDocument();

    await userEvent.click(apply);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/receipts/{id}/import-costs', {
      params: { path: { id: 7 } },
      body: {
        receiptId: 7,
        declarationId: 3,
        costLines: [
          { invoiceLineId: 502, component: 4, basis: null },
          { invoiceLineId: 503, component: 9, basis: null },
        ],
      },
    });
  });
});

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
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
interface Consumer {
  consumerKind: number | null;
  consumerId: number | null;
  consumerNumber: string | null;
  consumerDate: string | null;
}
const free: Consumer = { consumerKind: null, consumerId: null, consumerNumber: null, consumerDate: null };
/** O linie de cost de achiziție, cum o întoarce serverul: liberă sau cu documentul care a consumat-o (1 NIR, 2 CA). */
const line = (id: number, lineNumber: number, variantName: string, consumer: Partial<Consumer> = {}) => ({
  id,
  lineNumber,
  variantName,
  netAmountRon: '1200.00',
  ...free,
  ...consumer,
});
const LINES = '/api/purchasing/cost-sources/invoices/{id}/lines';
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
  // Serverul întoarce numai liniile de cost de achiziție (felul 3) ale facturii.
  [LINES]: [line(502, 2, 'Transport extern'), line(503, 3, 'Manipulare')],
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
/** Liniile de cost ale unei facturi anume; celelalte facturi le au pe cele comune. */
let linesOf: Record<number, ReturnType<typeof line>[]> = {};
const lastQuery = (path: string) => (get.mock.calls.filter(([p]) => p === path).at(-1)?.[1] as { params: { query: Query } } | undefined)?.params.query;

describe('costurile de import: alegerea din liste', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    offered = receipts;
    linesOf = {};
    get.mockImplementation((path: string, init: { params?: { query?: Query; path?: { id: number } } } | undefined) =>
      Promise.resolve(
        ok(
          path === '/api/purchasing/cost-sources/receipts' && init?.params?.query !== undefined
            ? searchReceipts(offered, init.params.query)
            : path === LINES
              ? (linesOf[init?.params?.path?.id ?? 0] ?? data[path])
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
    // Cât se așteaptă liniile facturii alese, bifele stau dezactivate.
    await waitFor(() => expect(screen.getByLabelText(/2\. Transport extern/)).toBeEnabled());
    await userEvent.click(screen.getByLabelText(/2\. Transport extern/));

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

  it('a6-03: căutarea tastată care eșuează spune cauza lângă câmp, cu primele rezultate neatinse; reușita următoare o șterge (R241)', async () => {
    const answer = get.getMockImplementation();
    get.mockImplementation((path: string, init: { params?: { query?: { Search?: string } } } | undefined) =>
      path === '/api/purchasing/cost-sources/invoices' && init?.params?.query?.Search === 'x'
        ? Promise.resolve({ error: { detail: 'Căutarea a durat prea mult.' }, response: new Response(null, { status: 503 }) })
        : (answer?.(path, init) as unknown),
    );
    renderAt(<LandedCostPage />);
    await screen.findByRole('option', { name: /FF 0041/ });
    const search = screen.getByLabelText('caută Factura de cost');
    fireEvent.change(search, { target: { value: 'x' } });
    expect(await screen.findByText('Căutarea a durat prea mult.')).toBeInTheDocument();
    fireEvent.change(search, { target: { value: 'FF' } });
    await waitFor(() => expect(screen.queryByText('Căutarea a durat prea mult.')).toBeNull());
    expect(await screen.findByRole('option', { name: /FF 0041/ })).toBeInTheDocument();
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

  it('a6-03: linia deja repartizată apare marcată cu documentul ei, cu bifa dezactivată, și nu ajunge în cerere', async () => {
    linesOf[41] = [
      line(502, 2, 'Transport extern'),
      line(503, 3, 'Manipulare', { consumerKind: 1, consumerId: 7, consumerNumber: 'NIR 0007', consumerDate: '2026-12-01' }),
      line(504, 4, 'Comision vamal', { consumerKind: 2, consumerId: 15, consumerDate: '2026-12-23' }),
      line(505, 5, 'Asigurare', { consumerKind: 1, consumerId: 9, consumerDate: '2026-12-20' }),
      line(506, 6, 'Depozitare', { consumerKind: 1 }),
      line(507, 7, 'Taxe portuare', { consumerKind: 2 }),
    ];
    renderAt(<LandedCostPage />);
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    const lines = within(await screen.findByRole('table', { name: 'Liniile de cost' }));
    await waitFor(() => expect(lines.getByLabelText(/2\. Transport extern/)).toBeEnabled());
    expect(get).toHaveBeenCalledWith(LINES, expect.objectContaining({ params: { path: { id: 41 } } }));

    // Fiecare fel de document: NIR-ul cu număr, repartizarea CA după dată, NIR-ul în ciornă, NIR-ul din altă gestiune și CA-ul cu NIR-uri din altă gestiune
    // (ultimele două vin fără identificator și fără dată: documentul nu se numește).
    const marks: [RegExp, string][] = [
      [/3\. Manipulare/, 'repartizată pe NIR-ul NIR 0007'],
      [/4\. Comision vamal/, 'repartizată pe CA din 23.12.2026'],
      [/5\. Asigurare/, 'repartizată pe un NIR în ciornă'],
      [/6\. Depozitare/, 'repartizată pe un NIR din altă gestiune'],
      [/7\. Taxe portuare/, 'repartizată pe un CA cu NIR-uri din altă gestiune'],
    ];
    for (const [label, mark] of marks) {
      const box = lines.getByLabelText(label);
      expect(box).toBeDisabled();
      // Motivul stă scris lângă căsuță și e legat de ea.
      expect(lines.getByText(mark)).toBeVisible();
      expect(box).toHaveAccessibleDescription(mark);
      await userEvent.click(box);
      expect(box).not.toBeChecked();
    }
    expect(lines.getByLabelText(/2\. Transport extern/)).not.toHaveAccessibleDescription();
    // Valoarea liniei, în format românesc.
    expect(lines.getAllByText('1.200,00')).toHaveLength(6);

    await userEvent.click(lines.getByLabelText(/2\. Transport extern/));
    await userEvent.click(await screen.findByLabelText('NIR 0008'));
    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/landed-costs', {
      body: { invoiceId: 41, invoiceLineIds: [502], receiptIds: [8], component: 4, basis: null, manualAmounts: null, allocationDate: null },
    });
  });

  it('a6-02: linia folosită de NIR-ul deschis rămâne de ales și e marcată; cea de pe alt NIR e dezactivată', async () => {
    linesOf[41] = [
      line(502, 2, 'Transport extern', { consumerKind: 1, consumerId: 7, consumerDate: '2026-12-01' }),
      line(503, 3, 'Manipulare', { consumerKind: 1, consumerId: 8, consumerNumber: 'NIR 0008', consumerDate: '2026-12-01' }),
    ];
    renderAt(<ReceiptCostsPanel receiptId={7} draft />);
    await userEvent.selectOptions(await screen.findByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    const lines = within(await screen.findByRole('table', { name: 'Liniile de cost' }));
    const own = lines.getByLabelText(/2\. Transport extern/);
    await waitFor(() => expect(own).toBeEnabled());
    expect(own).toHaveAccessibleDescription('folosită de acest NIR');
    expect(lines.getByText('folosită de acest NIR')).toBeVisible();
    expect(lines.getByLabelText(/3\. Manipulare/)).toBeDisabled();
    expect(lines.getByLabelText(/3\. Manipulare/)).toHaveAccessibleDescription('repartizată pe NIR-ul NIR 0008');

    await userEvent.click(own);
    await userEvent.click(lines.getByLabelText(/3\. Manipulare/));
    expect(screen.getByText('Linii de cost alese: 1')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Aplică costurile de import' }));
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/receipts/{id}/import-costs', {
      params: { path: { id: 7 } },
      body: { receiptId: 7, declarationId: null, costLines: [{ invoiceLineId: 502, component: 9, basis: null }] },
    });
  });

  it('a6-02: o linie bifată și repartizată între timp pe alt document iese din alegere', async () => {
    linesOf[42] = [line(601, 1, 'Asigurare')];
    renderAt(<ReceiptCostsPanel receiptId={7} draft />);
    await userEvent.selectOptions(await screen.findByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    const transport = await screen.findByLabelText(/2\. Transport extern/);
    await waitFor(() => expect(transport).toBeEnabled());
    await userEvent.click(transport);
    expect(screen.getByText('Linii de cost alese: 1')).toBeInTheDocument();

    // Altcineva repartizează linia într-un CA; factura aleasă din nou își citește liniile de pe server.
    linesOf[41] = [line(502, 2, 'Transport extern', { consumerKind: 2, consumerId: 15, consumerDate: '2026-12-23' }), line(503, 3, 'Manipulare')];
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), '42');
    expect(await screen.findByLabelText(/1\. Asigurare/)).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), '41');
    expect(await screen.findByText('repartizată pe CA din 23.12.2026')).toBeVisible();
    await waitFor(() => expect(screen.queryByText(/Linii de cost alese/)).toBeNull());
    expect(screen.getByLabelText(/2\. Transport extern/)).not.toBeChecked();
    expect(screen.getByLabelText(/2\. Transport extern/)).toBeDisabled();

    // Nici la trimitere nu ajunge în cerere: fără altă alegere, formularul cere o linie și nu trimite nimic.
    await userEvent.click(screen.getByRole('button', { name: 'Aplică costurile de import' }));
    expect(await screen.findByText('Alege DVI-ul sau cel puțin o linie de cost.')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();
  });

  it('a6-03: după o salvare refuzată liniile facturii se recitesc: linia repartizată între timp apare marcată și nu se mai trimite', async () => {
    renderAt(<LandedCostPage />);
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    const transport = await screen.findByLabelText(/2\. Transport extern/);
    await waitFor(() => expect(transport).toBeEnabled());
    await userEvent.click(transport);
    await userEvent.click(await screen.findByLabelText('NIR 0008'));

    // Altcineva repartizează linia între citirea listei și salvare: serverul refuză (53655).
    linesOf[41] = [line(502, 2, 'Transport extern', { consumerKind: 2, consumerId: 15, consumerDate: '2026-12-23' }), line(503, 3, 'Manipulare')];
    post.mockResolvedValue({ error: { detail: 'O linie de cost aleasă este deja repartizată.' }, response: new Response(null, { status: 409 }) });
    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    expect(await screen.findByText('O linie de cost aleasă este deja repartizată.')).toBeInTheDocument();
    expect(post).toHaveBeenCalledTimes(1);

    // Fără altă alegere a facturii, linia apare marcată, nebifată și dezactivată.
    expect(await screen.findByText('repartizată pe CA din 23.12.2026')).toBeVisible();
    expect(screen.getByLabelText(/2\. Transport extern/)).toBeDisabled();
    expect(screen.getByLabelText(/2\. Transport extern/)).not.toBeChecked();

    // O nouă apăsare nu o mai trimite: formularul cere o linie liberă.
    await userEvent.click(screen.getByRole('button', { name: 'Repartizează' }));
    expect(await screen.findByText('Alege cel puțin o linie de cost.')).toBeInTheDocument();
    expect(post).toHaveBeenCalledTimes(1);
  });
});

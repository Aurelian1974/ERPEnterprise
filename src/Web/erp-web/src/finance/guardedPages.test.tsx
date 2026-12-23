import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactElement } from 'react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { BankReconcilePage } from './BankReconcilePage';
import { CompensationsPage } from './CompensationsPage';
import { MonthInput, TaxCalendarPage } from './DeclarationsPages';
import { MonthClosePage } from './MonthClosePage';
import { PaymentOrdersPage } from './PaymentOrdersPage';
import { ModelDetail } from './PostingModelsPage';

// Acțiunile care înlocuiesc fișa sau îi refac panoul întreabă înainte să piardă modificările nesalvate (UI-18, R202): selectoarele
// de cont, luna, pasul și acțiunile lunii, potrivirea și validarea liniei deschise. „Rămân” lasă selectorul pe valoarea veche.
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));
vi.mock('./InvoicePicker', () => ({ InvoicePicker: () => null, InvoiceSelect: () => null, invoiceChoices: () => [], invoiceText: () => '' }));
vi.mock('../components/SearchSelectField', () => ({ SearchSelectField: () => null }));

const data = new Map<string, unknown>();
const ok = <T,>(value: T) => ({ data: value, response: new Response(null, { status: 200 }) });
const write = vi.fn((path: string) => Promise.resolve(ok({ path })));
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string) => Promise.resolve(ok(data.get(path) ?? [])),
    POST: (path: string) => write(path),
    PUT: (path: string) => write(path),
  },
}));

function show(ui: ReactElement, permissions: string[]) {
  const user = { permissions, modules: [], companies: [] };
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: ui }] }]);
  return render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const answer = (discard: boolean) =>
  act(async () => {
    unsavedChanges.answer(discard);
    await Promise.resolve();
  });
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const asking = () => unsavedChanges.isAsking();
const accounts = [
  { id: 1, code: 'BT-RON', name: 'Banca Transilvania', kind: 1 },
  { id: 2, code: 'BRD-RON', name: 'BRD', kind: 1 },
];

describe('acțiunile care înlocuiesc fișa întreabă înainte să piardă modificările nesalvate (UI-18)', () => {
  beforeEach(() => {
    data.clear();
    write.mockClear();
    data.set('/api/finance/bank-accounts', accounts);
  });
  afterEach(() => unsavedChanges.clear());

  it('Ordine de plată: alt cont întreabă; „Rămân” păstrează contul și suma tastată, „Renunț” schimbă contul', async () => {
    show(<PaymentOrdersPage />, ['Fin.PaymentOrder.Create']);
    const account = await screen.findByRole<HTMLSelectElement>('combobox', { name: 'Cont' });
    await waitFor(() => expect(account.value).toBe('1'));
    fireEvent.click(screen.getByRole('button', { name: '+ OP nou' }));
    type(await screen.findByLabelText('Sumă'), '100');
    expect(unsavedChanges.any()).toBe(true);

    type(account, '2');
    expect(asking()).toBe(true);
    await answer(false);
    expect(account.value).toBe('1');
    expect(screen.getByLabelText('Sumă')).toHaveValue('100');

    type(account, '2');
    await answer(true);
    expect(account.value).toBe('2');
    expect(screen.queryByLabelText('Sumă')).toBeNull();
  });

  it('Reconciliere: alt cont, „Rulează potrivirea” și validarea liniei deschise întreabă; „Rămân” nu trimite nimic', async () => {
    // Starea liniei: 1 neexplicată, 3 explicată (numai ea se poate bifa pentru validare).
    const line = {
      id: 5,
      amount: '-100.00',
      currencyCode: 'RON',
      bookingDate: '2026-12-01',
      bankReference: 'R1',
      remittanceInfo: 'comision',
      matchStatus: 3,
      rowVersion: 'AA',
      suggestions: [],
      parts: [{ operationTypeId: 1, amount: '-100.00', note: null }],
    };
    data.set('/api/finance/bank-reconciliation/{accountId}', {
      treasuryAccountId: 1,
      operationTypes: [{ id: 1, code: 'COMISION', name: 'Comision', direction: 2, requiresPartner: false }],
      accounts: [],
      lines: [line],
      unconfirmedOrders: [],
      openLineCount: 1,
    });
    data.set('/api/finance/bank-statement-lines/{id}', line);
    show(<BankReconcilePage />, ['Fin.BankStatement.Reconcile', 'Fin.BankStatement.Validate']);
    type(await screen.findByLabelText('Explicație'), 'comision lunar');
    expect(unsavedChanges.any()).toBe(true);

    fireEvent.click(screen.getByRole('checkbox', { name: 'Selectează linia' }));
    fireEvent.keyDown(window, { key: 'F9' });
    await waitFor(() => expect(asking()).toBe(true));
    await answer(false);

    fireEvent.click(screen.getByRole('button', { name: /Rulează potrivirea/ }));
    await waitFor(() => expect(asking()).toBe(true));
    await answer(false);
    expect(write).not.toHaveBeenCalled();
    expect(screen.getByLabelText('Explicație')).toHaveValue('comision lunar');

    const account = screen.getByRole<HTMLSelectElement>('combobox', { name: /Cont/ });
    type(account, '2');
    expect(asking()).toBe(true);
    await answer(false);
    expect(account.value).toBe('1');
    expect(screen.getByLabelText('Explicație')).toHaveValue('comision lunar');

    type(account, '2');
    await answer(true);
    await waitFor(() => expect(account.value).toBe('2'));
    expect(asking()).toBe(false);
  });

  it('Reconciliere: „OP nou” din linia deschisă întreabă înaintea ferestrei de factură', async () => {
    // Linia neexplicată (starea 1), plată către un partener: are butonul „OP nou”.
    const line = {
      id: 5,
      amount: '-100.00',
      currencyCode: 'RON',
      bookingDate: '2026-12-01',
      bankReference: 'R1',
      remittanceInfo: 'factura 12',
      partnerId: 3,
      partnerName: 'Furnizor SRL',
      matchStatus: 1,
      rowVersion: 'AA',
      suggestions: [],
      parts: [{ operationTypeId: 1, amount: '-100.00', note: null }],
    };
    data.set('/api/finance/bank-reconciliation/{accountId}', {
      treasuryAccountId: 1,
      operationTypes: [{ id: 1, code: 'PLATA-FURNIZOR', name: 'Plată furnizor', direction: 2, requiresPartner: false }],
      accounts: [],
      lines: [line],
      unconfirmedOrders: [],
      openLineCount: 1,
    });
    data.set('/api/finance/bank-statement-lines/{id}', line);
    const prompt = vi.spyOn(window, 'prompt').mockReturnValue(null);
    show(<BankReconcilePage />, ['Fin.BankStatement.Reconcile']);
    type(await screen.findByLabelText('Explicație'), 'plată parțială');
    fireEvent.click(screen.getByRole('button', { name: 'OP nou' }));
    await waitFor(() => expect(asking()).toBe(true));
    await answer(false);
    expect(prompt).not.toHaveBeenCalled();
    expect(screen.getByLabelText('Explicație')).toHaveValue('plată parțială');
    prompt.mockRestore();
  });

  it('Compensări: „Creează PV” din propunere întreabă cât ciorna deschisă are sume nesalvate', async () => {
    // Starea PV-ului: 1 ciornă. Rolul liniei: 1 client, 2 furnizor.
    const compensationLine = (lineNumber: number, role: number, documentNo: string) => ({
      lineNumber,
      role,
      openItemId: lineNumber,
      documentNo,
      partnerName: 'Alfa SRL',
      amount: '100.00',
      openAmount: '100.00',
      isVatOnCollection: false,
    });
    const draft = { id: 8, number: null, status: 1, kind: 1, documentDate: '2026-12-01', currencyCode: 'RON', totalAmount: '100.00', rowVersion: 'AA' };
    data.set('/api/finance/compensations', [{ ...draft, partners: 'Alfa SRL', hasSignedScan: false }]);
    data.set('/api/finance/compensations/proposals', [{ partnerId: 4, partnerName: 'Beta SRL', currencyCode: 'RON', amount: '50.00' }]);
    data.set('/api/finance/compensations/{id}', {
      ...draft,
      createdAt: '2026-12-01T10:00:00Z',
      createdByName: 'Ana',
      lines: [compensationLine(1, 1, 'FV 1'), compensationLine(2, 2, 'FF 2')],
    });
    show(<CompensationsPage />, ['Fin.Compensation.Create']);
    await screen.findByText('FV 1');
    const [amount] = screen.getAllByRole('textbox');
    if (amount === undefined) throw new Error('Ciorna nu are sume editabile.');
    type(amount, '80,00');
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Creează PV' }));
    expect(asking()).toBe(true);
    await answer(false);
    expect(write).not.toHaveBeenCalled();
    expect(screen.getByDisplayValue('80,00')).toBeInTheDocument();
  });

  it('Calendar declarații: altă declarație întreabă cât numărul de înregistrare e tastat; cea deschisă nu întreabă', async () => {
    // Starea declarației: 3 generată (așteaptă înregistrarea depunerii).
    const item = (formCode: string, returnId: number) => ({
      formCode,
      formName: formCode,
      periodFrom: '2026-11-01',
      periodTo: '2026-11-30',
      dueDate: '2026-12-25',
      status: 3,
      needsReview: false,
      amountDue: '0.00',
      returnId,
    });
    data.set('/api/finance/tax-calendar', [item('D300', 11), item('D390', 12)]);
    data.set('/api/finance/tax-returns/{id}', {
      id: 11,
      formCode: 'D300',
      formName: 'Decont de TVA',
      periodFrom: '2026-11-01',
      periodTo: '2026-11-30',
      kind: 1,
      status: 3,
      amountDue: '0.00',
      amountRefundable: '0.00',
      rowVersion: 'AA',
      files: [],
      lines: [],
    });
    show(<TaxCalendarPage />, ['Fin.Tax.Submit']);
    type(await screen.findByLabelText('Număr de înregistrare din recipisă'), 'INTERNT-1');
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.click(screen.getByText('D300', { selector: 'span.strong' }));
    expect(asking()).toBe(false);
    fireEvent.click(screen.getByText('D390', { selector: 'span.strong' }));
    expect(asking()).toBe(true);
    await answer(false);
    expect(screen.getByLabelText('Număr de înregistrare din recipisă')).toHaveValue('INTERNT-1');
  });

  it('Modele de contare: altă variantă întreabă cât liniile sunt în editare; varianta deschisă nu întreabă', async () => {
    const variant = (id: number, name: string, isActive: boolean) => ({
      id,
      name,
      priority: id * 10,
      entryCount: 0,
      isActive,
      validFrom: '2026-01-01',
      validTo: null,
      rowVersion: 'AA',
      lines: [],
    });
    data.set('/api/finance/posting-models/{id}', {
      id: 1,
      name: 'Încasare',
      eventType: 'Incasare',
      journalCode: 'BC',
      journalName: 'Bancă',
      isSystem: false,
      accountKeys: [],
      documentTypes: [],
      variants: [variant(1, 'Standard', true), variant(2, 'Intracomunitar', false)],
    });
    show(<ModelDetail id={1} canManage />, []);
    fireEvent.click(await screen.findByRole('button', { name: 'Modifică varianta' }));
    fireEvent.click(screen.getByRole('button', { name: 'Adaugă linie' }));
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: /10 · Standard/ }));
    expect(asking()).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: /20 · Intracomunitar/ }));
    expect(asking()).toBe(true);
    await answer(false);
    expect(unsavedChanges.any()).toBe(true);
    expect(screen.getByRole('button', { name: 'Adaugă linie' })).toBeInTheDocument();
  });

  it('Închiderea lunii: rularea listei, alt pas și altă lună întreabă cât nota pasului e tastată', async () => {
    // Starea lunii: 1 deschisă. Pasul: severitate 2 (avertisment), rezultat 2 (neîndeplinit).
    const period = (id: number, startDate: string) => ({ id, startDate, endDate: startDate, status: 1, rowVersion: 'AA' });
    const step = (stepCode: string, name: string) => ({ stepCode, name, summary: 'de verificat', outcome: 2, severity: 2, allowOverride: false, issues: [] });
    data.set('/api/finance/periods', [{ year: 2026, periods: [period(1, '2026-11-01'), period(2, '2026-12-01')] }]);
    data.set('/api/finance/periods/{id}/close-run', {
      id: 7,
      startedAt: '2026-12-01T10:00:00',
      startedByName: 'Ana',
      canClose: false,
      steps: [step('S1', 'Inventar'), step('S2', 'Casa')],
    });
    data.set('/api/finance/close-checklist', {
      steps: [
        { code: 'S1', isSystem: false },
        { code: 'S2', isSystem: false },
      ],
    });
    show(<MonthClosePage />, ['Fin.Period.SoftClose']);
    const note = await screen.findByLabelText('Nota confirmării (opțional)');
    type(note, 'numărat');
    expect(unsavedChanges.any()).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: 'Rulează lista' }));
    expect(asking()).toBe(true);
    await answer(false);
    expect(write).not.toHaveBeenCalled();

    // Pasul deja deschis nu întreabă; alt pas întreabă.
    fireEvent.click(screen.getByText('Inventar', { selector: 'span' }));
    expect(asking()).toBe(false);
    fireEvent.click(screen.getByText('Casa', { selector: 'span' }));
    expect(asking()).toBe(true);
    await answer(false);
    expect(screen.getByLabelText('Nota confirmării (opțional)')).toHaveValue('numărat');

    const month = screen.getByRole<HTMLSelectElement>('combobox', { name: 'Luna' });
    type(month, '2');
    expect(asking()).toBe(true);
    await answer(false);
    expect(month.value).toBe('1');

    fireEvent.click(screen.getByText('Casa', { selector: 'span' }));
    await answer(true);
    expect(screen.getByLabelText('Nota confirmării (opțional)')).toHaveValue('');
    expect(unsavedChanges.any()).toBe(false);
  });

  it('Declarații: altă lună întreabă numai cu modificări nesalvate; „Rămân” păstrează luna', async () => {
    const changed = vi.fn();
    render(<MonthInput value="2026-11" onChange={changed} />);
    const month = screen.getByLabelText<HTMLInputElement>('Luna');
    type(month, '2026-10');
    expect(changed).toHaveBeenLastCalledWith('2026-10');

    unsavedChanges.set('panou', true);
    type(month, '2026-09');
    expect(asking()).toBe(true);
    await answer(false);
    expect(changed).toHaveBeenCalledTimes(1);
    expect(month.value).toBe('2026-11');

    type(month, '2026-09');
    await answer(true);
    expect(changed).toHaveBeenLastCalledWith('2026-09');
  });
});

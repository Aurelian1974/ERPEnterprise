import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ComponentProps, ReactElement } from 'react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { ConfirmationDetail } from './BalanceConfirmationsPage';
import { LineEditor } from './BankReconcilePage';
import { PaperDetail, RegisterForm } from './CommercialPapersPage';
import { CompensationDetail } from './CompensationsPage';
import { ReturnPanel } from './DeclarationsPages';
import { RuleForm } from './MatchingRulesPage';
import { StepDetail } from './MonthClosePage';
import { OrderForm } from './PaymentOrdersPage';
import { NewModel, NewVariant, VariantConditions, VariantLines } from './PostingModelsPage';
import { ReportEditor } from './ReportsPages';

// Formularele ecranelor din Finanțe: completarea lor e o modificare nesalvată, iar salvarea reușită le lasă curate (UI-18, R202).
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));
// Verificarea liniilor de model are testele ei; aici conteaza numai garda, deci liniile de pornire trec drept valide.
vi.mock('./postingModelModel', async (original) => ({ ...(await original<typeof import('./postingModelModel')>()), linesProblem: () => undefined }));
vi.mock('./InvoicePicker', () => ({
  InvoicePicker: () => null,
  InvoiceSelect: () => null,
  invoiceChoices: () => [],
  invoiceText: () => '',
}));
// Căutarea de partener (Syncfusion) e înlocuită cu un câmp simplu, legat de același formular.
vi.mock('../components/SearchSelectField', async () => {
  const { useController } = await import('react-hook-form');
  return {
    SearchSelectField: ({ control, name, label }: { control: never; name: never; label: string }) => {
      const { field } = useController({ control, name });
      return <input aria-label={label} onChange={(e) => field.onChange(e.target.value === '' ? null : Number(e.target.value))} />;
    },
  };
});

const data = new Map<string, unknown>();
const ok = <T,>(value: T) => ({ data: value, response: new Response(null, { status: 200 }) });
const write = vi.fn((path: string) => Promise.resolve(ok(path.includes('posting') ? 9 : { id: 9 })));
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string) => Promise.resolve(ok(data.get(path) ?? [])),
    POST: (path: string) => write(path),
    PUT: (path: string) => write(path),
  },
}));

const user = { permissions: ['Fin.Compensation.Create', 'Fin.Tax.Submit'], companies: [] };

function show(ui: ReactElement) {
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: ui }] }]);
  return render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const nothing = () => undefined;
const done = () => Promise.resolve();
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const firstTextbox = () => {
  const [box] = screen.getAllByRole('textbox');
  if (box === undefined) {
    throw new Error('Formularul nu are niciun câmp de text.');
  }
  return box;
};
const dirty = () => unsavedChanges.any();

describe('formularele din Finanțe se înregistrează la garda modificărilor nesalvate (UI-18)', () => {
  beforeEach(() => {
    data.clear();
    write.mockClear();
  });
  afterEach(() => unsavedChanges.clear());

  it('regula de potrivire: o modificare o face nesalvată, salvarea o lasă curată, iar altă modificare se vede din nou', async () => {
    type Props = ComponentProps<typeof RuleForm>;
    const rule = { id: 4, priority: 10, name: 'Chirie', operationTypeId: 1, isActive: true, autoValidate: false, rowVersion: 'AA' } as unknown as Props['rule'];
    const lookups = { operationTypes: [{ id: 1, name: 'Plată', code: 'PLATA', requiresPartner: false }], accounts: [] } as unknown as Props['lookups'];
    const saved = vi.fn();
    show(<RuleForm rule={rule} lookups={lookups} canManage onSaved={saved} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'Chirie sediu');
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(saved).toHaveBeenCalledWith(9));
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'Chirie depozit');
    expect(dirty()).toBe(true);
  });

  it('regula de potrivire: ce se tastează cât durează salvarea rămâne pe ecran și păzit', async () => {
    type Props = ComponentProps<typeof RuleForm>;
    const rule = { id: 4, priority: 10, name: 'Chirie', operationTypeId: 1, isActive: true, autoValidate: false, rowVersion: 'AA' } as unknown as Props['rule'];
    const lookups = { operationTypes: [{ id: 1, name: 'Plată', code: 'PLATA', requiresPartner: false }], accounts: [] } as unknown as Props['lookups'];
    const pending = { finish: nothing as () => void };
    write.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          pending.finish = () => resolve(ok({ id: 9 }));
        }),
    );
    const saved = vi.fn();
    show(<RuleForm rule={rule} lookups={lookups} canManage onSaved={saved} />);
    type(firstTextbox(), 'Chirie sediu');
    fireEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(write).toHaveBeenCalled());
    type(firstTextbox(), 'Chirie sediu nou');
    pending.finish();
    await waitFor(() => expect(saved).toHaveBeenCalledWith(9));
    expect(firstTextbox()).toHaveValue('Chirie sediu nou');
    expect(dirty()).toBe(true);
  });

  it('răspunsul la confirmarea de sold: nota tastată e nesalvată până la salvare', async () => {
    type Props = ComponentProps<typeof ConfirmationDetail>;
    const confirmation = {
      id: 3,
      number: 'CS 3',
      partnerName: 'Alfa SRL',
      role: 1,
      status: 2,
      asOfDate: '2026-11-30',
      ourBalance: '100.00',
      partnerBalance: null,
      difference: null,
      responseDate: '2026-12-02',
      responseNote: null,
      isResolved: false,
      rowVersion: 'AA',
    } as unknown as Props['confirmation'];
    const saved = vi.fn();
    show(<ConfirmationDetail confirmation={confirmation} canManage onSaved={saved} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'confirmat telefonic');
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: /Salvează/ }));
    await waitFor(() => expect(write).toHaveBeenCalled());
    await waitFor(() => expect(dirty()).toBe(false));
    // Fișa salvată devine alegere explicită: rămâne deschisă și dacă răspunsul o scoate din lista filtrată.
    expect(saved).toHaveBeenCalledWith(3);

    // Ce se tastează cât durează salvarea rămâne pe ecran și păzit.
    const pending = { finish: nothing as () => void };
    write.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          pending.finish = () => resolve(ok({ id: 9 }));
        }),
    );
    type(firstTextbox(), 'confirmat în scris');
    fireEvent.click(screen.getByRole('button', { name: /Salvează/ }));
    await waitFor(() => expect(write).toHaveBeenCalledTimes(2));
    type(firstTextbox(), 'confirmat în scris, cu ștampilă');
    pending.finish();
    await waitFor(() => expect(saved).toHaveBeenCalledTimes(2));
    expect(firstTextbox()).toHaveValue('confirmat în scris, cu ștampilă');
    expect(dirty()).toBe(true);
  });

  it('răspunsul la confirmarea de sold: fișierul ales cât durează salvarea rămâne ales și păzit; cel trimis se golește', async () => {
    type Props = ComponentProps<typeof ConfirmationDetail>;
    const confirmation = { id: 3, number: 'CS 3', partnerName: 'Alfa SRL', role: 1, status: 2, asOfDate: '2026-11-30', ourBalance: '100.00', rowVersion: 'AA' };
    const view = show(<ConfirmationDetail confirmation={confirmation as unknown as Props['confirmation']} canManage onSaved={nothing} />);
    const picker = () => {
      const input = view.container.querySelector<HTMLInputElement>('input[type="file"]');
      if (input === null) throw new Error('Fișa nu are câmp de fișier.');
      return input;
    };
    const pdf = (name: string) => new File(['%PDF'], name, { type: 'application/pdf' });
    const pending = { finish: nothing as () => void };
    write.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          pending.finish = () => resolve(ok({ id: 9 }));
        }),
    );
    fireEvent.change(picker(), { target: { files: [pdf('raspuns.pdf')] } });
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: /Salvează/ }));
    await waitFor(() => expect(write).toHaveBeenCalledTimes(1));
    const sent = picker();
    fireEvent.change(sent, { target: { files: [pdf('raspuns-corect.pdf')] } });
    pending.finish();
    await screen.findByText('Răspunsul a fost înregistrat.');
    // Fișierul nou n-a fost trimis: câmpul lui nu se remontează, iar garda îl păzește.
    expect(picker()).toBe(sent);
    expect(dirty()).toBe(true);

    // A doua salvare trimite fișierul rămas: câmpul se golește (se remontează) și formularul e curat.
    fireEvent.click(screen.getByRole('button', { name: /Salvează/ }));
    await waitFor(() => expect(dirty()).toBe(false));
    expect(picker()).not.toBe(sent);
  });

  it('explicația liniei de extras: nota unei părți e nesalvată până la salvare', async () => {
    type Props = ComponentProps<typeof LineEditor>;
    const line = {
      id: 5,
      amount: '-100.00',
      currencyCode: 'RON',
      bookingDate: '2026-12-01',
      bankReference: 'R1',
      matchStatus: 1,
      rowVersion: 'AA',
      suggestions: [],
      parts: [{ operationTypeId: 1, amount: '-100.00', note: null }],
    } as unknown as Props['line'];
    const screenData = { operationTypes: [{ id: 1, code: 'COMISION', name: 'Comision', direction: 2, requiresPartner: false }], accounts: [], lines: [] };
    const saved = vi.fn();
    show(<LineEditor line={line} data={screenData as unknown as Props['data']} canReconcile onChanged={done} onSaved={saved} />);
    expect(dirty()).toBe(false);
    type(screen.getByLabelText('Explicație'), 'comision lunar');
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Salvează explicația' }));
    await waitFor(() => expect(saved).toHaveBeenCalledWith(5));
    expect(dirty()).toBe(false);
  });

  it('modelul nou, condițiile variantei, varianta nouă și liniile variantei: nesalvate până la salvare', async () => {
    type Model = ComponentProps<typeof VariantConditions>['model'];
    type Variant = ComponentProps<typeof VariantConditions>['variant'];
    const variant = {
      id: 2,
      name: 'Standard',
      priority: 10,
      entryCount: 0,
      isActive: true,
      validFrom: '2026-01-01',
      rowVersion: 'AA',
      lines: [],
    } as unknown as Variant;
    const model = { id: 1, name: 'Încasare', eventType: 'Incasare', accountKeys: [], documentTypes: [], variants: [variant] } as unknown as Model;

    data.set('/api/finance/journals', [{ id: 1, code: 'BC', name: 'Bancă', companyId: null, isActive: true }]);
    const done1 = vi.fn();
    const created = show(<NewModel templateId={undefined} onCancel={nothing} onCreated={done1} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'PlataInregistrata');
    expect(dirty()).toBe(true);
    type(screen.getByLabelText('Numele modelului'), 'Plată înregistrată');
    await screen.findByRole('option', { name: /BC/ });
    fireEvent.click(screen.getByRole('button', { name: 'Creează modelul' }));
    await waitFor(() => expect(done1).toHaveBeenCalledWith(9));
    expect(dirty()).toBe(false);
    created.unmount();

    const done2 = vi.fn();
    const conditions = show(<VariantConditions model={model} variant={variant} onCancel={nothing} onSaved={done2} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'Standard 2027');
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(done2).toHaveBeenCalled());
    expect(dirty()).toBe(false);
    conditions.unmount();

    const done3 = vi.fn();
    const added = show(<NewVariant model={model} from={variant} onCancel={nothing} onCreated={done3} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'Intracomunitar');
    expect(dirty()).toBe(true);
    type(screen.getByLabelText('Prioritate (1–999)'), '20');
    fireEvent.click(screen.getByRole('button', { name: 'Creează varianta' }));
    await waitFor(() => expect(done3).toHaveBeenCalled());
    expect(dirty()).toBe(false);
    added.unmount();

    const done4 = vi.fn();
    show(<VariantLines model={model} variant={variant} canManage onVersion={done4} />);
    expect(dirty()).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: 'Modifică varianta' }));
    expect(dirty()).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: 'Adaugă linie' }));
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(done4).toHaveBeenCalled());
    expect(dirty()).toBe(false);
  });

  it('editorul raportului propriu: nesalvat până la salvare', async () => {
    const saved = vi.fn();
    show(
      <ReportEditor
        act={async (action) => {
          await action();
        }}
        onSaved={saved}
      />,
    );
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'R-01');
    expect(dirty()).toBe(true);
    type(screen.getByLabelText('Denumire'), 'Raport de test');
    fireEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(saved).toHaveBeenCalled());
    expect(dirty()).toBe(false);
  });

  it('nota pasului de închidere contează cât câmpul ei e pe ecran', () => {
    type Props = ComponentProps<typeof StepDetail>;
    const step = {
      stepCode: 'S1',
      name: 'Verificare',
      summary: 'de verificat',
      outcome: 2,
      severity: 2,
      allowOverride: false,
      issues: [],
    } as unknown as Props['step'];
    const props = { runId: 1, link: undefined, canOverride: false, onOverride: done, canConfirm: true, onConfirm: done };
    const view = show(<StepDetail {...props} step={step} />);
    expect(dirty()).toBe(false);
    type(firstTextbox(), 'verificat cu banca');
    expect(dirty()).toBe(true);
    view.unmount();
    expect(dirty()).toBe(false);

    // Pasul blocant care se poate depăși: motivul tastat contează la fel.
    const blocking = { ...step, severity: 1, allowOverride: true } as Props['step'];
    show(<StepDetail {...props} canConfirm={false} canOverride step={blocking} />);
    expect(dirty()).toBe(false);
    type(screen.getByLabelText('Motivul trecerii peste pas'), 'aprobat de director');
    expect(dirty()).toBe(true);
  });

  it('pasul de închidere cu notă și motiv: acțiunea unuia întreabă înainte să piardă textul celuilalt', async () => {
    type Props = ComponentProps<typeof StepDetail>;
    // Pas blocant (severitate 1, rezultat 2) care se poate și confirma manual, și depăși: are ambele câmpuri.
    const step = {
      stepCode: 'S1',
      name: 'Verificare',
      summary: 'de verificat',
      outcome: 2,
      severity: 1,
      allowOverride: true,
      issues: [],
    } as unknown as Props['step'];
    const confirmed = vi.fn(done);
    const overridden = vi.fn(done);
    show(<StepDetail runId={1} link={undefined} step={step} canOverride onOverride={overridden} canConfirm onConfirm={confirmed} />);
    type(screen.getByLabelText('Motivul trecerii peste pas'), 'aprobat de director');
    fireEvent.click(screen.getByRole('button', { name: 'Confirmă pasul' }));
    expect(unsavedChanges.isAsking()).toBe(true);
    unsavedChanges.answer(false);
    await waitFor(() => expect(unsavedChanges.isAsking()).toBe(false));
    expect(confirmed).not.toHaveBeenCalled();
    // Fără text în celălalt câmp, acțiunea nu întreabă.
    type(screen.getByLabelText('Nota confirmării (opțional)'), '');
    fireEvent.click(screen.getByRole('button', { name: 'Trece peste pas' }));
    expect(unsavedChanges.isAsking()).toBe(false);
    expect(overridden).toHaveBeenCalledWith('aprobat de director');
  });

  it('efectul comercial nou și ordinul de plată nou: nesalvate până la salvare', async () => {
    const registered = vi.fn();
    const paper = show(<RegisterForm direction={1} onSaved={registered} />);
    expect(dirty()).toBe(false);
    type(screen.getByLabelText('Seria'), 'BRD');
    expect(dirty()).toBe(true);
    type(screen.getByLabelText('Client'), '12');
    type(screen.getByLabelText('Valoare'), '100');
    fireEvent.click(screen.getByRole('button', { name: 'Înregistrează' }));
    await waitFor(() => expect(registered).toHaveBeenCalledWith(9));
    expect(dirty()).toBe(false);
    paper.unmount();

    data.set('/api/finance/bank-reconciliation/{accountId}', { operationTypes: [{ id: 1, code: 'PLATA-FURNIZOR', name: 'Plată furnizor', direction: 2 }] });
    const ordered = vi.fn();
    show(<OrderForm accountId={1} onSaved={ordered} onCancel={nothing} />);
    expect(dirty()).toBe(false);
    type(screen.getByLabelText('Sumă'), '100');
    expect(dirty()).toBe(true);
    await screen.findByRole('option', { name: /Plată furnizor/ });
    fireEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(ordered).toHaveBeenCalledWith(9));
    expect(dirty()).toBe(false);
  });

  it('girul început pe un efect comercial primit', async () => {
    data.set('/api/finance/commercial-papers/{id}', {
      id: 6,
      direction: 1,
      kind: 1,
      status: 1,
      series: 'BRD',
      number: '1',
      partnerName: 'Alfa SRL',
      amount: '100.00',
      currencyCode: 'RON',
      issueDate: '2026-12-01',
      maturityDate: '2026-12-20',
      rowVersion: 'AA',
      invoices: [],
      events: [],
    });
    show(<PaperDetail id={6} canManage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Girează' }));
    expect(dirty()).toBe(false);
    type(screen.getByLabelText('Furnizorul căruia i se girează'), '12');
    await waitFor(() => expect(dirty()).toBe(true));
    fireEvent.click(screen.getByRole('button', { name: 'Confirmă girul' }));
    await waitFor(() => expect(write).toHaveBeenCalledWith('/api/finance/commercial-papers/{id}/status'));
    await waitFor(() => expect(dirty()).toBe(false));
  });

  it('sumele schimbate pe liniile ciornei de compensare: tipărirea le păstrează, salvarea liniilor le lasă curate', async () => {
    data.set('/api/finance/compensations/{id}/pdf', { fileName: 'pv.pdf', contentType: 'application/pdf', content: '' });
    data.set('/api/finance/compensations/{id}', {
      id: 8,
      number: null,
      status: 1,
      kind: 1,
      documentDate: '2026-12-01',
      currencyCode: 'RON',
      totalAmount: '100.00',
      createdAt: '2026-12-01T10:00:00Z',
      createdByName: 'Ana',
      rowVersion: 'AA',
      lines: [
        {
          lineNumber: 1,
          role: 1,
          openItemId: 1,
          documentNo: 'FV 1',
          partnerName: 'Alfa SRL',
          amount: '100.00',
          openAmount: '100.00',
          isVatOnCollection: false,
        },
        {
          lineNumber: 2,
          role: 2,
          openItemId: 2,
          documentNo: 'FF 2',
          partnerName: 'Alfa SRL',
          amount: '100.00',
          openAmount: '100.00',
          isVatOnCollection: false,
        },
      ],
    });
    const deleted = vi.fn();
    show(<CompensationDetail id={8} user={user as unknown as ComponentProps<typeof CompensationDetail>['user']} onDeleted={deleted} />);
    await screen.findByText('FV 1');
    expect(dirty()).toBe(false);
    type(firstTextbox(), '80,00');
    expect(dirty()).toBe(true);
    // O descărcare nu reia fișa de pe server: suma tastată rămâne pe ecran, nesalvată.
    fireEvent.click(screen.getByRole('button', { name: 'Tipărește PV' }));
    await screen.findByText('PV-ul a fost generat.');
    expect(firstTextbox()).toHaveValue('80,00');
    expect(dirty()).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Salvează liniile' }));
    await waitFor(() => expect(write).toHaveBeenCalledWith('/api/finance/compensations'));
    await waitFor(() => expect(dirty()).toBe(false));
    // Ciorna ștearsă nu rămâne aleasă: pagina află și trece pe primul rând.
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    fireEvent.click(screen.getByRole('button', { name: 'Șterge' }));
    await waitFor(() => expect(deleted).toHaveBeenCalled());
    confirm.mockRestore();
  });

  it('numărul de înregistrare și recipisa declarației depuse: nesalvate până la înregistrarea depunerii', async () => {
    data.set('/api/finance/tax-returns/{id}', {
      id: 11,
      formCode: 'D300',
      formName: 'Decont de TVA',
      periodFrom: '2026-11-01',
      periodTo: '2026-11-30',
      year: 2026,
      month: 11,
      kind: 1,
      status: 3,
      rowVersion: 'AA',
      files: [],
      lines: [],
    });
    show(<ReturnPanel id={11} />);
    const number = await screen.findByLabelText('Număr de înregistrare din recipisă');
    expect(dirty()).toBe(false);
    type(number, 'INTERNT-123');
    expect(dirty()).toBe(true);
    type(number, '');
    expect(dirty()).toBe(false);
    // Recipisa aleasă contează și singură.
    fireEvent.change(screen.getByLabelText('Recipisa (PDF)'), { target: { files: [new File(['%PDF'], 'recipisa.pdf', { type: 'application/pdf' })] } });
    expect(dirty()).toBe(true);
    type(number, 'INTERNT-123');
    fireEvent.click(screen.getByRole('button', { name: 'Înregistrează depunerea' }));
    await waitFor(() => expect(write).toHaveBeenCalledWith('/api/finance/tax-returns/{id}/submit'));
    await waitFor(() => expect(dirty()).toBe(false));
  });
});

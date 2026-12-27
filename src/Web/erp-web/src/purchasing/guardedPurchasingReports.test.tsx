import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, held, noQuestion, rereadAll, showScreen, writes } from '../testing/formHarness';
import {
  ExceptionLogPage,
  PurchaseAnalysisPage,
  PurchaseReportsPage,
  SupplierEvaluationPage,
  SupplierEvaluationsPage,
  SupplierPerformancePage,
} from './ReportsPages';

// Evaluarea furnizorului nu pierde fără întrebare ce s-a scris în ea, iar exporturile rapoartelor nu blochează ecranul (UI-18, R236-6).

const downloadFile = vi.hoisted(() => vi.fn<() => Promise<unknown>>());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', async (original) => ({ ...(await original<object>()), downloadFile }));
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/LineChart', () => ({ LineChart: () => null }));
vi.mock('../reports/SavedViews', () => ({ SavedViews: () => null }));
vi.mock('../inventory/LotPickers', async (original) => ({ ...(await original<object>()), VariantPicker: () => null }));

afterEach(() => {
  unsavedChanges.clear();
  downloadFile.mockReset();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (key: TextKey) => {
  fireEvent.click(screen.getByRole('button', { name: t(key) }));
};
const down = () => {
  throw new Error('Fără rețea');
};
const sent = () => writes.filter((w) => !w.call.includes('preview'));
const lastBody = () => sent().at(-1)?.body as Record<string, unknown>;
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const permissions = ['Purch.SupplierEvaluation.Edit', 'Purch.SupplierEvaluation.Approve', 'Purch.SupplierEvaluation.Campaign'];
const me = { userId: 1, companyId: 1, modules: ['Purchasing'], permissions };
const show = (element: ReactElement, reads: Readonly<Record<string, unknown>>, answers: Readonly<Record<string, unknown>> = {}) =>
  showScreen(element, { permissions, reads: { '/api/core/me': me, ...reads }, writes: answers, path: '/fisa/:id', at: '/fisa/5' });

const EVALUATION = '/api/purchasing/evaluations/{id}';
const SAVE = `PUT ${EVALUATION}`;
const SUBMIT = 'POST /api/purchasing/evaluations/{id}/submit';
const action = (description: string) => ({ id: 1, description, responsibleSide: 2, responsible: 'Furnizor', dueDate: '2027-01-31', status: 1 });
const evaluation = (header: object = {}, ratings: readonly (number | null)[] = [3, null], actions = [action('Plan vechi')]) => ({
  header: {
    id: 5,
    number: 'EVF-5',
    partnerId: 8,
    partnerName: 'Furnizor',
    periodFrom: '2026-01-01',
    periodTo: '2026-12-31',
    calculatedScore: '70',
    calculatedClass: 2,
    manualScore: '50',
    finalScore: '64',
    finalClass: 2,
    proposedDecision: 2,
    decision: 2,
    decisionReason: 'Motiv vechi',
    spendRon: '1000',
    status: 1,
    returnComment: null,
    rowVersion: 'V1',
    supplierBlocked: false,
    ...header,
  },
  criteria: ratings.map((rating, i) => ({
    id: i + 1,
    criterionId: i + 1,
    name: `Criteriul ${String(i + 1)}`,
    isRequired: false,
    rating,
    notes: null,
    expiresOn: null,
  })),
  actions,
});

describe('fișa evaluării', () => {
  const open = async (answer: unknown = evaluation(), saved: object = { id: 5, rowVersion: 'V2' }) => {
    const view = show(<SupplierEvaluationPage />, { [EVALUATION]: answer }, { [EVALUATION]: saved });
    await screen.findByRole('button', { name: t('purch.eval.act.submit') });
    await expectClean();
    return view;
  };
  const rating = (index: number) => screen.getByLabelText<HTMLSelectElement>(`Criteriul ${String(index)}`);
  const decision = () => screen.getByLabelText<HTMLSelectElement>(t('purch.eval.decision'));
  const reason = () => screen.getByLabelText<HTMLInputElement>(t('purch.eval.reason'));

  const edits: readonly (readonly [string, () => void, object])[] = [
    ['nota', () => type(rating(2), '4'), { criteria: [expect.objectContaining({ rating: 3 }), expect.objectContaining({ rating: 4 })] }],
    ['decizia', () => type(decision(), '1'), { decision: 1 }],
    ['decizia lăsată ca propunerea', () => type(decision(), ''), { decision: null }],
    ['motivul', () => type(reason(), 'Motiv nou'), { decisionReason: 'Motiv nou' }],
    ['acțiunea scoasă din plan', () => press('purch.rules.remove'), { actions: [] }],
  ];
  it.each(edits)('%s: păzită până la salvarea reușită', async (_, edit, body) => {
    await open();
    edit();
    await expectSaveCycle(() => press('purch.eval.act.save'));
    expect(sent().map((w) => w.call)).toEqual([SAVE, SAVE]);
    expect(lastBody()).toMatchObject({ rowVersion: 'V1', ...body });
  });

  it('ce nu s-a schimbat pleacă neschimbat, inclusiv motivul salvat deja', async () => {
    await open();
    press('purch.eval.act.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(lastBody()).toMatchObject({ decision: 2, decisionReason: 'Motiv vechi', actions: [{ description: 'Plan vechi' }] });
  });

  it('acțiunea adăugată e păzită', async () => {
    vi.stubGlobal(
      'prompt',
      vi.fn(() => '2027-02-28'),
    );
    await open();
    press('purch.eval.act.addAction');
    await expectSaveCycle(() => press('purch.eval.act.save'));
    expect(lastBody().actions).toHaveLength(2);
  });

  it('termenul propus al acțiunii se socotește de la ziua României, nu de la cea UTC', async () => {
    const prompt = vi.fn((_: string, value?: string) => value ?? 'Plan');
    vi.stubGlobal('prompt', prompt);
    await open();
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-26T22:30:00Z'));
    press('purch.eval.act.addAction');
    expect(prompt.mock.calls.at(-1)?.[1]).toBe('2027-03-27');
  });

  it('nota aleasă și scoasă la loc nu e o modificare; una deja salvată se poate scoate (R243)', async () => {
    await open();
    type(rating(2), '4');
    await expectDirty();
    type(rating(2), '');
    await expectClean();
    type(rating(1), '');
    expect(rating(1).value).toBe('');
    press('purch.eval.act.save');
    await waitFor(() => expect(lastBody().criteria).toMatchObject([{ rating: null }, { rating: null }]));
  });

  it('trimiterea la aprobare întreabă de modificări: „Rămân” nu trimite, „Renunț” trimite evaluarea salvată', async () => {
    const { router } = await open();
    type(reason(), 'Motiv nou');
    await expectDirty();
    press('purch.eval.act.submit');
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(reason().value).toBe('Motiv nou');
    press('purch.eval.act.submit');
    await answerLeave(true);
    await waitFor(() => expect(sent().map((w) => w.call)).toEqual([SUBMIT]));
    expect(reason().value).toBe('Motiv vechi');
    await settle();
    expect(unsavedChanges.any()).toBe(false);
    act(() => void router.navigate('/alt-ecran'));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
  });

  it('salvare reușită cu recitirea eșuată: ce se scrie apoi rămâne la recitire și se salvează cu versiunea nouă', async () => {
    const { client } = await open();
    type(reason(), 'Primul');
    changeReads({ [EVALUATION]: down });
    press('purch.eval.act.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    expect(reason().value).toBe('Primul');
    type(reason(), 'Al doilea');
    await expectDirty();
    press('purch.eval.act.save');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(lastBody()).toMatchObject({ rowVersion: 'V2', decisionReason: 'Al doilea' });
    type(reason(), 'Al treilea');
    changeReads({ [EVALUATION]: evaluation({ rowVersion: 'V2', decisionReason: 'Al doilea' }) });
    await rereadAll(client);
    expect(reason().value).toBe('Al treilea');
    await expectDirty();
  });

  it('un coleg salvează evaluarea: câmpurile neatinse se actualizează, iar pentru cel scris și aici pleacă versiunea veche', async () => {
    const { client } = await open();
    type(reason(), 'Al meu');
    changeReads({ [EVALUATION]: evaluation({ rowVersion: 'V7', decision: 3 }) });
    await rereadAll(client);
    expect([decision().value, reason().value]).toEqual(['3', 'Al meu']);
    press('purch.eval.act.save');
    await waitFor(() => expect(lastBody()).toMatchObject({ rowVersion: 'V7', decision: 3, decisionReason: 'Al meu' }));
    type(reason(), 'Al meu iar');
    changeReads({ [EVALUATION]: evaluation({ rowVersion: 'V8', decisionReason: 'Al colegului' }) });
    await rereadAll(client);
    press('purch.eval.act.save');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(lastBody().rowVersion).not.toBe('V8');
  });

  it('evaluarea trimisă de altcineva nu mai păstrează ce s-a scris', async () => {
    const { client } = await open();
    type(reason(), 'Al meu');
    await expectDirty();
    changeReads({ [EVALUATION]: evaluation({ status: 2, rowVersion: 'V7' }) });
    await rereadAll(client);
    await expectClean();
    changeReads({ [EVALUATION]: evaluation({ status: 1, rowVersion: 'V8' }) });
    await rereadAll(client);
    expect(reason().value).toBe('Motiv vechi');
  });
});

it('evaluarea nouă se deschide după creare', async () => {
  const total = { score: '70', class: 2, deliveries: 3 };
  const { router } = show(
    <SupplierPerformancePage />,
    { '/api/purchasing/performance/{partnerId}': { partnerName: 'Furnizor', total, months: [], openProposal: null, variantProposals: [] } },
    { '/api/purchasing/evaluations': 42 },
  );
  fireEvent.click(await screen.findByRole('button', { name: t('purch.eval.act.create') }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/rapoarte/evaluari/42'));
  noQuestion();
});

describe('exportul nu blochează ecranul și nu recitește rapoartele', () => {
  const comparison = { from: '2026-01-01', to: '2026-12-31', previousFrom: '2025-01-01', previousTo: '2025-12-31', rows: [] };
  const report = { code: 'purch.X', group: 'G', name: 'Raport', part: 'A7', route: null, exportable: true };
  const cases: readonly (readonly [string, ReactElement, string, unknown, Readonly<Record<string, unknown>>])[] = [
    ['analiza', <PurchaseAnalysisPage key="a" />, '/api/purchasing/analysis/spend', [], { '/api/purchasing/analysis/spend-comparison': comparison }],
    ['excepțiile', <ExceptionLogPage key="e" />, '/api/purchasing/exceptions', [], {}],
    ['catalogul rapoartelor', <PurchaseReportsPage key="r" />, '/api/purchasing/reports', [report], {}],
  ];
  it.each(cases)('%s', async (_, element, path, answer, others) => {
    const { gate, open } = held();
    downloadFile.mockReturnValue(gate);
    const read = vi.fn(() => answer);
    show(element, { ...others, [path]: read });
    const button = (await screen.findAllByRole<HTMLButtonElement>('button', { name: t('reports.export.excel') }))[0] as HTMLButtonElement;
    await waitFor(() => expect(read).toHaveBeenCalled());
    const reads = read.mock.calls.length;
    fireEvent.click(button);
    await waitFor(() => expect(button.disabled).toBe(true));
    expect(screenLock.isLocked()).toBe(false);
    await open();
    await waitFor(() => expect(button.disabled).toBe(false));
    expect(downloadFile).toHaveBeenCalledOnce();
    expect(read).toHaveBeenCalledTimes(reads);
  });
});

describe('prima citire eșuată se vede', () => {
  it.each([
    ['evaluările', <SupplierEvaluationsPage key="e" />, '/api/purchasing/evaluations'],
    ['catalogul rapoartelor', <PurchaseReportsPage key="r" />, '/api/purchasing/reports'],
    ['dependența de furnizor', <PurchaseAnalysisPage key="d" />, '/api/purchasing/analysis/dependency'],
  ] as const)('%s', async (_, element, path) => {
    const comparison = { from: '2026-01-01', to: '2026-12-31', previousFrom: '2025-01-01', previousTo: '2025-12-31', rows: [] };
    show(element, { '/api/purchasing/analysis/spend-comparison': comparison, [path]: down });
    expect(await screen.findAllByRole('button', { name: t('app.retry') })).toHaveLength(1);
  });
});

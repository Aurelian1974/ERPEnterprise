import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { WorkArea } from '../components/WorkArea';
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
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { EditPurchaseRequestPage, NewPurchaseRequestPage, NewQuotationPage, NewRfqPage } from './NeedsFormPages';
import {
  ApprovalRulesPage,
  PurchaseNeedPage,
  PurchaseNeedsPage,
  PurchaseRequestPage,
  QuotationComparisonPage,
  QuotationPage,
  QuotationsPage,
  RfqPage,
} from './NeedsPages';

// Referatele, necesarul, cererile de ofertă, compararea și regulile de aprobare nu pierd fără întrebare ce s-a scris (UI-18, R236-6).

const downloadFile = vi.hoisted(() => vi.fn<() => Promise<unknown>>());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', async (original) => ({ ...(await original<object>()), downloadFile }));
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('./UomSelect', () => ({ UomSelect: () => null }));
vi.mock('../inventory/LotPickers', async (original) => {
  type Pick = { readonly id: number; readonly label: string; readonly name: string };
  type Props = { readonly value: Pick | undefined; readonly onChange: (v: Pick | undefined) => void };
  const picker =
    (label: string) =>
    ({ value, onChange }: Props) => (
      <input
        aria-label={label}
        value={value?.id ?? ''}
        onChange={(e) => onChange(e.target.value === '' ? undefined : { id: Number(e.target.value), label: e.target.value, name: e.target.value })}
      />
    );
  return { ...(await original<object>()), VariantPicker: picker('varianta'), PartnerPicker: picker('partener') };
});

afterEach(() => {
  unsavedChanges.clear();
  screenLock.clear();
  downloadFile.mockReset();
  vi.unstubAllGlobals();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (key: TextKey, index = 0) => {
  fireEvent.click(screen.getAllByRole('button', { name: t(key) })[index] as HTMLElement);
};
const inputs = (label: string) => screen.getAllByLabelText<HTMLInputElement>(label);
const input = (label: string, index = 0) => inputs(label)[index] as HTMLInputElement;
const down = () => {
  throw new Error('Fără rețea');
};
/** Scrierile, fără previzualizări. */
const sent = () => writes.filter((w) => !/preview|comparison/.test(w.call));
const lastBody = () => sent().at(-1)?.body as Record<string, unknown>;
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const permissions = ['Purch.Need.Manage', 'Purch.Rfq.Manage', 'Purch.PriceList.Manage', 'Purch.Request.Create'];
const me = { userId: 1, companyId: 1, modules: ['Purchasing'], permissions };
const at5 = { path: '/fisa/:id', at: '/fisa/5' };
const show = (element: ReactElement, reads: Readonly<Record<string, unknown>>, answers: Readonly<Record<string, unknown>> = {}) =>
  showScreen(element, { permissions, reads: { '/api/core/me': me, ...reads }, writes: answers, ...at5 });

// ── Referatul ────────────────────────────────────────────────────────────────

const REQUEST = '/api/purchasing/requests/{id}';
const requestLine = (id: number, patch: object = {}) => ({
  id,
  lineNumber: id,
  description: `Linia ${String(id)}`,
  itemKind: 1,
  uomId: 1,
  uomCode: 'BUC',
  uomFactor: '1',
  qty: '10.000000',
  approvedQty: null,
  estimatedUnitPrice: '5',
  estimatedPriceSource: 4,
  neededBy: '2026-12-30',
  lineStatus: 1,
  ...patch,
});
const request = (patch: object = {}, lines = [requestLine(1), requestLine(2)]) => ({
  header: {
    id: 5,
    number: 'RA-5',
    docDate: '2026-12-20',
    requesterUserId: 2,
    requesterName: 'Dan',
    neededBy: '2026-12-30',
    priority: 1,
    warehouseId: null,
    justification: 'Text inițial',
    status: 2,
    estimatedValueRon: '100',
    requiredLevel: 2,
    currentLevel: 1,
    rowVersion: 'V1',
    ...patch,
  },
  lines,
  approvals: [],
});

describe('decizia pe referat', () => {
  const DECIDE = 'POST /api/purchasing/requests/{id}/decide';
  const open = async (answer: unknown = request()) => {
    const view = show(<PurchaseRequestPage />, { [REQUEST]: answer });
    await screen.findByRole('button', { name: t('purch.req.act.approve') });
    await expectClean();
    return view;
  };
  const qty = (index = 0) => input(t('purch.req.approved'), index);
  const comment = () => input(t('purch.req.comment'));
  const rejectLine = (index: number) => screen.getAllByRole('checkbox', { name: t('purch.req.reject') })[index] as HTMLElement;

  it('cantitatea aprobată și linia respinsă sunt păzite până la decizia reușită', async () => {
    await open();
    type(qty(), '7');
    fireEvent.click(rejectLine(1));
    type(comment(), 'prea mult');
    await expectSaveCycle(() => press('purch.req.act.approve'));
    expect(lastBody()).toMatchObject({
      decision: 1,
      comment: 'prea mult',
      lines: [
        { lineId: 1, approvedQty: '7', reject: false, reason: 'prea mult' },
        { lineId: 2, approvedQty: null, reject: true, reason: 'prea mult' },
      ],
    });
    expect(comment().value).toBe('');
  });

  it('cantitatea schimbată cere motivul în comentariu; linia respinsă îl are și fără el', async () => {
    await open();
    type(qty(), '7');
    type(comment(), '  ');
    press('purch.req.act.approve');
    expect(await screen.findByText(t('purch.req.qtyReason'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
    type(qty(), '10');
    fireEvent.click(rejectLine(1));
    press('purch.req.act.approve');
    await waitFor(() => expect(lastBody().lines).toEqual([{ lineId: 2, approvedQty: null, reject: true, reason: t('purch.req.rejectedLine') }]));
    expect(screen.queryByText(t('purch.req.qtyReason'))).toBeNull();
  });

  it('se trimit numai liniile schimbate, iar refuzul are numărul liniei din referat (R260)', async () => {
    show(
      <PurchaseRequestPage />,
      { [REQUEST]: request() },
      { [`${REQUEST}/decide`]: refusedRow({ 'lines[0].approvedQty': 'Linia 1: Cantitatea aprobată: valoarea trebuie să fie mai mare decât 0.' }) },
    );
    await screen.findByRole('button', { name: t('purch.req.act.approve') });
    type(qty(1), '7');
    type(comment(), 'prea mult');
    press('purch.req.act.approve');
    expect(await screen.findByText(/Linia 2: Cantitatea aprobată: valoarea trebuie să fie mai mare decât 0\./)).toBeInTheDocument();
    expect(lastBody().lines).toMatchObject([{ lineId: 2 }]);
  });

  it('comentariul singur nu e păzit; cantitatea adusă înapoi nu mai e o modificare', async () => {
    await open();
    type(comment(), 'ok');
    type(qty(), '7');
    await expectDirty();
    type(qty(), '10');
    await expectClean();
    press('purch.req.act.approve');
    await waitFor(() => expect(lastBody()).toMatchObject({ decision: 1, comment: 'ok', lines: null }));
  });

  it.each([
    ['purch.req.act.return', 2],
    ['purch.req.act.reject', 3],
  ] as const)('%s nu trimite cantitățile, deci întreabă de ele', async (button, decision) => {
    await open();
    type(comment(), 'refăcut');
    type(qty(), '7');
    await expectDirty();
    press(button);
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(qty().value).toBe('7');
    press(button);
    await answerLeave(true);
    await waitFor(() => expect(sent().map((w) => w.call)).toEqual([DECIDE]));
    expect(lastBody()).toMatchObject({ decision, comment: 'refăcut', lines: null });
    await expectClean();
    expect(qty().value).toBe('10');
  });

  it('un coleg schimbă altă linie: intră valoarea lui, iar ce s-a scris rămâne; dacă referatul nu mai e de aprobat, se golește tot', async () => {
    const { client } = await open();
    type(qty(), '7');
    type(comment(), 'text');
    changeReads({ [REQUEST]: request({ currentLevel: 2, rowVersion: 'V2' }, [requestLine(1), requestLine(2, { approvedQty: '4.000000' })]) });
    await rereadAll(client);
    expect(inputs(t('purch.req.approved')).map((i) => i.value)).toEqual(['7', '4']);
    changeReads({ [REQUEST]: request({ status: 1, rowVersion: 'V3' }) });
    await rereadAll(client);
    await expectClean();
    changeReads({ [REQUEST]: request({ rowVersion: 'V4' }) });
    await rereadAll(client);
    expect([qty().value, comment().value]).toEqual(['10', '']);
  });

  it('aceeași linie schimbată de un coleg oprește aprobarea', async () => {
    const { client } = await open();
    type(qty(), '7');
    changeReads({ [REQUEST]: request({ currentLevel: 2 }, [requestLine(1, { approvedQty: '4.000000' }), requestLine(2)]) });
    await rereadAll(client);
    press('purch.req.act.approve');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
    expect(qty().value).toBe('7');
  });

  it('decizie reușită cu recitirea eșuată: valorile trimise rămân, iar ce se scrie apoi e păzit și ajunge la recitirea reușită', async () => {
    const { client } = await open();
    type(qty(), '7');
    type(comment(), 'stoc suficient');
    changeReads({ [REQUEST]: down });
    press('purch.req.act.approve');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    expect(qty().value).toBe('7');
    type(qty(1), '3');
    await expectDirty();
    changeReads({ [REQUEST]: request({ currentLevel: 2 }, [requestLine(1, { approvedQty: '7.000000' }), requestLine(2)]) });
    await rereadAll(client);
    expect(inputs(t('purch.req.approved')).map((i) => i.value)).toEqual(['7', '3']);
    type(comment(), 'în tranzit');
    press('purch.req.act.approve');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(lastBody().lines).toEqual([{ lineId: 2, approvedQty: '3', reject: false, reason: 'în tranzit' }]);
  });

  it('decizie reușită cu recitirea eșuată, apoi referatul returnat și retrimis de altcineva: se vede cantitatea cerută din nou', async () => {
    const { client } = await open();
    type(qty(), '7');
    type(comment(), 'stoc suficient');
    changeReads({ [REQUEST]: down });
    press('purch.req.act.approve');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    expect(qty().value).toBe('7');
    changeReads({ [REQUEST]: request() });
    await rereadAll(client);
    expect(qty().value).toBe('10');
    await expectClean();
  });
});

describe('formularele care pleacă după salvare', () => {
  const requestReads = { [REQUEST]: request({ status: 1 }, [requestLine(1)]) };
  const area = (label: TextKey) => screen.getByLabelText<HTMLInputElement>((text) => text.trim().startsWith(t(label)));
  /** Câmpurile cerute pentru o salvare validă a fiecărui formular. */
  const cases: readonly (readonly [string, ReactElement, Readonly<Record<string, unknown>>, () => void, string])[] = [
    [
      'referatul nou',
      <NewPurchaseRequestPage key="r" />,
      {},
      () => {
        type(input('varianta'), '3');
        type(input(t('purch.quote.qty')), '2');
      },
      'POST /api/purchasing/requests',
    ],
    ['ciorna referatului', <EditPurchaseRequestPage key="e" />, requestReads, () => type(area('purch.form.justification'), 'Alt text'), `PUT ${REQUEST}`],
    [
      'cererea de ofertă',
      <NewRfqPage key="c" />,
      {},
      () => {
        type(input('partener'), '8');
        type(input('varianta'), '3');
        type(input(t('purch.quote.qty')), '2');
      },
      'POST /api/purchasing/rfqs',
    ],
    [
      'oferta manuală',
      <NewQuotationPage key="o" />,
      {},
      () => {
        type(input('partener'), '8');
        type(input('varianta'), '3');
        type(input(t('purch.form.validUntil')), '2099-12-31');
        type(input(t('purch.quote.qty')), '2');
        type(input(t('purch.quote.price')), '5');
      },
      'POST /api/purchasing/quotations',
    ],
  ];
  // R313: câmpul se citește cu eticheta vizibilă, nu cu „Gestiune”.
  it.each([
    ['referatul', <NewPurchaseRequestPage key="r" />],
    ['cererea de ofertă', <NewRfqPage key="c" />],
  ])('%s: gestiunea are numele etichetei ei', async (_, page) => {
    show(page, {});
    expect(await screen.findByRole('combobox', { name: t('purch.order.edit.warehouse') })).toBeInTheDocument();
  });

  it('cererea de ofertă arată adresa greșită pe rândul furnizorului ei, iar cererea nu pleacă', async () => {
    show(<NewRfqPage />, {});
    await screen.findByRole('button', { name: t('common.save') });
    for (const partner of ['8', '9']) {
      type(input('partener'), partner);
      await screen.findByRole('cell', { name: partner });
    }
    type(input('varianta'), '3');
    type(input(t('purch.quote.qty')), '2');
    const contacts = screen.getAllByRole('textbox', { name: t('purch.form.contactEmail') });
    fireEvent.change(contacts[1] as HTMLElement, { target: { value: 'Ion <ion@exemplu.ro>' } });
    press('common.save');
    const wrong = await screen.findByText(t('validation.email'));
    expect(wrong.closest('tr')).toBe((contacts[1] as HTMLElement).closest('tr'));
    expect(sent()).toHaveLength(0);

    fireEvent.change(contacts[1] as HTMLElement, { target: { value: 'ion@exemplu.ro' } });
    expect(screen.queryByText(t('validation.email'))).toBeNull();
    press('common.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
  });

  it.each(cases)('%s: păzit până la salvare, apoi deschide documentul fără întrebare', async (_, element, reads, fill, call) => {
    const { router } = show(element, reads);
    await screen.findByRole('button', { name: t('common.save') });
    await expectClean();
    fill();
    await expectSaveCycle(() => press('common.save'));
    expect(new Set(sent().map((w) => w.call))).toEqual(new Set([call]));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    expect(router.state.location.pathname).toMatch(/^\/achizitii\//);
    noQuestion();
  });

  it.each(cases)('%s: „Anulează” pleacă fără întrebare, alt drum întreabă', async (_, element, reads, fill) => {
    const { router } = show(element, reads);
    await screen.findByRole('button', { name: t('common.save') });
    fill();
    await expectDirty();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    press('common.cancel');
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
    expect(sent()).toEqual([]);
  });

  it('ciorna: recitirea eșuată nu scoate formularul, iar salvarea pleacă de la versiunea de la care s-a scris', async () => {
    const { client } = show(<EditPurchaseRequestPage />, requestReads);
    await screen.findByRole('button', { name: t('common.save') });
    type(area('purch.form.justification'), 'Textul meu');
    changeReads({ [REQUEST]: down });
    await rereadAll(client);
    expect(area('purch.form.justification').value).toBe('Textul meu');
    changeReads({ [REQUEST]: request({ status: 1, rowVersion: 'V2', justification: 'Textul colegului' }, [requestLine(1)]) });
    await rereadAll(client);
    expect(area('purch.form.justification').value).toBe('Textul meu');
    press('common.save');
    await waitFor(() => expect(lastBody()).toMatchObject({ rowVersion: 'V1', justification: 'Textul meu' }));
  });

  it('ciorna neatinsă ia modificarea colegului, cu versiunea ei', async () => {
    const { client } = show(<EditPurchaseRequestPage />, requestReads);
    await screen.findByRole('button', { name: t('common.save') });
    changeReads({ [REQUEST]: request({ status: 1, rowVersion: 'V2', justification: 'Textul colegului' }, [requestLine(1)]) });
    await rereadAll(client);
    expect(area('purch.form.justification').value).toBe('Textul colegului');
    await expectClean();
    type(input(t('purch.quote.qty')), '3');
    press('common.save');
    await waitFor(() => expect(lastBody()).toMatchObject({ rowVersion: 'V2', justification: 'Textul colegului' }));
  });
});

// ── Necesarul ────────────────────────────────────────────────────────────────

const NEED = '/api/purchasing/needs/{id}';
const needLine = (id: number, patch: object = {}) => ({
  id,
  lineNumber: id,
  itemVariantId: 30 + id,
  variantCode: `V${String(id)}`,
  variantName: 'Produs',
  neededBy: '2026-12-30',
  origin: 1,
  qtyBase: '10.000000',
  uomFactor: '1',
  partnerId: null,
  partnerName: null,
  unitPrice: '4',
  currencyCode: 'RON',
  action: 1,
  isOpen: true,
  notes: null,
  ...patch,
});
const uncoded = { itemVariantId: null, variantCode: null, variantName: null, description: 'Fără cod' };
const need = (lines: readonly object[], status = 1) => ({
  header: { id: 5, number: 'NA-5', docDate: '2026-12-20', horizonDate: '2027-01-20', status, rowVersion: 'V1' },
  lines,
  sources: [],
});

describe('fișa necesarului', () => {
  const LINE = 'PUT /api/purchasing/needs/lines/{lineId}';
  const VALIDATE = 'POST /api/purchasing/needs/{id}/validate';
  const open = async (lines: readonly object[] = [needLine(1), needLine(2, uncoded)], answers = {}, element = <PurchaseNeedPage />) => {
    const view = show(element, { [NEED]: need(lines) }, answers);
    await screen.findByRole('button', { name: t('purch.need.act.validate') });
    await expectClean();
    return view;
  };
  const qty = (index = 0) => input(t('purch.need.qty'), index);
  const action = (index = 0) => input(t('purch.need.action'), index);
  const row = (index: number) => qty(index).closest('tr') as HTMLElement;
  const write = (index: number, value: string) => {
    act(() => qty(index).focus());
    type(qty(index), value);
  };

  it('cantitatea se salvează la ieșirea din câmp, cu ecranul blocat, iar focusul ajunge în câmpul următor', async () => {
    const { gate, open: answer } = held();
    await open(
      [needLine(1), needLine(2)],
      { '/api/purchasing/needs/lines/{lineId}': () => gate },
      <WorkArea>
        <PurchaseNeedPage />
      </WorkArea>,
    );
    const next = qty(1);
    write(0, '12');
    changeReads({ [NEED]: need([needLine(1, { qtyBase: '12.000000' }), needLine(2)]) });
    act(() => next.focus());
    // Browserul scoate focusul din zona blocată (inert); jsdom nu.
    act(() => next.blur());
    await expectLockedUntil(answer);
    expect(sent().map((w) => w.call)).toEqual([LINE]);
    expect(lastBody()).toMatchObject({ lineId: 1, qtyBase: '12' });
    expect(document.activeElement).toBe(next);
    expect(qty(1)).toBe(next);
    expect(qty().value).toBe('12');
    await expectClean();
  });

  it('cât se salvează cantitatea, plecarea de pe ecran nu întreabă de ea', async () => {
    const { gate, open: answer } = held();
    const { router } = await open(undefined, { '/api/purchasing/needs/lines/{lineId}': () => gate });
    write(0, '12');
    act(() => qty().blur());
    act(() => void router.navigate('/alt-ecran'));
    noQuestion();
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    await answer();
    expect(sent().map((w) => w.call)).toEqual([LINE]);
  });

  it('salvarea refuzată lasă cantitatea scrisă, păzită; ieșirea din câmp o trimite din nou', async () => {
    const { router } = await open();
    failWrites(true);
    write(0, '12');
    act(() => qty().blur());
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(qty().value).toBe('12');
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    failWrites(false);
    changeReads({ [NEED]: need([needLine(1, { qtyBase: '12.000000' }), needLine(2, uncoded)]) });
    act(() => qty().focus());
    act(() => qty().blur());
    await waitFor(() => expect(sent()).toHaveLength(2));
    await expectClean();
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
  });

  it('cantitatea schimbată între timp de un coleg oprește salvarea; câmpul golit revine la a lui', async () => {
    const { client } = await open();
    write(0, '12');
    changeReads({ [NEED]: need([needLine(1, { qtyBase: '20.000000' }), needLine(2, uncoded)]) });
    await rereadAll(client);
    expect(qty().value).toBe('12');
    act(() => qty().blur());
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
    await expectDirty();
    write(0, '');
    act(() => qty().blur());
    expect(qty().value).toBe('20');
    await expectClean();
    expect(sent()).toEqual([]);
    write(0, '21');
    act(() => qty().blur());
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(lastBody()).toMatchObject({ lineId: 1, qtyBase: '21' });
  });

  it.each(['abc', '12 buc', '-5'])('„%s” rămâne în câmp, cu refuzul spus la ieșire; nu se trimite nimic', async (text) => {
    await open();
    write(0, text);
    act(() => qty().blur());
    expect(await screen.findByText(t('purch.need.qtyInvalid'))).toBeInTheDocument();
    expect(qty().value).toBe(text);
    expect(sent()).toEqual([]);
    await expectDirty();
  });

  it('aceeași cantitate scrisă altfel nu se trimite și nu rămâne ca modificare', async () => {
    await open();
    write(0, '10,0');
    await expectDirty();
    act(() => qty().blur());
    await expectClean();
    expect(sent()).toEqual([]);
    expect(qty().value).toBe('10');
  });

  it('cantitatea nesalvată a unui rând nu împiedică alt rând; validarea întreabă de ea', async () => {
    await open();
    failWrites(true);
    write(0, '12');
    act(() => qty().blur());
    await screen.findByText('Refuzat de server.');
    failWrites(false);
    writes.length = 0;
    fireEvent.click(row(1));
    noQuestion();
    expect(await screen.findByLabelText('varianta')).toBeInTheDocument();
    press('purch.need.act.validate');
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(qty().value).toBe('12');
    press('purch.need.act.validate');
    await answerLeave(true);
    await waitFor(() => expect(sent().map((w) => w.call)).toEqual([VALIDATE]));
    expect(qty().value).toBe('10');
    await settle();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('varianta aleasă pentru linia necodificată e păzită; alt rând și validarea întreabă, același rând nu', async () => {
    await open();
    fireEvent.click(row(1));
    const variant = () => screen.getByLabelText<HTMLInputElement>('varianta');
    type(variant(), '77');
    await expectDirty();
    fireEvent.click(row(1));
    noQuestion();
    expect(variant().value).toBe('77');
    fireEvent.click(row(0));
    await answerLeave(false);
    expect(variant().value).toBe('77');
    press('purch.need.act.validate');
    await answerLeave(false);
    expect(sent()).toEqual([]);
    await expectSaveCycle(() => press('purch.need.act.code'));
    expect(variant().value).toBe('');
    type(variant(), '78');
    await expectDirty();
    fireEvent.click(row(0));
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByLabelText('varianta')).toBeNull());
    await expectClean();
  });

  it('linia codificată de altcineva golește varianta aleasă', async () => {
    const { client } = await open();
    fireEvent.click(row(1));
    type(screen.getByLabelText('varianta'), '77');
    await expectDirty();
    changeReads({ [NEED]: need([needLine(1), needLine(2)]) });
    await rereadAll(client);
    await expectClean();
    changeReads({ [NEED]: need([needLine(1), needLine(2, uncoded)]) });
    await rereadAll(client);
    expect(screen.getByLabelText<HTMLInputElement>('varianta').value).toBe('');
  });

  it('după o salvare cu recitirea eșuată, următoarea salvare a liniei nu pune la loc valorile vechi', async () => {
    const { client } = await open();
    fireEvent.click(row(0));
    changeReads({ [NEED]: down });
    write(0, '12');
    act(() => qty().blur());
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    type(input('partener'), '8');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(lastBody()).toMatchObject({ qtyBase: '12', partnerId: 8, unitPrice: null });
    await waitFor(() => expect(input('partener').value).toBe('8'));
    type(action(), '3');
    await waitFor(() => expect(sent()).toHaveLength(3));
    expect(lastBody()).toMatchObject({ qtyBase: '12', partnerId: 8, unitPrice: null, action: 3 });
    await waitFor(() => expect(action().value).toBe('3'));
    // Recitirea reușită înlocuiește ce se ținea minte cu ce e pe server.
    changeReads({ [NEED]: need([needLine(1, { qtyBase: '15.000000', action: 2 }), needLine(2, uncoded)]) });
    await rereadAll(client);
    expect([qty().value, action().value, input('partener').value]).toEqual(['15', '2', '']);
  });

  it('un coleg schimbă necesarul: cantitatea începută rămâne, celelalte se actualizează; după validare dispare', async () => {
    const { client } = await open([needLine(1), needLine(2)]);
    write(0, '12');
    changeReads({ [NEED]: need([needLine(1), needLine(2, { qtyBase: '20.000000' })]) });
    await rereadAll(client);
    expect([qty(0).value, qty(1).value]).toEqual(['12', '20']);
    changeReads({ [NEED]: need([needLine(1), needLine(2)], 3) });
    await rereadAll(client);
    await expectClean();
    expect(screen.queryByLabelText(t('purch.need.qty'))).toBeNull();
  });
});

describe('calculul necesarului', () => {
  const warehouses = { warehouses: [{ id: 3, code: 'DEP', name: 'Depozit', isActive: true }] };

  it('gestiunea aleasă e păzită până la calcul, care deschide necesarul', async () => {
    const { router } = show(<PurchaseNeedsPage />, { '/api/inventory/warehouses': warehouses }, { '/api/purchasing/needs/calculate': 41 });
    await screen.findByRole('option', { name: 'DEP · Depozit' });
    type(input(t('inv.col.warehouse')), '3');
    await expectSaveCycle(() => press('purch.need.act.calculate'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/necesar/41'));
    noQuestion();
  });
});

// ── Cererea de ofertă, importul, oferta ──────────────────────────────────────

const RFQ = '/api/purchasing/rfqs/{id}';
const rfq = (status: number) => ({
  header: { id: 5, number: 'CO-5', buyerName: 'Ana', responseDueAt: '2026-12-30', transactionCode: 'CO-MAN', status, rowVersion: 'V1' },
  lines: [],
  suppliers: [{ id: 1, partnerId: 8, partnerName: 'Furnizor', isBlocked: false, status: 2 }],
});

describe('fișa cererii de ofertă', () => {
  const open = async (status = 3) => {
    const view = show(<RfqPage />, { [RFQ]: rfq(status) });
    await screen.findByRole('button', { name: t('purch.rfq.act.invite') });
    await expectClean();
    return view;
  };

  it('furnizorul ales e păzit până la invitare; trimiterea și anularea întreabă de el', async () => {
    const prompt = vi.fn(() => 'motiv');
    vi.stubGlobal('prompt', prompt);
    vi.stubGlobal(
      'confirm',
      vi.fn(() => false),
    );
    await open();
    type(input('partener'), '9');
    await expectDirty();
    for (const button of ['purch.rfq.act.send', 'purch.rfq.act.cancel'] as const) {
      press(button);
      await answerLeave(false);
    }
    expect(prompt).not.toHaveBeenCalled();
    expect(sent()).toEqual([]);
    expect(input('partener').value).toBe('9');
    await expectSaveCycle(() => press('purch.rfq.act.invite'));
    expect(input('partener').value).toBe('');
    for (const [button, call] of [
      ['purch.rfq.act.send', 'send'],
      ['purch.rfq.act.cancel', 'cancel'],
    ] as const) {
      writes.length = 0;
      type(input('partener'), '9');
      await expectDirty();
      press(button);
      await answerLeave(true);
      await waitFor(() => expect(sent().map((w) => w.call)).toEqual([`POST /api/purchasing/rfqs/{id}/${call}`]));
      expect(input('partener').value).toBe('');
      await settle();
      expect(unsavedChanges.any()).toBe(false);
    }
  });

  it('refuzul unui furnizor și bifa importului nu ating furnizorul ales', async () => {
    vi.stubGlobal(
      'prompt',
      vi.fn(() => 'motiv'),
    );
    await open();
    type(input('partener'), '9');
    press('purch.rfq.act.decline');
    await waitFor(() => expect(sent()).toHaveLength(1));
    noQuestion();
    fireEvent.click(screen.getByRole('checkbox', { name: t('purch.quote.replace') }));
    expect(input('partener').value).toBe('9');
  });

  it('cererea anulată de altcineva golește furnizorul ales', async () => {
    const { client } = await open();
    type(input('partener'), '9');
    changeReads({ [RFQ]: rfq(9) });
    await rereadAll(client);
    await expectClean();
    changeReads({ [RFQ]: rfq(3) });
    await rereadAll(client);
    expect(input('partener').value).toBe('');
  });

  it.each(['purch.rfq.act.excel', 'purch.rfq.act.pdf'] as const)('%s: descărcarea nu blochează ecranul și nu recitește', async (name) => {
    const { gate, open: answer } = held();
    downloadFile.mockReturnValue(gate);
    const read = vi.fn(() => rfq(3));
    show(<RfqPage />, { [RFQ]: read });
    const button = await screen.findByRole<HTMLButtonElement>('button', { name: t(name) });
    const reads = read.mock.calls.length;
    fireEvent.click(button);
    await waitFor(() => expect(button.disabled).toBe(true));
    expect(screenLock.isLocked()).toBe(false);
    expect(screen.getByRole<HTMLButtonElement>('button', { name: t('purch.rfq.act.send') }).disabled).toBe(false);
    await answer();
    await waitFor(() => expect(button.disabled).toBe(false));
    expect(downloadFile).toHaveBeenCalledOnce();
    expect(read).toHaveBeenCalledTimes(reads);
  });

  it('eroarea descărcării dispare la acțiunea următoare', async () => {
    downloadFile.mockRejectedValue(new Error('Fișierul nu s-a putut face.'));
    await open();
    press('purch.rfq.act.pdf');
    expect(await screen.findByText('Fișierul nu s-a putut face.')).toBeInTheDocument();
    press('purch.rfq.act.send');
    await waitFor(() => expect(screen.queryByText('Fișierul nu s-a putut face.')).toBeNull());
  });
});

describe('importul ofertei', () => {
  const replace = () => screen.getByRole<HTMLInputElement>('checkbox', { name: t('purch.quote.replace') });
  const choose = () => fireEvent.change(document.querySelector('input[type=file]') as HTMLElement, { target: { files: [new File(['x'], 'oferta.xlsx')] } });

  it('bifa e păzită până la import, care deschide oferta', async () => {
    const { router } = show(<QuotationsPage />, {});
    await screen.findByText(t('purch.quote.empty'));
    fireEvent.click(replace());
    await expectSaveCycle(() => void choose());
    expect(lastBody()).toMatchObject({ replaceActive: true });
    await waitFor(() => expect(router.state.location.pathname).toBe('/achizitii/oferte/900'));
    noQuestion();
  });

  it('fișierul ales se golește din câmp, ca același fișier să poată fi ales din nou', async () => {
    show(<QuotationsPage />, {});
    await screen.findByText(t('purch.quote.empty'));
    const cleared = vi.spyOn(document.querySelector('input[type=file]') as HTMLInputElement, 'value', 'set');
    choose();
    expect(cleared).toHaveBeenCalledWith('');
    await waitFor(() => expect(sent()).toHaveLength(1));
  });

  it('trimiterea cererii nu întreabă de bifa importului', async () => {
    const { router } = show(<RfqPage />, { [RFQ]: rfq(3) });
    fireEvent.click(await screen.findByRole('checkbox', { name: t('purch.quote.replace') }));
    await expectDirty();
    press('purch.rfq.act.send');
    noQuestion();
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(replace().checked).toBe(true);
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
  });
});

it('lista de prețuri făcută din ofertă se deschide după salvare; la refuz se rămâne pe ofertă', async () => {
  vi.stubGlobal(
    'prompt',
    vi.fn(() => 'LP1'),
  );
  const header = { id: 5, number: 'OF-5', partnerName: 'Furnizor', version: 1, status: 5, quoteDate: '2026-12-01', validUntil: '2027-12-31' };
  const { router } = show(<QuotationPage />, {
    '/api/purchasing/quotations/{id}': { header: { ...header, currencyCode: 'RON', freightAmount: '0' }, lines: [] },
  });
  await screen.findByRole('button', { name: t('purch.quote.act.priceList') });
  failWrites(true);
  press('purch.quote.act.priceList');
  expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  expect(router.state.location.pathname).toBe('/fisa/5');
  failWrites(false);
  press('purch.quote.act.priceList');
  await waitFor(() => expect(router.state.location.search).toBe('?lista=900'));
});

// ── Compararea ofertelor ─────────────────────────────────────────────────────

describe('compararea ofertelor', () => {
  const COMPARISON = '/api/purchasing/rfqs/{id}/comparison';
  const AWARD = '/api/purchasing/rfqs/{id}/award';
  const candidate = (id: number, awardedQty = '0', awardReason: string | null = null) => ({
    quotationLineId: id,
    quotationId: id % 10,
    comparablePriceRon: String(id),
    isBest: id % 10 === 1,
    isExpired: false,
    isAlternative: false,
    score: null,
    awardedQty,
    awardReason,
  });
  /** `picked`: oferta atribuită (1 sau 2; 0 = niciuna) pe fiecare linie a cererii; `reasonOf`: motivul primei linii; `best`: cea mai bună ofertă. */
  const comparison = (picked: readonly [number, number], awardedValueRon = '100', reasonOf: string | null = null, best = 1) => ({
    rfqId: 5,
    number: 'CO-5',
    basis: 1,
    awardedValueRon,
    incumbentValueRon: null,
    suppliers: [1, 2].map((q) => ({
      quotationId: q,
      partnerName: `F${String(q)}`,
      number: `OF${String(q)}`,
      currencyCode: 'RON',
      rate: '1',
      isExpired: false,
    })),
    lines: [10, 20].map((id, i) => ({
      rfqLineId: id,
      lineNumber: i + 1,
      label: `Articol ${String(i + 1)}`,
      qty: '5',
      quotesReceived: 2,
      bestQuotationLineId: id + best,
      candidates: [1, 2].map((q) => (picked[i] === q ? candidate(id + q, '5', i === 0 ? reasonOf : null) : candidate(id + q))),
    })),
  });
  const open = async (status = 5, first: unknown = comparison([1, 1]), award: unknown = comparison([2, 1], '222')) => {
    const answers = { [COMPARISON]: first, [AWARD]: award };
    const view = show(<QuotationComparisonPage />, { [RFQ]: rfq(status) }, answers);
    await screen.findByRole('button', { name: t('purch.cmp.act.save') });
    if (status === 5) await screen.findByRole('button', { name: t('purch.cmp.act.orders') });
    await expectClean();
    return view;
  };
  const radios = () => screen.getAllByRole<HTMLInputElement>('radio');
  const picked = () => radios().map((r) => r.checked);
  const reason = (index = 0) => input(t('purch.cmp.reason'), index);
  const awards = () => (lastBody().awards as readonly { rfqLineId: number; quotationLineId: number; reason: string | null }[]) ?? [];

  it('alegerea și motivul sunt păzite până la salvare; generarea comenzilor întreabă de ele', async () => {
    await open();
    fireEvent.click(radios()[1] as HTMLElement);
    type(reason(), 'termen mai scurt');
    await expectDirty();
    press('purch.cmp.act.orders');
    await answerLeave(false);
    expect(sent()).toEqual([]);
    expect(picked()).toEqual([false, true, true, false]);
    await expectSaveCycle(() => press('purch.cmp.act.save'));
    expect(awards()).toEqual([
      { rfqLineId: 10, quotationLineId: 12, qty: '5', reason: 'termen mai scurt' },
      { rfqLineId: 20, quotationLineId: 21, qty: '5', reason: null },
    ]);
  });

  it('„Renunț” la generarea comenzilor revine la atribuirea salvată', async () => {
    await open();
    fireEvent.click(radios()[1] as HTMLElement);
    await expectDirty();
    press('purch.cmp.act.orders');
    await answerLeave(true);
    await waitFor(() => expect(sent().map((w) => w.call)).toEqual(['POST /api/purchasing/rfqs/{id}/orders']));
    expect(picked()).toEqual([true, false, true, false]);
    await settle();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('mulțumirea către furnizori e păzită și se golește la salvare', async () => {
    await open(3);
    const thank = () => screen.getByRole<HTMLInputElement>('checkbox', { name: t('purch.cmp.thankRejected') });
    fireEvent.click(thank());
    await expectSaveCycle(() => press('purch.cmp.act.save'));
    expect(lastBody()).toMatchObject({ thankRejectedSuppliers: true });
    expect(thank().checked).toBe(false);
  });

  it('recalcularea eșuată păstrează alegerile și arată eroarea', async () => {
    let fails = false;
    await open(5, () => (fails ? down() : comparison([1, 1])));
    fails = true;
    fireEvent.click(radios()[1] as HTMLElement);
    expect(await screen.findByRole('button', { name: t('app.retry') })).toBeInTheDocument();
    expect(picked()).toEqual([false, true, true, false]);
    await expectDirty();
  });

  it('salvare reușită cu recitirea eșuată: atribuirea și totalul sunt cele salvate, iar următoarea alegere pleacă de la ele', async () => {
    let fails = false;
    await open(5, () => (fails ? down() : comparison([1, 1])));
    fireEvent.click(radios()[1] as HTMLElement);
    await settle();
    fails = true;
    press('purch.cmp.act.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    expect(picked()).toEqual([false, true, true, false]);
    expect(screen.getByText('222,00')).toBeInTheDocument();
    fireEvent.click(radios()[3] as HTMLElement);
    await expectDirty();
    press('purch.cmp.act.save');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(awards().map((a) => a.quotationLineId)).toEqual([12, 22]);
  });

  it('aceeași linie atribuită altfel de un coleg oprește salvarea', async () => {
    let answer = comparison([1, 1]);
    const { client } = await open(5, () => answer);
    type(reason(), 'termen mai scurt');
    answer = comparison([2, 1]);
    await rereadAll(client);
    press('purch.cmp.act.save');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
  });

  it('motivul salvat se vede la redeschidere și pleacă din nou la salvare; linia reatribuită apoi de un coleg oprește salvarea', async () => {
    let answer = comparison([2, 1], '100', 'termen mai scurt');
    const { client } = await open(5, () => answer, comparison([2, 1], '222', 'plată la 60 de zile'));
    expect(reason().value).toBe('termen mai scurt');
    fireEvent.click(radios()[3] as HTMLElement);
    fireEvent.click(radios()[2] as HTMLElement);
    await expectClean();
    type(reason(), 'plată la 60 de zile');
    answer = comparison([2, 1], '222', 'plată la 60 de zile');
    press('purch.cmp.act.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(awards().map((a) => a.reason)).toEqual(['plată la 60 de zile', null]);
    await expectClean();
    type(reason(), 'alt motiv');
    answer = comparison([1, 1]);
    await rereadAll(client);
    press('purch.cmp.act.save');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toHaveLength(1);
  });

  it('cerere neatribuită: propunerea se schimbă cu oferta nouă, fără să oprească alegerea făcută; propunerea aleasă la loc nu e o modificare', async () => {
    let answer = comparison([0, 0]);
    const { client } = await open(3, () => answer);
    expect(picked()).toEqual([true, false, true, false]);
    fireEvent.click(radios()[1] as HTMLElement);
    await expectDirty();
    fireEvent.click(radios()[0] as HTMLElement);
    await expectClean();
    type(reason(), 'o singură livrare');
    answer = comparison([0, 0], '100', null, 2);
    await rereadAll(client);
    expect(picked()).toEqual([true, false, false, true]);
    press('purch.cmp.act.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(awards()).toEqual([
      { rfqLineId: 10, quotationLineId: 11, qty: '5', reason: 'o singură livrare' },
      { rfqLineId: 20, quotationLineId: 22, qty: '5', reason: null },
    ]);
  });

  it('cerere neatribuită: linia aleasă aici și atribuită între timp de un coleg oprește salvarea', async () => {
    let answer = comparison([0, 0]);
    const { client } = await open(3, () => answer);
    fireEvent.click(radios()[1] as HTMLElement);
    answer = comparison([1, 1]);
    await rereadAll(client);
    press('purch.cmp.act.save');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
  });

  it('un coleg schimbă atribuirea: linia neatinsă o ia pe a lui; cererea anulată nu mai păstrează alegerile', async () => {
    let answer = comparison([1, 1]);
    const { client } = await open(5, () => answer);
    fireEvent.click(radios()[1] as HTMLElement);
    await expectDirty();
    answer = comparison([1, 2]);
    await rereadAll(client);
    expect(picked()).toEqual([false, true, false, true]);
    changeReads({ [RFQ]: rfq(9) });
    await rereadAll(client);
    await expectClean();
    expect(picked()).toEqual([true, false, false, true]);
    expect(radios().every((r) => r.disabled)).toBe(true);
    expect(screen.getByRole('button', { name: t('purch.cmp.act.save') })).toBeDisabled();
  });
});

// ── Regulile de aprobare ─────────────────────────────────────────────────────

describe('regulile de aprobare', () => {
  const RULES = '/api/purchasing/approval-rules';
  const rule = (thresholdRon: string) => ({
    id: 1,
    level: 1,
    thresholdRon,
    basis: 1,
    costCenterId: null,
    approverKind: 1,
    approverRoleId: 4,
    minApprovers: 1,
    users: [],
  });
  const open = async (answer: unknown = [rule('100')]) => {
    const view = show(<ApprovalRulesPage />, { [RULES]: answer, '/api/purchasing/approval-rules/approvers': { roles: [{ id: 4, name: 'Șef' }], users: [] } });
    await screen.findByRole('button', { name: t('purch.rules.save') });
    await expectClean();
    return view;
  };
  const threshold = () => input(t('purch.rules.threshold'));
  const tab = (key: TextKey) => fireEvent.click(within(document.querySelector('.head') as HTMLElement).getByRole('button', { name: t(key) }));

  it('pragul scris e păzit până la salvare; alt tip de document întreabă, același tip nu', async () => {
    await open();
    expect(screen.getByRole('button', { name: t('purch.rules.save') })).toBeDisabled();
    type(threshold(), '250');
    tab('purch.rules.requests');
    noQuestion();
    tab('purch.rules.orders');
    await answerLeave(false);
    expect(threshold().value).toBe('250');
    await expectSaveCycle(() => press('purch.rules.save'));
    expect(lastBody()).toMatchObject({ documentType: 'PurchaseRequest', rules: [{ level: 1, thresholdRon: '250' }] });
    type(threshold(), '300');
    await expectDirty();
    tab('purch.rules.orders');
    await answerLeave(true);
    await waitFor(() => expect(threshold().value).toBe('100'));
    await expectClean();
  });

  it('regula adăugată și cea eliminată sunt modificări', async () => {
    await open();
    press('purch.rules.add');
    await expectDirty();
    press('purch.rules.remove', 1);
    await expectClean();
    press('purch.rules.remove');
    await expectDirty();
  });

  it('salvare reușită cu recitirea eșuată: pragul salvat rămâne, iar ce se scrie apoi nu se pierde la recitire', async () => {
    const { client } = await open();
    type(threshold(), '250');
    changeReads({ [RULES]: down });
    press('purch.rules.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    expect(threshold().value).toBe('250');
    type(threshold(), '300');
    await expectDirty();
    changeReads({ [RULES]: [rule('250.0000')] });
    await rereadAll(client);
    expect(threshold().value).toBe('300');
    press('purch.rules.save');
    await waitFor(() => expect(sent()).toHaveLength(2));
    expect(lastBody()).toMatchObject({ rules: [{ thresholdRon: '300' }] });
  });

  it('regulile schimbate și de un coleg nu se trimit: salvarea ar șterge ce a adăugat el', async () => {
    const { client } = await open();
    type(threshold(), '250');
    changeReads({ [RULES]: [rule('100'), { ...rule('900'), id: 2, level: 2 }] });
    await rereadAll(client);
    press('purch.rules.save');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toEqual([]);
    expect(threshold().value).toBe('250');
  });

  it.each([
    ['recitirea de după salvare a eșuat', down, '250', [rule('250.0000'), { ...rule('900'), id: 2, level: 2 }]],
    ['salvarea nu a schimbat valoarea citită', [rule('100')], '100.0', [rule('100'), { ...rule('900'), id: 2, level: 2 }]],
    ['recitirea a eșuat, iar colegul a pus la loc valoarea dinainte', down, '250', [rule('100')]],
  ] as const)('ce schimbă un coleg după propria salvare nu se șterge: %s', async (_, reread, written, colleague) => {
    const { client } = await open();
    type(threshold(), written);
    changeReads({ [RULES]: reread });
    press('purch.rules.save');
    await waitFor(() => expect(sent()).toHaveLength(1));
    await expectClean();
    type(threshold(), '300');
    changeReads({ [RULES]: colleague });
    await rereadAll(client);
    press('purch.rules.save');
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(sent()).toHaveLength(1);
  });

  it('regulile neatinse iau modificarea colegului', async () => {
    const { client } = await open();
    changeReads({ [RULES]: [rule('700')] });
    await rereadAll(client);
    expect(threshold().value).toBe('700');
    await expectClean();
  });

  it('fără regulile citite nu se poate adăuga sau salva nimic: salvarea ar șterge setul necitit', async () => {
    show(<ApprovalRulesPage />, { [RULES]: down });
    expect(await screen.findByRole('button', { name: t('app.retry') })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('purch.rules.save') })).toBeNull();
    expect(screen.queryByRole('button', { name: t('purch.rules.add') })).toBeNull();
  });
});

describe('prima citire eșuată se vede', () => {
  it.each([
    ['lista necesarelor', <PurchaseNeedsPage key="n" />, { '/api/purchasing/needs': down }, 1],
    ['gestiunile calculului', <PurchaseNeedsPage key="g" />, { '/api/inventory/warehouses': down }, 1],
    ['ofertele cererii', <RfqPage key="o" />, { [RFQ]: rfq(3), '/api/purchasing/quotations': down }, 1],
  ] as const)('%s', async (_, element, reads, count) => {
    show(element, reads);
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('app.retry') })).toHaveLength(count));
  });
});

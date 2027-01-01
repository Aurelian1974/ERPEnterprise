import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, failWrites, showScreen, writes } from '../testing/formHarness';
import { InboxPage } from './InvoicePages';

// Articolul nou creat din linia e-Facturii (R314): fișa precompletată, apoi potrivirea trimisă imediat după salvare.

const { notify } = vi.hoisted(() => ({ notify: vi.fn() }));
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('react-router', async (original) => {
  const router = await original<typeof import('react-router')>();
  return { ...router, useOutletContext: () => ({ ...router.useOutletContext<object>(), companies: [] }) };
});
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('../items/CnCodePicker', () => ({ CnCodePicker: () => null }));
vi.mock('../inventory/LotPickers', () => ({
  VariantPicker: ({ value }: { readonly value?: { readonly label: string } }) => <output aria-label="varianta">{value?.label ?? ''}</output>,
}));

afterEach(() => {
  unsavedChanges.clear();
  notify.mockClear();
});

const ITEMS = '/api/core/items';
const MATCH = '/api/purchasing/inbox/{id}/lines/match';
const lookups = {
  vatRates: [
    { id: 1, code: 'S21', name: 'Standard', percent: '21.00', category: 'S', validFrom: '2025-08-01', validTo: null },
    { id: 3, code: 'R11', name: 'Redusă', percent: '11.00', category: 'S', validFrom: '2025-08-01', validTo: null },
  ],
  units: [
    { id: 1, code: 'buc', name: 'bucată', uneceCode: 'H87', isActive: true },
    { id: 2, code: 'bax', name: 'bax', uneceCode: 'XBX', isActive: true },
    { id: 4, code: 'kg', name: 'kilogram', uneceCode: 'KGM', isActive: true },
  ],
  uomSets: [
    { id: 1, code: 'BUC', name: 'Bucăți', isActive: true, lines: [{ uomId: 1, factorToBase: '1', isBase: true }] },
    { id: 2, code: 'KG', name: 'Kilograme', isActive: true, lines: [{ uomId: 4, factorToBase: '1', isBase: true }] },
  ],
  groups: [],
  properties: [],
  options: [],
  users: [],
};
const line = (id: number, patch: object = {}) => ({
  id,
  lineNo: id,
  name: `Brânză ${String(id)}`,
  sellerItemCode: null,
  gtin: '5941234500018',
  uneceCode: 'KGM',
  qty: '2',
  unitPrice: '10',
  vatCategory: 'S',
  vatRatePct: '11',
  vatExemptionReasonCode: null,
  vatExemptionReason: null,
  vatRateKnown: true,
  itemVatRatePct: null,
  itemVariantId: null,
  confidence: 0,
  sourceNumber: null,
  costCenterCode: null,
  projectCode: null,
  uomId: null,
  ...patch,
});
const newItem = { id: 90, code: 'A-90', name: 'Brânză', uomSetId: 2, baseUomId: 4, uoms: [], isStockable: true };
const show = async ({
  lines = [line(1)],
  created = {},
  answers = {},
  permissions = ['Core.Item.Manage'],
}: {
  readonly lines?: readonly object[];
  readonly created?: object;
  readonly answers?: Readonly<Record<string, unknown>>;
  readonly permissions?: readonly string[];
} = {}) => {
  const header = { id: 1, spvIndexNo: 'S1', invoiceNo: 'F-1', issueDate: '2026-12-20', supplierName: 'Furnizor', partnerId: 3, status: 2, invoiceId: null };
  showScreen(<InboxPage />, {
    reads: {
      '/api/core/me': { companyId: 1, userId: 1, modules: ['Purchasing'], permissions: ['Purch.Inbox.Process', ...permissions] },
      '/api/purchasing/inbox': [],
      '/api/purchasing/inbox/{id}': { header, orderReference: null, despatchReference: null, statusReason: null, rememberMatches: true, lines },
      '/api/core/items/lookups': lookups,
      [ITEMS]: { items: [], total: 0 },
      '/api/core/items/{id}': typeof created === 'function' ? created : { ...newItem, ...created },
      '/api/core/items/{id}/variants': { variants: [{ id: 91, itemId: 90 }], slots: [], allowed: [] },
    },
    writes: { [ITEMS]: { id: 90, rowVersion: 'V1' }, [MATCH]: {}, ...answers },
    path: '/achizitii/facturi/inbox',
    at: '/achizitii/facturi/inbox?element=1',
  });
  for (const box of (await screen.findAllByRole('checkbox', { name: /Alege linia/ })).slice(0, lines.length)) fireEvent.click(box);
};
const press = (key: TextKey, scope?: HTMLElement) => fireEvent.click((scope === undefined ? screen : within(scope)).getByRole('button', { name: t(key) }));
const openNew = async () => {
  press('item.new');
  return screen.findByRole('form', { name: t('item.newTitle') });
};
const field = (form: HTMLElement, key: TextKey) => within(form).getByLabelText(t(key));
const save = async (form: HTMLElement) => {
  await act(async () => {
    press('common.save', form);
    await Promise.resolve();
  });
};
const chosen = () => screen.getByLabelText('varianta').textContent;
const bodies = () => writes.map((w) => [w.call, w.body as Record<string, unknown>] as const);

describe('articolul nou din linia e-Facturii', () => {
  it('fișa vine completată din linie, iar după salvare linia se potrivește singură cu articolul', async () => {
    await show();
    const form = await openNew();
    await expectClean();
    expect(field(form, 'item.field.name')).toHaveValue('Brânză 1');
    expect(field(form, 'item.field.barcode')).toHaveValue('5941234500018');
    expect(field(form, 'item.field.vat')).toHaveValue('3');
    expect(field(form, 'item.field.uomSet')).toHaveValue('2');
    expect(screen.queryByRole('button', { name: t('purch.inbox.match.act') })).toBeNull();
    await save(form);
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('purch.inbox.match.done')));
    expect(bodies()).toEqual([
      [`POST ${ITEMS}`, expect.objectContaining({ id: null, name: 'Brânză 1', barcode: '5941234500018', defaultVatRateId: 3, uomSetId: 2 })],
      [`POST ${MATCH}`, expect.objectContaining({ itemId: 1, lineIds: [1], itemVariantId: 91, uomId: 4, remember: true })],
    ]);
    await waitFor(() => expect(screen.queryByLabelText('varianta')).toBeNull());
    await expectClean();
  });

  it('codul de bare folosit la alt articol se arată pe câmpul lui, fără potrivire', async () => {
    await show({
      answers: {
        [ITEMS]: () => {
          throw new ApiError(409, { detail: 'Codul de bare e folosit la alt articol.', code: 'CORE_ITEM_DUPLICATE_BARCODE' });
        },
      },
    });
    const form = await openNew();
    await save(form);
    await waitFor(() => expect(field(form, 'item.field.barcode')).toBeInvalid());
    expect(writes.map((w) => w.call)).toEqual([`POST ${ITEMS}`]);
    expect(within(form).queryByText('Codul de bare e folosit la alt articol.')).toBeNull();
  });

  it('cu altă unitate decât cea de pe linie, marfa rămâne aleasă și așteaptă confirmarea UM-ului', async () => {
    await show({ lines: [line(1, { uneceCode: 'XBX' })] });
    await save(await openNew());
    expect(await screen.findByText(t('purch.inbox.match.checkUom', { unit: 'XBX' }))).toBeInTheDocument();
    expect(writes.map((w) => w.call)).toEqual([`POST ${ITEMS}`]);
    expect(chosen()).toBe('A-90 · Brânză');
    await expectDirty();
    press('purch.inbox.match.act');
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${MATCH}`, body: { itemVariantId: 91, uomId: 4 } }));
  });

  it('marfa din linii în unități diferite așteaptă alegerea UM-ului, cu motivul ei', async () => {
    await show({ lines: [line(1), line(2, { uneceCode: 'XBX' })] });
    await save(await openNew());
    expect(await screen.findByText(t('purch.inbox.match.err.mixedUom'))).toBeInTheDocument();
    expect(writes.map((w) => w.call)).toEqual([`POST ${ITEMS}`]);
  });

  it('unitatea pe care furnizorul o folosește altfel: marfa nu intră la bucată în locul baxului, nici când potrivirea nu se ține minte', async () => {
    await show({ lines: [line(1, { uneceCode: 'KGM', supplierUomId: 2 })] });
    fireEvent.click(screen.getByLabelText(t('purch.inbox.match.remember')));
    await save(await openNew());
    expect(await screen.findByText(t('purch.inbox.match.checkUom', { unit: 'KGM = bax' }))).toBeInTheDocument();
    expect(bodies()).toEqual([[`POST ${ITEMS}`, expect.objectContaining({ barcode: null })]]);
  });

  it('articolul nou care are unitatea din corespondența furnizorului se potrivește imediat în ea', async () => {
    await show({ lines: [line(1, { uneceCode: 'KGM', supplierUomId: 2 })], created: { uoms: [{ uomId: 2 }] } });
    await save(await openNew());
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${MATCH}`, body: { itemVariantId: 91, uomId: 2 } }));
  });

  it('serviciul în altă unitate se potrivește imediat, pe UM-ul lui de bază', async () => {
    await show({ lines: [line(1, { uneceCode: 'MON' }), line(2, { uneceCode: 'XBX' })], created: { isStockable: false } });
    await save(await openNew());
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${MATCH}`, body: { lineIds: [1, 2], itemVariantId: 91, uomId: 4 } }));
  });

  it('potrivirea refuzată lasă articolul nou ales, cu motivul', async () => {
    await show({
      answers: {
        [MATCH]: () => {
          throw new ApiError(409, { detail: 'Potrivirea nu se poate ține minte.' });
        },
      },
    });
    await save(await openNew());
    expect(await screen.findByText('Potrivirea nu se poate ține minte.')).toBeInTheDocument();
    expect(chosen()).toBe('A-90 · Brânză');
    expect(screen.queryByRole('form', { name: t('item.newTitle') })).toBeNull();
  });

  it('articolul nesalvat rămâne în fișă; „Anulează” o închide și lasă potrivirea cum era', async () => {
    await show();
    fireEvent.click(screen.getByLabelText(t('purch.inbox.match.remember')));
    const form = await openNew();
    fireEvent.change(field(form, 'item.field.name'), { target: { value: 'Telemea' } });
    failWrites(true);
    await save(form);
    expect(await within(form).findByText('Refuzat de server.')).toBeInTheDocument();
    expect(field(form, 'item.field.name')).toHaveValue('Telemea');
    failWrites(false);
    press('common.cancel', form);
    await waitFor(() => expect(screen.queryByRole('form', { name: t('item.newTitle') })).toBeNull());
    expect(screen.getByLabelText(t('purch.inbox.match.remember'))).not.toBeChecked();
    expect(chosen()).toBe('');
  });

  it('debifarea ultimei linii întreabă și de ce e scris în fișa articolului nou', async () => {
    await show();
    const form = await openNew();
    fireEvent.change(field(form, 'item.field.name'), { target: { value: 'Telemea' } });
    await expectDirty();
    const box = screen.getByRole('checkbox', { name: /Alege linia/ });
    fireEvent.click(box);
    await answerLeave(false);
    expect(field(form, 'item.field.name')).toHaveValue('Telemea');
    fireEvent.click(box);
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByRole('form', { name: t('item.newTitle') })).toBeNull());
    expect(writes).toEqual([]);
  });

  it('articolul creat, dar necitit, nu se mai creează o dată: se reia numai citirea lui, apoi potrivirea', async () => {
    await show({
      created: () => {
        throw new ApiError(503, { detail: 'Serverul nu răspunde.' });
      },
    });
    await save(await openNew());
    expect(await screen.findByText(t('purch.inbox.match.unread', { reason: 'Serverul nu răspunde.' }))).toBeInTheDocument();
    expect(screen.queryByText(t('common.notSaved'))).toBeNull();
    expect(screen.queryByRole('button', { name: t('item.new') })).toBeNull();
    expect(screen.getByRole('button', { name: t('purch.inbox.match.act') })).toBeEnabled();
    changeReads({ '/api/core/items/{id}': newItem });
    press('app.retry');
    await waitFor(() => expect(notify).toHaveBeenCalledWith(t('purch.inbox.match.done')));
    expect(bodies()).toEqual([
      [`POST ${ITEMS}`, expect.objectContaining({ name: 'Brânză 1' })],
      [`POST ${MATCH}`, expect.objectContaining({ lineIds: [1], itemVariantId: 91, uomId: 4 })],
    ]);
  });

  it('articolul creat, dar necitit, nu se pierde fără întrebare: debifarea liniei și „Reia potrivirea” o pun', async () => {
    await show({
      created: () => {
        throw new ApiError(503, { detail: 'Serverul nu răspunde.' });
      },
    });
    await save(await openNew());
    const unread = t('purch.inbox.match.unread', { reason: 'Serverul nu răspunde.' });
    expect(await screen.findByText(unread)).toBeInTheDocument();
    await expectDirty();
    fireEvent.click(screen.getByRole('checkbox', { name: /Alege linia/ }));
    await answerLeave(false);
    press('purch.inbox.act.refresh');
    await answerLeave(false);
    expect(screen.getByText(unread)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('item.new') })).toBeNull();
    expect(writes.map((w) => w.call)).toEqual([`POST ${ITEMS}`]);
  });

  it('tiparul gol și altă unitate de măsură se spun amândouă, iar potrivirea așteaptă', async () => {
    await show({ lines: [line(1, { uneceCode: 'XBX' })], permissions: ['Core.Item.Manage', 'Purch.SupplierItem.Manage'] });
    fireEvent.change(screen.getByLabelText(t('purch.inbox.match.how')), { target: { value: 'pattern' } });
    fireEvent.change(screen.getByLabelText(t('purch.cat.rule.pattern')), { target: { value: '' } });
    await save(await openNew());
    expect(await screen.findByText(t('purch.inbox.match.checkUom', { unit: 'XBX' }))).toBeInTheDocument();
    expect(screen.getByText(t('purch.inbox.match.err.pattern'))).toBeInTheDocument();
    expect(writes.map((w) => w.call)).toEqual([`POST ${ITEMS}`]);
  });

  it('focusul trece pe fișa deschisă, iar după „Anulează” revine la butonul ei', async () => {
    await show();
    const form = await openNew();
    expect(screen.getByRole('region', { name: t('item.newTitle') })).toHaveFocus();
    press('common.cancel', form);
    await waitFor(() => expect(screen.getByRole('button', { name: t('item.new') })).toHaveFocus());
  });

  it('fără dreptul de a scrie articole butonul lipsește', async () => {
    await show({ permissions: [] });
    expect(screen.getByRole('button', { name: t('purch.inbox.match.act') })).toBeEnabled();
    expect(screen.queryByRole('button', { name: t('item.new') })).toBeNull();
  });
});

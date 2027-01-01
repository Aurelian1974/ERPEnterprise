import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectSaveCycle,
  noQuestion,
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { ReturnSettingsTab } from './ReturnSettingsTab';
import { NewReturnPage, ReturnPage } from './ReturnsPages';

// Retururile de la clienți și setările lor nu pierd fără întrebare ce s-a scris în ele (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../purchasing/DocumentTrailPanel', () => ({ DocumentTrailPanel: () => null }));
vi.mock('../inventory/LotPickers', () => ({
  PartnerPicker: () => null,
  VariantPicker: ({ onChange }: { onChange: (v: { id: number; label: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 3, label: 'Articol 3' })}>
      alege articolul
    </button>
  ),
  WarehouseSelect: ({ value, onChange, label }: { value: number | undefined; onChange: (id: number) => void; label?: string }) => (
    <input aria-label={label} value={value ?? ''} onChange={(e) => onChange(Number(e.target.value))} />
  ),
}));

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const label = (name: string | RegExp) => screen.getByLabelText(name);
const calls = () => writes.map((w) => w.call);
const unreachable = () => {
  throw new Error('Fără rețea');
};
const reasons = { '/api/sales/nomenclatures/{kind}': [{ id: 31, code: 'DEF', name: 'Defect', isActive: true, reasonKind: 3 }] };
const answers = { '/api/sales/returns': { id: 900, warnings: [] } };

describe('returul nou din aviz', () => {
  const note = (id: number) => ({
    header: { id, number: `AV-${String(id)}`, partnerId: 7, partnerName: 'Client 7' },
    lines: [{ id: id * 10, lineNo: 1, variantCode: 'ART', variantName: 'Articol', uomCode: 'BUC', qtyBase: '5', reversedQtyBase: '0', isStockable: true }],
    lots: [],
  });
  const NOTE = '/api/sales/delivery-notes/{id}';
  const byId = (init: unknown) => note((init as { params: { path: { id: number } } }).params.path.id);
  const open = async () => {
    const view = showScreen(<NewReturnPage />, { reads: { [NOTE]: byId, ...reasons }, path: '/nou', at: '/nou?aviz=1', writes: answers });
    await screen.findByRole('option', { name: /DEF/ });
    await expectClean();
    return view;
  };
  const qty = () => label(`${t('sales.ret.col.qty')} ART`);

  it('data și ridicarea de la client sunt și ele modificări', async () => {
    await open();
    fireEvent.click(label(t('sales.ret.requiresPickup')));
    await expectDirty();
    fireEvent.click(label(t('sales.ret.requiresPickup')));
    await expectClean();
    type(label(t('sales.doc.docDate')), '2026-12-01');
    await expectDirty();
  });

  it('ține minte cantitățile până la salvarea reușită', async () => {
    await open();
    type(qty(), '2');
    type(label(new RegExp(t('sales.ret.reason'))), '31');
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('refuzul pe o linie spune numărul ei din coloana „#”: liniile fără stoc nu sunt pe ecran, cele goale nu pleacă (R260)', async () => {
    const [stocked] = note(1).lines;
    const lines = [
      { ...stocked, id: 1, isStockable: false, variantCode: 'SRV' },
      { ...stocked, id: 2, lineNo: 2, variantCode: 'GOL' },
      { ...stocked, id: 3, lineNo: 3 },
    ];
    showScreen(<NewReturnPage />, {
      reads: { [NOTE]: { ...note(1), lines }, ...reasons },
      path: '/nou',
      at: '/nou?aviz=1',
      writes: { '/api/sales/returns': refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea returnată trebuie să fie pozitivă.' }) },
    });
    await screen.findByRole('option', { name: /DEF/ });
    type(qty(), '2');
    type(label(new RegExp(t('sales.ret.reason'))), '31');
    press(t('common.save'));
    expect(await screen.findByText('Linia 3: Cantitatea returnată trebuie să fie pozitivă.')).toBeInTheDocument();
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ deliveryNoteLineId: 3 }] });
  });

  it('alt aviz în adresă întreabă, iar „Renunț” începe un retur gol', async () => {
    const { router } = await open();
    // Avizul 2 e deja citit: fără `key`, formularul ar rămâne montat cu ce era scris pentru avizul 1.
    act(() => void router.navigate('/nou?aviz=2'));
    await screen.findByText(t('sales.ret.newHelp', { note: 'AV-2', customer: 'Client 7' }));
    type(label(t('sales.ret.customerDocRef')), 'REF-2');
    await expectDirty();
    act(() => void router.navigate('/nou?aviz=1'));
    await answerLeave(false);
    expect(label(t('sales.ret.customerDocRef'))).toHaveValue('REF-2');
    act(() => void router.navigate('/nou?aviz=1'));
    await answerLeave(true);
    await screen.findByText(t('sales.ret.newHelp', { note: 'AV-1', customer: 'Client 7' }));
    expect(label(t('sales.ret.customerDocRef'))).toHaveValue('');
    await expectClean();
  });

  it('o recitire eșuată a avizului nu ia formularul', async () => {
    const { client } = await open();
    type(qty(), '2');
    changeReads({ [NOTE]: unreachable });
    await act(() => client.invalidateQueries());
    expect(qty()).toHaveValue('2');
  });
});

describe('returul fără aviz', () => {
  const open = async (at: string) => {
    const view = showScreen(<NewReturnPage />, { reads: reasons, path: '/nou', at, writes: answers });
    await screen.findByRole('option', { name: /DEF/ });
    await expectClean();
    return view;
  };

  it('clientul din adresă nu e o modificare; gestiunea și costul da', async () => {
    await open('/nou?manual=1&client=7&nume=Client');
    press(t('sales.doc.addLine'));
    expect(unsavedChanges.any()).toBe(false);
    type(label(`${t('sales.ret.col.unitCost')} 1`), '3');
    await expectDirty();
    type(label(`${t('sales.ret.col.unitCost')} 1`), '');
    await expectClean();
    type(label(t('sales.ret.warehouse')), '2');
    await expectDirty();
  });

  it('salvarea', async () => {
    await open('/nou?sgr=1&client=7&nume=Client');
    press('alege articolul');
    type(label(`${t('sales.ret.col.qty')} 1`), '2');
    type(label(t('sales.ret.depositWarehouse')), '2');
    type(label(new RegExp(`^${t('sales.ret.reason')} `)), '31');
    await expectSaveCycle(() => press(t('common.save')));
    expect(await screen.findByRole('heading', { name: 'Alt ecran' })).toBeInTheDocument();
    noQuestion();
  });

  it('refuzul pe o linie spune numărul ei din tabel, și când liniile fără articol nu se trimit (R260)', async () => {
    showScreen(<NewReturnPage />, {
      reads: reasons,
      path: '/nou',
      at: '/nou?sgr=1&client=7&nume=Client',
      writes: { '/api/sales/returns': refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea returnată trebuie să fie pozitivă.' }) },
    });
    await screen.findByRole('option', { name: /DEF/ });
    press(t('sales.doc.addLine'));
    fireEvent.click(screen.getAllByRole('button', { name: 'alege articolul' })[1] as HTMLElement);
    type(label(`${t('sales.ret.col.qty')} 2`), '2');
    type(label(t('sales.ret.depositWarehouse')), '2');
    type(label(new RegExp(`^${t('sales.ret.reason')} `)), '31');
    press(t('common.save'));
    expect(await screen.findByText('Linia 2: Cantitatea returnată trebuie să fie pozitivă.')).toBeInTheDocument();
  });

  it('alt client în adresă începe un formular gol', async () => {
    const { router } = await open('/nou?manual=1&client=7');
    type(label(t('sales.ret.warehouse')), '2');
    await expectDirty();
    act(() => void router.navigate('/nou?manual=1&client=8'));
    await answerLeave(true);
    await waitFor(() => expect(label(t('sales.ret.warehouse'))).toHaveValue(''));
    await expectClean();
  });
});

describe('fișa returului', () => {
  const RETURN = '/api/sales/returns/{id}';
  const open = async (status: number, refused: Readonly<Record<string, () => never>> = {}) => {
    const view = showScreen(<ReturnPage />, {
      reads: {
        [RETURN]: {
          header: {
            id: 60,
            number: 'RC-60',
            status,
            partnerName: 'Client 7',
            transactionCode: 'RC',
            docDate: '2026-12-20',
            creditNoteId: null,
            rowVersion: 'A',
          },
          lines: [
            {
              id: 1,
              lineNo: 1,
              variantCode: 'ART',
              variantName: 'Articol',
              uomCode: 'BUC',
              qtyAnnounced: '5',
              qtyReceived: status === 3 ? '5' : '0',
              creditQty: '0',
              uninvoicedQty: '0',
              disposition: 5,
            },
          ],
          lots: [],
        },
        '/api/core/me': {
          companyId: 0,
          permissions: ['Approve', 'Receive', 'Edit', 'Disposition'].map((x) => `Sales.Return.${x}`),
          modules: [],
          companies: [],
        },
      },
      path: '/vanzari/retururi/:id',
      at: '/vanzari/retururi/60',
      writes: {
        [`${RETURN}/receive`]: { id: 60, status: 3, rowVersion: 'NOU' },
        [`${RETURN}/disposition`]: { id: 60, status: 5, creditNoteId: null, rowVersion: 'NOU' },
        ...refused,
      },
    });
    await screen.findByRole('button', { name: t(status === 3 ? 'sales.ret.decide' : 'sales.ret.receive') });
    await expectClean();
    return view;
  };
  const received = () => label(`${t('sales.ret.col.received')} ART`);
  const disposition = () => label(`${t('sales.ret.col.disposition')} ART`);

  it('recepția: cantitatea scrisă rămâne nesalvată până la răspunsul reușit', async () => {
    await open(1);
    type(received(), '4');
    await expectSaveCycle(() => press(t('sales.ret.receive')));
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ lineId: 1, qtyReceived: '4' }] });
    noQuestion();
  });

  const answer = (status: number, header: object = {}, line: object = {}) => ({
    [RETURN]: {
      header: {
        id: 60,
        number: 'RC-60',
        status,
        partnerName: 'Client 7',
        transactionCode: 'RC',
        docDate: '2026-12-20',
        creditNoteId: null,
        rowVersion: 'B',
        ...header,
      },
      lines: [
        {
          id: 1,
          lineNo: 1,
          variantCode: 'ART',
          variantName: 'Articol',
          uomCode: 'BUC',
          qtyAnnounced: '5',
          qtyReceived: '0',
          creditQty: '0',
          uninvoicedQty: '0',
          disposition: 5,
          ...line,
        },
      ],
      lots: [],
    },
  });

  it('recepția refuzată pe o linie spune numărul ei din retur, nu din cererea cu liniile completate (R260)', async () => {
    const { client } = await open(1, { [`${RETURN}/receive`]: refusedRow({ 'lines[0].qtyReceived': 'Linia 1: Cantitatea: cel puțin 0.' }) });
    const one = answer(1)[RETURN];
    const two = { ...one.lines[0], id: 2, lineNo: 3, variantCode: 'ALT' };
    changeReads({ [RETURN]: { ...one, lines: [...one.lines, two] } });
    await rereadAll(client);
    type(label(`${t('sales.ret.col.received')} ALT`), '4');
    press(t('sales.ret.receive'));
    expect(await screen.findByText('Linia 3: Cantitatea: cel puțin 0.')).toBeInTheDocument();
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ lineId: 2, qtyReceived: '4' }] });
  });

  it('după autorizarea nerecitită, cantitatea scrisă rămâne la recitirea reușită și pleacă cu versiunea ei', async () => {
    const { client } = await open(1);
    changeReads({ [RETURN]: unreachable });
    press(t('sales.ret.approve'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    type(received(), '4');
    changeReads(answer(2));
    await rereadAll(client);
    expect(screen.queryByRole('button', { name: t('sales.ret.approve') })).toBeNull();
    expect(received()).toHaveValue('4');
    await expectDirty();
    press(t('sales.ret.receive'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ lines: [{ lineId: 1, qtyReceived: '4' }], rowVersion: 'B' }));
  });

  it('recepția trimisă înaintea recitirii pleacă cu versiunea întoarsă de autorizare', async () => {
    await open(1);
    changeReads({ [RETURN]: unreachable });
    press(t('sales.ret.approve'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    press(t('sales.ret.receive'));
    await waitFor(() => expect(writes.at(-1)).toMatchObject({ call: `POST ${RETURN}/receive`, body: { rowVersion: 'NOU' } }));
  });

  it('după recepție, deciziile apar goale și fără erori, iar recitirea nu lasă modificări nevăzute', async () => {
    const { client } = await open(1);
    type(received(), '4');
    changeReads({ [RETURN]: unreachable });
    press(t('sales.ret.receive'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    type(received(), '3');
    changeReads(answer(3, {}, { qtyReceived: '4' }));
    await rereadAll(client);
    expect(disposition()).toHaveValue('');
    expect(screen.queryByText(t('common.required'))).toBeNull();
    await expectClean();
  });

  it('decizia de calitate', async () => {
    await open(3);
    type(disposition(), '2');
    type(label(`${t('field.notes')} ART`), 'spart');
    await expectSaveCycle(() => press(t('sales.ret.decide')));
    expect(writes.at(-1)?.body).toMatchObject({ lines: [{ lineId: 1, disposition: 2, note: 'spart' }] });
  });

  it('decizia refuzată spune numărul liniei din retur: liniile nerecepționate nu pleacă (R260)', async () => {
    const { client } = await open(3, { [`${RETURN}/disposition`]: refusedRow({ 'lines[0].note': 'Linia 1: Nota: cel mult 300 de caractere.' }) });
    const one = answer(3, {}, { qtyReceived: '5' })[RETURN];
    changeReads({
      [RETURN]: {
        ...one,
        lines: [
          { ...one.lines[0], id: 9, qtyReceived: '0', variantCode: 'GOL' },
          { ...one.lines[0], lineNo: 2 },
        ],
      },
    });
    await rereadAll(client);
    type(disposition(), '2');
    press(t('sales.ret.decide'));
    expect(await screen.findByText('Linia 2: Nota: cel mult 300 de caractere.')).toBeInTheDocument();
  });

  it.each([
    [t('sales.ret.approve'), 'approve'],
    [t('sales.ret.cancel'), 'cancel'],
  ])('„%s” cu cantități nesalvate întreabă întâi', async (button, path) => {
    await open(1);
    type(received(), '4');
    await expectDirty();
    press(button);
    await answerLeave(false);
    expect(calls()).toEqual([]);
    expect(received()).toHaveValue('4');
    press(button);
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST ${RETURN}/${path}`]));
    expect(received()).toHaveValue('');
    await expectClean();
  });

  it('o recitire eșuată nu ia deciziile alese', async () => {
    const { client } = await open(3);
    type(disposition(), '2');
    changeReads({ [RETURN]: unreachable });
    await act(() => client.invalidateQueries());
    expect(disposition()).toHaveValue('2');
    expect(await screen.findByText(t('app.reloadError'))).toBeInTheDocument();
  });
});

describe('setările retururilor', () => {
  const SETTINGS = '/api/sales/return-settings';
  const settings = {
    returnQualityCheck: true,
    autoCreditOnReturn: false,
    creditNoteSeriesId: 14,
    eInvoiceCreditNoteFormat: 381,
    sgrReturnLookbackDays: 30,
    rebateSettlementDay: 5,
    rowVersion: 'A',
  };
  const policy = (id: number) => ({
    id,
    code: `P${String(id)}`,
    name: `Politica ${String(id)}`,
    maxDays: 30,
    requiresApproval: false,
    approvalValidDays: 14,
    restockingFeePct: '0',
    creditMode: 1,
    isDefault: false,
    isActive: true,
    reasonIds: [],
    rowVersion: 'A',
  });
  const user = { permissions: ['Sales.Settings.Manage'] } as unknown as CurrentUser;
  const open = async () => {
    const view = showScreen(<ReturnSettingsTab user={user} />, {
      reads: { [SETTINGS]: settings, '/api/sales/return-policies': [policy(1), policy(2)], ...reasons },
    });
    await screen.findByText(/P1 · Politica 1/);
    await screen.findByRole('heading', { name: t('sales.rcfg.title') });
    return view;
  };
  const card = (title: string) => within(screen.getByRole('heading', { name: title }).closest('section') as HTMLElement);
  const settingsCard = () => card(t('sales.rcfg.title'));
  const policies = () => card(t('sales.rcfg.policies'));
  const days = () => settingsCard().getAllByRole('textbox')[0] as HTMLElement;
  const saveSettings = () => {
    fireEvent.click(settingsCard().getByRole('button', { name: t('common.save') }));
  };
  const editRow = (index: number) => fireEvent.click(policies().getAllByRole('button', { name: t('common.edit') })[index] as HTMLElement);

  it('cardul setărilor: „Anulează”, salvarea și versiunea salvării următoare când recitirea eșuează', async () => {
    await open();
    await expectClean();
    type(days(), '45');
    await expectDirty();
    fireEvent.click(settingsCard().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    expect(days()).toHaveValue('30');
    type(days(), '45');
    changeReads({ [SETTINGS]: unreachable });
    await expectSaveCycle(saveSettings);
    expect(writes.at(-1)?.body).toEqual({ ...settings, sgrReturnLookbackDays: 45 });
    type(days(), '60');
    await expectDirty();
    fireEvent.click(settingsCard().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    expect(days()).toHaveValue('45');
    type(days(), '60');
    await expectDirty();
    saveSettings();
    await expectClean();
    expect(writes.at(-1)?.body).toEqual({ ...settings, sgrReturnLookbackDays: 60, rowVersion: 'NOU' });
  });

  it('politica: alt rând întreabă, salvarea o închide, „Anulează” nu întreabă', async () => {
    await open();
    const name = () => policies().getByLabelText(new RegExp(t('field.name')));
    editRow(0);
    await expectClean();
    type(name(), 'Alt nume');
    await expectDirty();
    editRow(0);
    noQuestion();
    editRow(1);
    await answerLeave(false);
    expect(name()).toHaveValue('Alt nume');
    editRow(1);
    await answerLeave(true);
    await waitFor(() => expect(name()).toHaveValue('Politica 2'));
    await expectClean();
    fireEvent.click(policies().getByRole('checkbox', { name: 'Defect' }));
    await expectSaveCycle(() => {
      fireEvent.click(policies().getByRole('button', { name: t('common.save') }));
    });
    expect(policies().queryByRole('button', { name: t('common.save') })).toBeNull();
    fireEvent.click(policies().getByRole('button', { name: t('sales.rcfg.policy.add') }));
    await expectClean();
    type(name(), 'Nouă');
    await expectDirty();
    fireEvent.click(policies().getByRole('button', { name: t('common.cancel') }));
    await expectClean();
    noQuestion();
  });

  it('salvarea unei politici nu ia ce s-a scris în setări, nici dacă altcineva le-a schimbat', async () => {
    await open();
    type(days(), '45');
    await expectDirty();
    editRow(0);
    noQuestion();
    await waitFor(() => expect(policies().getByRole('button', { name: t('common.save') })).toBeInTheDocument());
    expect(days()).toHaveValue('45');
    changeReads({ [SETTINGS]: { ...settings, rebateSettlementDay: 9, rowVersion: 'B' } });
    fireEvent.click(policies().getByRole('button', { name: t('common.save') }));
    await waitFor(() => expect(policies().queryByRole('button', { name: t('common.save') })).toBeNull());
    expect(days()).toHaveValue('45');
    await expectDirty();
    saveSettings();
    await waitFor(() => expect(writes.at(-1)?.body).toEqual({ ...settings, sgrReturnLookbackDays: 45, rebateSettlementDay: 9, rowVersion: 'B' }));
  });
});

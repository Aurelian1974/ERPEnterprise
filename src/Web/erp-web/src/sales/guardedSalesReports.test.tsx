import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, noQuestion, refusedRow, showScreen, writes } from '../testing/formHarness';
import { DocumentSettingsTab } from './DocumentSettingsTab';
import { OrderImportPage, OrderImportsPage } from './OrderImportPages';
import { ReportSettingsTab } from './ReportSettingsTab';
import { SalesTargetsPage } from './ReportsPages';

// Țintele, importul de comenzi și configurările ofertelor, comenzilor și rapoartelor nu pierd fără întrebare ce s-a scris (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../format/date', async (original) => ({ ...(await original<object>()), todayIso: () => '2026-12-26' }));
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

afterEach(() => unsavedChanges.clear());

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const press = (key: TextKey, index = 0) => {
  const target = screen.getAllByRole('button', { name: t(key) })[index];
  if (target === undefined) throw new Error(t(key));
  fireEvent.click(target);
};
const field = (label: TextKey, exact = true) => screen.getByLabelText<HTMLInputElement>(exact ? t(label) : (text) => text.trim().startsWith(t(label)));
const down = () => {
  throw new Error('Fără rețea');
};
const calls = () => writes.map((w) => w.call);
const permissions = ['Sales.Target.Manage', 'Sales.Settings.Manage', 'Sales.Order.Import', 'Sales.Commission.View', 'Sales.Commission.Manage'];
const user = { companyId: 1, userId: 1, modules: ['Sales'], permissions } as unknown as CurrentUser;

describe('țintele lunii', () => {
  const show = async () => {
    const view = showScreen(<SalesTargetsPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/agents': [{ id: 2, name: 'Ana', isActive: true }],
        '/api/sales/targets': [{ id: 1, dimension: 1, dimensionId: 2, name: 'Ana', measure: 1, targetValue: '100', realized: '50', achievementPct: '50' }],
      },
    });
    await screen.findByRole('option', { name: 'Ana' });
    await screen.findByText(t('sales.an.target.remove'));
    await expectClean();
    return view;
  };
  const target = () => field('sales.an.col.target');
  const day = () => field('sales.an.monthOf');

  it('ținta nouă e păzită până la salvare; ștergerea altei ținte nu o golește', async () => {
    await show();
    type(field('sales.an.dim.1'), '2');
    type(target(), '500');
    press('sales.an.target.remove');
    await waitFor(() => expect(calls()).toEqual(['PUT /api/sales/targets']));
    noQuestion();
    expect(target().value).toBe('500');
    writes.length = 0;
    await expectSaveCycle(() => press('common.save'));
    expect(target().value).toBe('');
  });

  it('ținta refuzată nu dă un număr de rând: se trimite una singură, din formular sau din rândul ei (R260)', async () => {
    showScreen(<SalesTargetsPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/agents': [{ id: 2, name: 'Ana', isActive: true }],
        '/api/sales/targets': [{ id: 1, dimension: 1, dimensionId: 2, name: 'Ana', measure: 1, targetValue: '100', realized: '50', achievementPct: '50' }],
      },
      writes: { '/api/sales/targets': refusedRow({ 'targets[0].targetValue': 'Rândul 1: Valoarea: cel puțin 0.' }) },
    });
    await screen.findByRole('option', { name: 'Ana' });
    type(field('sales.an.dim.1'), '2');
    type(target(), '500');
    press('common.save');
    expect(await screen.findByText('Valoarea: cel puțin 0.')).toBeInTheDocument();
    press('sales.an.target.remove');
    await waitFor(() => expect(calls()).toHaveLength(2));
    expect(await screen.findByText('Valoarea: cel puțin 0.')).toBeInTheDocument();
  });

  it('creșterea pentru generare e păzită separat', async () => {
    await show();
    type(field('sales.an.target.growth'), '12');
    await expectSaveCycle(() => press('sales.an.target.generate'));
    expect(field('sales.an.target.growth').value).toBe('12');
  });

  it('altă lună întreabă; altă zi din aceeași lună, nu', async () => {
    await show();
    type(target(), '500');
    type(field('sales.an.target.growth'), '12');
    type(day(), '2026-12-10');
    noQuestion();
    expect(day().value).toBe('2026-12-10');
    type(day(), '2026-11-10');
    await answerLeave(false);
    expect([day().value, target().value]).toEqual(['2026-12-10', '500']);
    type(day(), '2026-11-10');
    await answerLeave(true);
    await waitFor(() => expect(day().value).toBe('2026-11-10'));
    expect([target().value, field('sales.an.target.growth').value]).toEqual(['', '5']);
    await expectClean();
  });

  it('fără modificări, altă lună nu întreabă și păstrează măsura aleasă la ultima țintă', async () => {
    await show();
    type(field('sales.an.dim.1'), '2');
    type(field('sales.an.col.measure'), '3');
    type(target(), '500');
    await expectSaveCycle(() => press('common.save'));
    type(day(), '2026-11-10');
    noQuestion();
    expect(day().value).toBe('2026-11-10');
    expect(field('sales.an.col.measure').value).toBe('3');
  });
});

describe('importul țintelor', () => {
  it('verificarea făcută pe o lună nu mai e valabilă pe alta, iar fișierul ales rămâne', async () => {
    showScreen(<SalesTargetsPage />, {
      reads: { '/api/core/me': user },
      writes: { '/api/sales/targets/import': { validRows: 2, errorRows: 0, importedRows: 0, errors: [] } },
    });
    const file = await screen.findByLabelText<HTMLInputElement>(t('sales.an.import.file'));
    fireEvent.change(file, { target: { files: [new File(['x'], 'tinte.xlsx')] } });
    const save = (month: string) => screen.getByRole<HTMLButtonElement>('button', { name: t('sales.an.import.save', { month }) });
    expect(save('12.2026').disabled).toBe(true);
    press('sales.an.import.check');
    await waitFor(() => expect(save('12.2026').disabled).toBe(false));
    type(field('sales.an.monthOf'), '2026-12-10');
    expect(save('12.2026').disabled).toBe(false);
    type(field('sales.an.monthOf'), '2026-11-10');
    expect(save('11.2026').disabled).toBe(true);
    press('sales.an.import.check');
    await waitFor(() => expect(save('11.2026').disabled).toBe(false));
  });
});

describe('importul de comenzi', () => {
  const importLine = (id: number, name: string) => ({ id, lineNo: id, name, qty: '1', unitPrice: '5', matchStatus: 3, resolvedAt: null });
  const showImport = async () => {
    showScreen(<OrderImportPage />, {
      reads: {
        '/api/core/me': user,
        '/api/sales/order-imports/{id}': {
          id: 1,
          fileName: 'comenzi.csv',
          format: 2,
          importedAt: '2026-12-20T10:00:00Z',
          importedByName: 'Ana',
          messages: [{ id: 1, messageNo: 1, status: 1, salesOrderId: 8, salesOrderStatus: 1, lines: [importLine(1, 'Prima'), importLine(2, 'A doua')] }],
        },
      },
      path: '/vanzari/import-comenzi/:id',
      at: '/vanzari/import-comenzi/1',
    });
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('sales.imp.resolve') })).toHaveLength(2));
    press('sales.imp.resolve');
    await expectClean();
  };

  it('rezolvarea unei linii: varianta și bifa sunt păzite și rămân când rândul se strânge', async () => {
    await showImport();
    const learn = field('sales.imp.learn');
    fireEvent.click(learn);
    await expectDirty();
    fireEvent.click(learn);
    await expectClean();
    type(screen.getByLabelText('varianta'), '7');
    await expectDirty();
    press('sales.imp.resolve');
    noQuestion();
    expect(screen.queryByLabelText('varianta')).toBeNull();
    expect(unsavedChanges.any()).toBe(true);
    press('sales.imp.resolve');
    expect(screen.getByLabelText<HTMLInputElement>('varianta').value).toBe('7');
    await expectSaveCycle(() => press('sales.imp.apply'));
    expect(screen.queryByLabelText('varianta')).toBeNull();
  });

  it('„Anulează” renunță la alegere fără întrebare, iar „Ignoră” o încheie', async () => {
    await showImport();
    type(screen.getByLabelText('varianta'), '7');
    await expectDirty();
    press('common.cancel');
    noQuestion();
    await expectClean();
    press('sales.imp.resolve');
    expect(screen.getByLabelText<HTMLInputElement>('varianta').value).toBe('');
    type(screen.getByLabelText('varianta'), '7');
    await expectSaveCycle(() => press('sales.imp.ignore'));
  });

  const profile = (id: number) => ({
    id,
    code: `P${String(id)}`,
    name: `Profil ${String(id)}`,
    partnerId: null,
    partnerName: null,
    delimiter: ';',
    hasHeader: true,
    decimalSeparator: ',',
    dateFormat: 'dd.MM.yyyy',
    columnsJson: '{}',
    isActive: true,
    rowVersion: 'V1',
  });
  const name = () => field('sales.imp.col.name', false);

  it('profilul de import: salvarea, alt profil și ascunderea cardului', async () => {
    showScreen(<OrderImportsPage />, {
      reads: { '/api/core/me': user, '/api/sales/order-import-profiles': [profile(1), profile(2)] },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.imp.profiles') }));
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('sales.doc.edit') })).toHaveLength(2));
    press('sales.doc.edit');
    await expectClean();
    type(name(), 'Alt nume');
    await expectSaveCycle(() => press('common.save'));

    press('sales.doc.edit');
    await expectClean();
    type(name(), 'Alt nume');
    press('sales.doc.edit');
    noQuestion();
    expect(name().value).toBe('Alt nume');
    press('sales.doc.edit', 1);
    await answerLeave(false);
    expect(name().value).toBe('Alt nume');
    press('sales.doc.edit', 1);
    await answerLeave(true);
    await waitFor(() => expect(name().value).toBe('Profil 2'));
    await expectClean();

    type(name(), 'Alt nume');
    press('sales.imp.profiles');
    await answerLeave(false);
    expect(name().value).toBe('Alt nume');
    press('sales.imp.profiles');
    await answerLeave(true);
    await waitFor(() => expect(screen.queryByRole('heading', { name: t('sales.imp.profiles') })).toBeNull());
    await expectClean();
  });

  it('prima citire eșuată a profilurilor se vede și se poate relua', async () => {
    showScreen(<OrderImportsPage />, { reads: { '/api/core/me': user, '/api/sales/order-import-profiles': down } });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.imp.profiles') }));
    const card = (await screen.findByRole('heading', { name: t('sales.imp.profiles') })).closest('section');
    if (card === null) throw new Error('cardul');
    expect(await within(card).findByText(/Fără rețea/)).toBeTruthy();
    changeReads({ '/api/sales/order-import-profiles': [profile(1)] });
    fireEvent.click(within(card).getByRole('button', { name: t('app.retry') }));
    expect(await within(card).findByText('Profil 1')).toBeTruthy();
  });

  it('profilul nou gol nu e o modificare, iar „Anulează” îl închide fără întrebare', async () => {
    showScreen(<OrderImportsPage />, { reads: { '/api/core/me': user } });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.imp.profiles') }));
    fireEvent.click(await screen.findByRole('button', { name: t('sales.imp.newProfile') }));
    await expectClean();
    type(name(), 'Nou');
    await expectDirty();
    press('common.cancel');
    noQuestion();
    await expectClean();
  });
});

describe('Configurare › Oferte și comenzi', () => {
  const settings = {
    quoteMaxValidityDays: 90,
    quoteFollowUpDays: 7,
    quoteExpiryReminderDays: 3,
    reservationHorizonDays: 14,
    promiseHorizonDays: 60,
    pickLeadDays: 1,
    reapprovalTolerancePct: '2',
    newCustomerAdvancePct: '30',
    proformaDueDays: 5,
    importPriceTolerancePct: '4',
    quoteSendOnApproval: true,
    orderValueApproval: true,
    autoProformaOnAdvance: true,
    importAutoConfirm: false,
    promiseMode: 1,
    duplicateCustomerRefAction: 1,
    orderConfirmationSendMode: 1,
    rowVersion: 'V1',
  };
  const rule = (id: number) => ({
    id,
    kind: 2,
    appliesTo: 3,
    level: id,
    roleId: id,
    roleCode: `R${String(id)}`,
    roleName: `Rol ${String(id)}`,
    maxNetAmountRon: String(1000 * id),
    maxExtraPaymentDays: 0,
    isActive: true,
    rowVersion: 'V1',
  });
  const show = async () => {
    const view = showScreen(<DocumentSettingsTab user={user} />, {
      reads: { '/api/sales/document-settings': settings, '/api/sales/approval-rules': [rule(1), rule(2)] },
    });
    await waitFor(() => expect(screen.getAllByRole('button', { name: t('sales.doc.edit') })).toHaveLength(2));
    await expectClean();
    return view;
  };
  const amount = () => field('sales.dcfg.maxAmount');
  const validity = () => screen.getByDisplayValue<HTMLInputElement>('90');

  it('setările: după o recitire eșuată, ce se scrie după salvare e tot păzit', async () => {
    const { client } = await show();
    const input = validity();
    type(input, '80');
    changeReads({ '/api/sales/document-settings': down });
    await client.invalidateQueries();
    expect(input.value).toBe('80');
    await expectSaveCycle(() => press('common.save'));
    type(input, '70');
    await expectDirty();
  });

  it('salvarea unei reguli recitește setările schimbate de altcineva fără să ia ce s-a scris în ele', async () => {
    await show();
    type(validity(), '80');
    press('sales.doc.edit');
    type(amount(), '1500');
    changeReads({ '/api/sales/document-settings': { ...settings, proformaDueDays: 9, rowVersion: 'V2' } });
    press('common.save', 1);
    await waitFor(() => expect(screen.queryByLabelText(t('sales.dcfg.maxAmount'))).toBeNull());
    expect(screen.getByDisplayValue('80')).toBeTruthy();
    await expectDirty();
    press('common.save');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ quoteMaxValidityDays: 80, proformaDueDays: 9, rowVersion: 'V2' }));
  });

  it('regula: salvarea, altă regulă și „Anulează”, fără să întrebe de setările de deasupra', async () => {
    await show();
    type(validity(), '80');
    press('sales.doc.edit');
    noQuestion();
    expect(amount().value).toBe('1000');
    type(amount(), '1500');
    press('sales.doc.edit');
    noQuestion();
    expect(amount().value).toBe('1500');
    press('sales.doc.edit', 1);
    await answerLeave(false);
    expect(amount().value).toBe('1500');
    press('sales.doc.edit', 1);
    await answerLeave(true);
    await waitFor(() => expect(amount().value).toBe('2000'));
    press('common.cancel', 1);
    noQuestion();
    expect(screen.queryByLabelText(t('sales.dcfg.maxAmount'))).toBeNull();
    // Renunțarea la regulă nu atinge setările începute.
    await expectDirty();
    expect(screen.getByDisplayValue('80')).toBeTruthy();
    press('common.cancel');
    await expectClean();

    press('sales.doc.edit');
    await expectClean();
    type(amount(), '1500');
    await expectSaveCycle(() => press('common.save', 1));
  });
});

describe('Configurare › Rapoarte și comisioane', () => {
  const settings = {
    serviceCompleteTolerancePct: '1',
    serviceOnTimeLateDays: 0,
    commissionCalcDay: 5,
    inactiveCustomerDays: 90,
    decliningCustomerPct: '30',
    classAPct: '80',
    classBPct: '95',
    rowVersion: 'V1',
  };
  const scheme = (id: number) => ({
    id,
    code: `S${String(id)}`,
    name: `Schema ${String(id)}`,
    basis: 2,
    ratePct: '2',
    targetBonusPct: null,
    lateCollectionDays: 0,
    validFrom: '2026-01-01',
    isActive: true,
    isLocked: false,
    agentCount: 0,
    tiers: [],
    excludedGroups: [],
    rowVersion: 'V1',
  });
  const show = async () => {
    const view = showScreen(<ReportSettingsTab user={user} />, {
      reads: {
        '/api/sales/report-settings': settings,
        '/api/sales/commission-schemes': [scheme(1), scheme(2)],
        '/api/sales/agents': [{ id: 2, name: 'Ana', isActive: true }],
      },
    });
    await screen.findByRole('option', { name: 'Ana' });
    await screen.findByDisplayValue('80');
    await expectClean();
    return view;
  };
  const editor = () => screen.getByRole('group', { name: t('sales.rcfg.edit') });
  const name = () => within(editor()).getByLabelText<HTMLInputElement>(t('sales.rcfg.name'));

  it('setările: după o recitire eșuată, ce se scrie după salvare e tot păzit', async () => {
    const { client } = await show();
    const input = screen.getByDisplayValue<HTMLInputElement>('80');
    type(input, '70');
    changeReads({ '/api/sales/report-settings': down });
    await client.invalidateQueries();
    expect(input.value).toBe('70');
    await expectSaveCycle(() => press('common.save'));
    type(input, '60');
    await expectDirty();
  });

  it('schema de comision: altă schemă întreabă, aceeași nu face nimic; setările și atribuirea rămân', async () => {
    await show();
    type(screen.getByDisplayValue('80'), '70');
    type(field('sales.rcfg.agent'), '2');
    press('sales.rcfg.edit');
    noQuestion();
    type(name(), 'Alt nume');
    press('sales.rcfg.edit');
    noQuestion();
    expect(name().value).toBe('Alt nume');
    press('sales.rcfg.edit', 1);
    await answerLeave(false);
    expect(name().value).toBe('Alt nume');
    press('sales.rcfg.edit', 1);
    await answerLeave(true);
    await waitFor(() => expect(name().value).toBe('Schema 2'));
    expect(screen.getByDisplayValue('70')).toBeTruthy();
    expect(field('sales.rcfg.agent').value).toBe('2');
    type(name(), 'Alt nume');
    press('sales.rcfg.addScheme');
    await answerLeave(true);
    expect(await screen.findByRole('group', { name: t('sales.rcfg.addScheme') })).toBeTruthy();
    press('sales.rcfg.addScheme');
    noQuestion();
  });

  it('schema: salvarea așteaptă ca grupa aleasă să fie adăugată', async () => {
    showScreen(<ReportSettingsTab user={user} />, {
      reads: {
        '/api/sales/report-settings': settings,
        '/api/sales/commission-schemes': [scheme(1)],
        '/api/core/items/lookups': { groups: [{ id: 6, name: 'Servicii', parentId: null }] },
      },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('sales.rcfg.edit') }));
    const save = () => within(editor()).getByRole<HTMLButtonElement>('button', { name: t('common.save') });
    await within(editor()).findByRole('option', { name: 'Servicii' });
    expect(save().disabled).toBe(false);
    type(within(editor()).getByLabelText(t('sales.rcfg.excludedGroups'), { selector: 'select' }), '6');
    expect(save().disabled).toBe(true);
    press('sales.rcfg.addExcluded');
    expect(save().disabled).toBe(false);
    fireEvent.click(save());
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ excludedGroupIds: [6] }));
  });

  it('salvarea unei scheme recitește setările schimbate de altcineva fără să ia ce s-a scris în ele', async () => {
    await show();
    type(screen.getByDisplayValue('80'), '70');
    press('sales.rcfg.edit');
    type(name(), 'Alt nume');
    changeReads({ '/api/sales/report-settings': { ...settings, inactiveCustomerDays: 60, rowVersion: 'V2' } });
    press('common.save', 1);
    await waitFor(() => expect(screen.queryByRole('group', { name: t('sales.rcfg.edit') })).toBeNull());
    expect(screen.getByDisplayValue('70')).toBeTruthy();
    await expectDirty();
    press('common.save');
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ classAPct: '70', inactiveCustomerDays: 60, rowVersion: 'V2' }));
  });

  it('schema: tranșa adăugată și numele sunt păzite până la salvare', async () => {
    await show();
    press('sales.rcfg.edit');
    await expectClean();
    press('sales.rcfg.addTier');
    await expectDirty();
    press('sales.rcfg.remove');
    await expectClean();
    type(name(), 'Alt nume');
    await expectSaveCycle(() => press('common.save', 1));
    expect(screen.queryByRole('group', { name: t('sales.rcfg.edit') })).toBeNull();
  });

  it('atribuirea unei scheme e păzită până la salvare', async () => {
    await show();
    type(field('sales.rcfg.agent'), '2');
    await expectSaveCycle(() => press('sales.rcfg.assign'));
    expect(field('sales.rcfg.agent').value).toBe('');
  });
});

import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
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
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { SalesCatalogReportsPage } from '../sales/CatalogReportsPage';
import { SavedViews } from './SavedViews';

// Vizualizările unui raport și programarea lor: ce e început nu se pierde la alegerea altei vizualizări (UI-18).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../api/session', async (original) => ({
  ...(await original<object>()),
  useCurrentUser: () => ({ data: { companyId: 1, permissions: ['Core.ReportSchedule.Manage'] } }),
}));

afterEach(() => unsavedChanges.clear());

const viewsPath = '/api/core/report-views';
const schedulesPath = '/api/core/report-schedules';
const view = (id: number, name: string, patch: object = {}) => ({
  id,
  reportCode: 'purch.Spend',
  name,
  filtersJson: '{"groupBy":2}',
  columnsJson: null,
  sortJson: null,
  sharedWithRoleId: null,
  isDefault: false,
  isOwner: true,
  ownerName: 'Ana',
  rowVersion: `V${id}`,
  ...patch,
});
const schedule = {
  id: 4,
  reportViewId: 5,
  frequency: 1,
  runTime: '08:30',
  dayOfWeek: null,
  dayOfMonth: null,
  format: 3,
  sendOnlyIfRows: false,
  isActive: true,
  nextRunAt: null,
  lastRunAt: null,
  lastStatus: null,
  recipients: [],
  rowVersion: 'P1',
};
const users = { items: [{ id: 2, displayName: 'Bogdan', email: 'b@exemplu.ro', isActive: true }], total: 1 };

const isState = (value: unknown): value is { readonly groupBy: number } => typeof value === 'object' && value !== null && 'groupBy' in value;
function Host() {
  const [state, setState] = useState({ groupBy: 1 });
  return (
    <>
      <output aria-label="stare">{state.groupBy}</output>
      <SavedViews reportCode="purch.Spend" state={state} onApply={setState} isState={isState} />
    </>
  );
}

const picker = () => screen.getByRole<HTMLSelectElement>('combobox', { name: t('reports.views.title') });
const pick = (id: string) => fireEvent.change(picker(), { target: { value: id } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const nameField = () => screen.getByLabelText<HTMLInputElement>(t('reports.views.name'));
const typeName = (value: string) => fireEvent.change(nameField(), { target: { value } });
const timeField = () => screen.getByLabelText<HTMLInputElement>(t('reports.sched.time'));
const typeTime = (value: string) => fireEvent.change(timeField(), { target: { value } });

async function show(answers: Readonly<Record<string, unknown>> = {}, readsOf: Readonly<Record<string, unknown>> = {}) {
  const screenOf = showScreen(<Host />, {
    reads: {
      [viewsPath]: [view(5, 'Lunar'), view(6, 'Anual')],
      [schedulesPath]: [schedule],
      '/api/core/users': users,
      '/api/core/roles/matrix': { roles: [] },
      ...readsOf,
    },
    writes: answers,
  });
  await screen.findByRole('option', { name: /^Lunar/ });
  return screenOf;
}
async function startSchedule() {
  press(t('reports.sched.button'));
  fireEvent.click(await screen.findByRole('button', { name: t('reports.sched.add') }));
}

describe('Vânzări › Alte rapoarte', () => {
  const noReport = () => {
    throw new Error('Fără rețea');
  };
  it('alt raport întreabă de vizualizarea începută; „Rămân” o păstrează', async () => {
    showScreen(<SalesCatalogReportsPage />, {
      reads: { [viewsPath]: [], '/api/sales/reports/order-book': noReport, '/api/sales/reports/delivered-not-invoiced': noReport },
    });
    const uninvoiced = () => screen.getByRole('tab', { name: t('sales.cr.tab.uninvoiced') });
    fireEvent.click(await screen.findByRole('button', { name: t('reports.views.saveNew') }));
    typeName('Lunar');
    fireEvent.click(uninvoiced());
    await answerLeave(false);
    expect(nameField().value).toBe('Lunar');
    fireEvent.click(uninvoiced());
    await answerLeave(true);
    await waitFor(() => expect(uninvoiced()).toHaveAttribute('aria-selected', 'true'));
    expect(screen.queryByLabelText(t('reports.views.name'))).toBeNull();
  });
});

describe('vizualizarea salvată', () => {
  it('nouă: garda urmează salvarea, iar vizualizarea salvată devine cea aleasă', async () => {
    await show({ [viewsPath]: { id: 7, rowVersion: 'V7' } });
    press(t('reports.views.saveNew'));
    expect(unsavedChanges.any()).toBe(false);
    typeName('Săptămânal');
    changeReads({ [viewsPath]: [view(5, 'Lunar'), view(6, 'Anual'), view(7, 'Săptămânal')] });
    await expectSaveCycle(() => press(t('common.save')));
    await waitFor(() => expect(picker().value).toBe('7'));
    expect(screen.queryByLabelText(t('reports.views.name'))).toBeNull();
  });

  it('altă vizualizare aleasă cu numele început întreabă; „Rămân” nu schimbă nici alegerea, nici filtrele', async () => {
    await show();
    press(t('reports.views.saveNew'));
    typeName('Scris');
    pick('5');
    await answerLeave(false);
    expect([picker().value, nameField().value, screen.getByLabelText('stare').textContent]).toEqual(['', 'Scris', '1']);
    pick('5');
    await answerLeave(true);
    await waitFor(() => expect(picker().value).toBe('5'));
    expect(screen.queryByLabelText(t('reports.views.name'))).toBeNull();
    expect(screen.getByLabelText('stare').textContent).toBe('2');
    await expectClean();
  });

  it('„Anulează” închide formularul fără întrebare', async () => {
    await show();
    press(t('reports.views.saveNew'));
    typeName('Scris');
    await expectDirty();
    press(t('common.cancel'));
    noQuestion();
    await expectClean();
  });

  it('actualizarea pleacă la vizualizarea și cu versiunea de la deschidere, oricare ar fi implicita recitită între timp', async () => {
    const { client } = await show({ [viewsPath]: { id: 5, rowVersion: 'V5c' } }, { [viewsPath]: [view(5, 'Lunar', { isDefault: true }), view(6, 'Anual')] });
    await waitFor(() => expect(picker().value).toBe('5'));
    press(t('reports.views.update'));
    typeName('Scris');
    changeReads({ [viewsPath]: [view(5, 'Lunar', { rowVersion: 'V5b' }), view(6, 'Anual', { isDefault: true })] });
    await rereadAll(client);
    expect([picker().value, nameField().value]).toEqual(['5', 'Scris']);
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ id: 5, name: 'Scris', rowVersion: 'V5' });
  });

  it('a doua modificare după o recitire eșuată pleacă de la ce s-a salvat, cu versiunea întoarsă', async () => {
    await show({ [viewsPath]: { id: 5, rowVersion: 'V5b' } });
    pick('5');
    changeReads({
      [viewsPath]: () => {
        throw new Error('Fără rețea');
      },
    });
    press(t('reports.views.update'));
    typeName('Scris');
    press(t('common.save'));
    await waitFor(() => expect(screen.queryByLabelText(t('reports.views.name'))).toBeNull());
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    press(t('reports.views.update'));
    expect(nameField().value).toBe('Scris');
    typeName('Din nou');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ id: 5, name: 'Din nou', rowVersion: 'V5b' });
  });

  it('implicita mutată pe altă vizualizare, cu recitirea eșuată: cea veche se modifică de la versiunea ei nouă', async () => {
    const former = { id: 6, rowVersion: 'V6b' };
    await show(
      { [viewsPath]: { id: 5, rowVersion: 'V5b', formerDefault: former } },
      { [viewsPath]: [view(5, 'Lunar'), view(6, 'Anual', { isDefault: true }), view(8, 'Alt raport')] },
    );
    pick('5');
    changeReads({
      [viewsPath]: () => {
        throw new Error('Fără rețea');
      },
    });
    press(t('reports.views.update'));
    fireEvent.click(screen.getByRole('checkbox', { name: t('reports.views.default') }));
    press(t('common.save'));
    await screen.findByRole('option', { name: 'Lunar ★' });
    expect(screen.getByRole('option', { name: 'Anual' })).toBeInTheDocument();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    pick('6');
    press(t('reports.views.update'));
    typeName('Pe an');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ id: 6, name: 'Pe an', isDefault: false, rowVersion: 'V6b' });
  });

  it('modificarea refuzată păstrează ce s-a scris; formularul redeschis pleacă de la versiunea recitită', async () => {
    await show({ [viewsPath]: { id: 5, rowVersion: 'V5d' } });
    pick('5');
    press(t('reports.views.update'));
    typeName('Scris');
    changeReads({ [viewsPath]: [view(5, 'Din altă fereastră', { rowVersion: 'V5c' }), view(6, 'Anual')] });
    failWrites(true);
    press(t('common.save'));
    expect(await screen.findByRole('option', { name: 'Din altă fereastră' })).toBeInTheDocument();
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    expect(nameField().value).toBe('Scris');
    failWrites(false);
    press(t('common.cancel'));
    press(t('reports.views.update'));
    expect(nameField().value).toBe('Din altă fereastră');
    typeName('Pe lună');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ id: 5, name: 'Pe lună', rowVersion: 'V5c' });
  });

  it('prima citire eșuată se vede', async () => {
    showScreen(<Host />, {
      reads: {
        [viewsPath]: () => {
          throw new Error('Lista nu se citește.');
        },
      },
    });
    expect(await screen.findByText('Lista nu se citește.', { exact: false })).toBeInTheDocument();
  });
});

describe('programarea unei vizualizări', () => {
  it('nouă: orice alegere e o modificare, iar salvarea o încheie', async () => {
    await show({ [schedulesPath]: 8 });
    pick('5');
    await startSchedule();
    expect(unsavedChanges.any()).toBe(false);
    typeTime('10:15');
    await expectDirty();
    typeTime('09:00');
    await expectClean();
    fireEvent.click(await screen.findByRole('checkbox', { name: /Bogdan/ }));
    await expectSaveCycle(() => press(t('common.save')));
    expect(writes.at(-1)?.body).toMatchObject({ reportViewId: 5, recipientIds: [2] });
    expect(screen.queryByLabelText(t('reports.sched.time'))).toBeNull();
  });

  it('altă vizualizare, vizualizare nouă, ștergerea ei și închiderea programărilor întreabă', async () => {
    await show({ [`${viewsPath}/{id}`]: true });
    pick('5');
    await startSchedule();
    typeTime('10:15');
    for (const leave of [
      () => pick('6'),
      () => press(t('reports.views.saveNew')),
      () => fireEvent.click(screen.getAllByRole('button', { name: t('reports.views.delete') })[0] as HTMLElement),
      () => press(t('reports.sched.button')),
    ]) {
      leave();
      await answerLeave(false);
      expect([picker().value, timeField().value]).toEqual(['5', '10:15']);
    }
    expect(writes).toHaveLength(0);
    pick('6');
    await answerLeave(true);
    await waitFor(() => expect(picker().value).toBe('6'));
    expect(screen.queryByLabelText(t('reports.sched.time'))).toBeNull();
    await expectClean();
  });

  it('ștergerea refuzată după „Renunț” nu readuce programarea la care s-a renunțat', async () => {
    await show();
    pick('5');
    await startSchedule();
    typeTime('10:15');
    failWrites(true);
    fireEvent.click(screen.getAllByRole('button', { name: t('reports.views.delete') })[0] as HTMLElement);
    await answerLeave(true);
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(picker().value).toBe('5');
    expect(screen.queryByLabelText(t('reports.sched.time'))).toBeNull();
    await expectClean();
  });

  it('actualizarea vizualizării și bifa „Activă” lasă deschisă programarea începută', async () => {
    await show({ [viewsPath]: { id: 5, rowVersion: 'V5b' }, [`${schedulesPath}/{id}/active`]: true });
    pick('5');
    await startSchedule();
    typeTime('10:15');
    fireEvent.click(await screen.findByRole('checkbox', { name: new RegExp(`^${t('reports.sched.active')}:`) }));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => expect(screenLock.isLocked()).toBe(false));
    press(t('reports.views.update'));
    noQuestion();
    fireEvent.click(screen.getAllByRole('button', { name: t('common.save') })[0] as HTMLElement);
    await waitFor(() => expect(writes).toHaveLength(2));
    await waitFor(() => expect(screen.queryByLabelText(t('reports.views.name'))).toBeNull());
    expect(timeField().value).toBe('10:15');
  });

  it('ștergerea unei programări blochează ecranul până la recitire, iar citirile eșuate se văd', async () => {
    const { gate, open } = held();
    await show(
      { [`${schedulesPath}/{id}`]: () => gate },
      {
        '/api/core/users': () => {
          throw new Error('Utilizatorii nu se citesc.');
        },
      },
    );
    pick('5');
    await startSchedule();
    expect(await screen.findByText('Utilizatorii nu se citesc.', { exact: false })).toBeInTheDocument();
    const remove = await waitFor(() => {
      const buttons = screen.getAllByRole('button', { name: t('reports.views.delete') });
      expect(buttons).toHaveLength(2);
      return buttons[1] as HTMLElement;
    });
    fireEvent.click(remove);
    await expectLockedUntil(open);
  });
});

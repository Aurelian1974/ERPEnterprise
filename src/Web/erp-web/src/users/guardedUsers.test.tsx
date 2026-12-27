import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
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
import { UsersPage } from './UsersPage';

// Fișa utilizatorului rămâne pe ecran după salvare și după acțiunile de securitate (UI-18): ce e scris în ea nu se pierde, iar modificarea
// altui administrator nu se suprascrie.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);

beforeEach(() => vi.spyOn(window, 'confirm').mockReturnValue(true));
afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
});

const usersPath = '/api/core/users';
const detailPath = '/api/core/users/{id}';
const substitutesPath = '/api/core/approver-substitutes';
const detail = (patch: object = {}) => ({
  id: 5,
  userName: 'ana',
  displayName: 'Ana Pop',
  firstName: 'Ana',
  lastName: 'Pop',
  email: 'ana@exemplu.ro',
  phone: null,
  isActive: true,
  isSystem: false,
  isEmployee: false,
  externalAccessType: 'AUDITOR',
  externalPartnerId: 3,
  sponsorUserId: 4,
  accessReason: 'Audit',
  validFrom: '2026-12-01',
  validUntil: '2027-01-31',
  language: 'ro',
  lastCompanyId: null,
  roles: [{ roleId: 10, companyId: 1, companyGroupId: null, branchId: null, locationId: null }],
  notificationPreferences: [{ code: 'Core.LicenseExpiring', inApp: true, email: false, emailMode: 'Immediate' }],
  hasAccount: true,
  hasPassword: true,
  mustChangePassword: false,
  twoFactorEnabled: true,
  twoFactorRequired: true,
  lockedUntil: '2026-12-27T10:00:00Z',
  passwordChangedAt: null,
  lastLoginAt: null,
  activeSessions: 1,
  modifiedByName: 'Admin',
  lastChangedAt: '2026-12-01T10:00:00Z',
  createdAt: '2026-12-01T10:00:00Z',
  rowVersion: 'U1',
  ...patch,
});
const lookups = {
  companies: [{ id: 1, code: 'F1', name: 'Firma' }],
  groups: [],
  branches: [],
  locations: [],
  roles: [
    { id: 10, code: 'VANZARI', name: 'Vânzări', isSystem: false },
    { id: 11, code: 'STOC', name: 'Stocuri', isSystem: false },
  ],
  sponsors: [{ id: 4, displayName: 'Dan' }],
  notificationTypes: [{ code: 'Core.LicenseExpiring', critical: false, defaultInApp: true, defaultEmail: false, defaultEmailMode: 'Immediate' }],
  externalAccessMaxMonths: 12,
  canAssignInstallation: false,
};
const row = (id: number, displayName: string) => ({ id, userName: displayName, displayName, isActive: true, isEmployee: false, isSystem: false, roles: [] });
const reads = {
  [usersPath]: { items: [row(5, 'Ana Pop'), row(6, 'Bogdan')], total: 2 },
  [`${usersPath}/lookups`]: lookups,
  [detailPath]: detail(),
};

async function show(answers: Readonly<Record<string, unknown>> = {}, at = '/?id=5') {
  const view = showScreen(<UsersPage />, { reads, writes: answers, path: '/', at });
  await screen.findByRole('button', { name: 'Bogdan' });
  await waitFor(() => expect(form()).toBeInTheDocument());
  return view;
}
const form = () => document.querySelector('form.user-form') as HTMLFormElement;
const reasonField = () => within(form()).getByLabelText<HTMLInputElement>(`${t('user.field.accessReason')} *`);
const phoneField = () => within(form()).getByLabelText<HTMLInputElement>(t('field.phone'));
const typeReason = (value: string) => fireEvent.change(reasonField(), { target: { value } });
const typePhone = (value: string) => fireEvent.change(phoneField(), { target: { value } });
const save = () => {
  fireEvent.submit(form());
};
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
/** Rândul din listă; numele apare și printre înlocuitorii care se pot alege. */
const openUser = (name: string) => fireEvent.click(within(screen.getByRole('region', { name: t('menu.users') })).getByRole('button', { name }));
const openTab = (name: string) => fireEvent.click(screen.getByRole('tab', { name }));
const roleSelects = () => within(form()).queryAllByLabelText<HTMLSelectElement>(t('user.roles.role'));
const unlocked = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const failedRead = () => {
  throw new Error('rețea');
};
const saved = (rowVersion: string) => ({ id: 5, rowVersion, temporaryPassword: null });

describe('fișa utilizatorului', () => {
  it('garda urmează salvarea, iar valoarea readusă nu e o modificare', async () => {
    await show({ [detailPath]: saved('U2') });
    expect(unsavedChanges.any()).toBe(false);
    typeReason('Scris');
    await expectDirty();
    typeReason('Audit');
    await expectClean();
    typeReason('Scris');
    await expectSaveCycle(save);
    expect(writes.at(-1)?.body).toMatchObject({ accessReason: 'Scris', rowVersion: 'U1', roles: null, notificationPreferences: null });
  });

  it('salvarea oprită de un rol neales deschide tab-ul rolurilor (R232)', async () => {
    await show();
    openTab(t('user.tab.roles'));
    press(t('user.roles.add'));
    openTab(t('user.tab.account'));
    save();
    await waitFor(() => expect(screen.getByRole('tab', { name: t('user.tab.roles') })).toHaveAttribute('aria-selected', 'true'));
    expect(writes).toHaveLength(0);
  });

  it('refuzul arată eroarea și păstrează ce e scris', async () => {
    await show();
    typeReason('Scris');
    failWrites(true);
    save();
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    expect(reasonField().value).toBe('Scris');
  });

  it('după salvarea cu recitirea eșuată, ce se scrie rămâne și pleacă de la versiunea primită', async () => {
    const { client } = await show({ [detailPath]: saved('U2') });
    typeReason('Unu');
    changeReads({ [detailPath]: failedRead });
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    await unlocked();
    typeReason('Doi');
    await expectDirty();
    changeReads({ [detailPath]: detail({ accessReason: 'Unu', rowVersion: 'U2' }) });
    await rereadAll(client);
    expect(reasonField().value).toBe('Doi');
    await expectDirty();
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ accessReason: 'Doi', rowVersion: 'U2' });
  });

  it('rolurile readuse după o salvare cu recitirea eșuată pleacă la server, deși seamănă cu cele citite înainte', async () => {
    await show({ [detailPath]: saved('U2') });
    fireEvent.change(roleSelects()[0] as HTMLElement, { target: { value: '11' } });
    changeReads({ [detailPath]: failedRead });
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    await expectClean();
    await unlocked();
    fireEvent.change(roleSelects()[0] as HTMLElement, { target: { value: '10' } });
    await expectDirty();
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes.map((w) => (w.body as { roles: { roleId: number }[] }).roles.map((r) => r.roleId))).toEqual([[11], [10]]);
  });

  it('un alt administrator schimbă fișa: câmpurile neatinse iau valorile lui, iar cel atins de amândoi pleacă cu versiunea veche', async () => {
    const { client } = await show();
    typeReason('Scris');
    changeReads({ [detailPath]: detail({ phone: '0700000000', rowVersion: 'U2' }) });
    await rereadAll(client);
    expect([reasonField().value, phoneField().value]).toEqual(['Scris', '0700000000']);
    changeReads({ [detailPath]: detail({ phone: '0700000000', accessReason: 'Coleg', rowVersion: 'U3' }) });
    await rereadAll(client);
    expect(reasonField().value).toBe('Scris');
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ accessReason: 'Scris', phone: '0700000000', rowVersion: 'U2' });
  });

  it('rolul adăugat și preferința schimbată sunt modificări; „Anulează” readuce valorile citite fără întrebare', async () => {
    await show();
    openTab(t('user.tab.roles'));
    press(t('user.roles.add'));
    await expectDirty();
    expect(roleSelects()).toHaveLength(2);
    press(t('common.cancel'));
    noQuestion();
    await expectClean();
    expect(roleSelects()).toHaveLength(1);
    openTab(t('user.tab.preferences'));
    const email = within(form()).getByRole('checkbox', { name: new RegExp(`: ${t('user.preferences.email')}$`) });
    fireEvent.click(email);
    await expectDirty();
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({
      roles: null,
      notificationPreferences: [{ code: 'Core.LicenseExpiring', inApp: true, email: true, emailMode: 'Immediate' }],
    });
  });

  it('alt utilizator și „Utilizator nou” întreabă; tabul și acțiunile de securitate păstrează ce e scris', async () => {
    await show({ [`${detailPath}/unlock`]: true });
    typePhone('0711111111');
    openUser('Bogdan');
    await answerLeave(false);
    press(t('user.new'));
    await answerLeave(false);
    openTab(t('user.tab.security'));
    noQuestion();
    changeReads({ [detailPath]: detail({ lockedUntil: null, rowVersion: 'U2' }) });
    press(t('user.security.unlock'));
    await waitFor(() => expect(screen.queryByRole('button', { name: t('user.security.unlock') })).toBeNull());
    await unlocked();
    openTab(t('user.tab.account'));
    expect(phoneField().value).toBe('0711111111');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ phone: '0711111111', rowVersion: 'U2' });
  });

  it('utilizatorul nou: „Anulează” nu întreabă, iar salvarea arată parola și deschide fișa lui', async () => {
    const { router } = await show({ [usersPath]: { id: 5, rowVersion: 'U1', temporaryPassword: 'Temp#1' } }, '/?nou=1');
    const typeNew = () => {
      fireEvent.change(within(form()).getByLabelText(`${t('user.field.userName')} *`), { target: { value: 'nou' } });
      fireEvent.change(within(form()).getByLabelText(`${t('user.field.employee')} *`), { target: { value: '9' } });
    };
    typeNew();
    await expectDirty();
    press(t('common.cancel'));
    noQuestion();
    await waitFor(() => expect(router.state.location.search).toBe(''));

    press(t('user.new'));
    await waitFor(() => expect(form()).toBeInTheDocument());
    typeNew();
    await expectSaveCycle(save);
    expect(await screen.findByText('Temp#1')).toBeInTheDocument();
    await waitFor(() => expect(router.state.location.search).toBe('?id=5'));
    noQuestion();
  });
});

describe('securitatea contului', () => {
  it('parola nouă se arată înaintea recitirii, cu ecranul blocat până la capătul ei', async () => {
    await show({ [`${detailPath}/reset-password`]: { temporaryPassword: 'Temp#2' } });
    openTab(t('user.tab.security'));
    const { gate, open } = held();
    changeReads({ [detailPath]: () => gate.then(() => detail({ rowVersion: 'U2' })) });
    press(t('user.security.resetPassword'));
    expect(await screen.findByText('Temp#2')).toBeInTheDocument();
    await expectLockedUntil(open);
  });

  it('refuzul confirmării nu trimite nimic; închiderea sesiunilor recitește lista lor', async () => {
    let sessionReads = 0;
    await show({ [`${detailPath}/revoke-sessions`]: true });
    changeReads({
      [`${detailPath}/sessions`]: () => {
        sessionReads += 1;
        return sessionReads === 1 ? [{ sessionId: 's1', createdAt: '2026-12-01T10:00:00Z', lastSeenAt: '2026-12-01T10:00:00Z' }] : [];
      },
    });
    openTab(t('user.tab.sessions'));
    vi.spyOn(window, 'confirm').mockReturnValueOnce(false);
    fireEvent.click(await screen.findByRole('button', { name: t('user.sessions.revokeAll') }));
    await act(() => Promise.resolve());
    expect(writes).toHaveLength(0);
    press(t('user.sessions.revoke'));
    expect(await screen.findByText(t('user.sessions.empty'))).toBeInTheDocument();
    expect(writes.map((w) => w.body)).toEqual([{ sessionId: 's1' }]);
  });
});

describe('înlocuitorii', () => {
  const substitute = { id: 4, substituteName: 'Dan', validFrom: '2026-12-01', validTo: '2026-12-20', reason: null, isCurrent: true };
  const panel = () => within(screen.getByRole('region', { name: t('substitutes.title') }));
  const startSubstitute = async () => {
    openTab(t('user.tab.substitutes'));
    fireEvent.click(await panel().findByRole('button', { name: t('substitutes.add') }));
  };
  const typeWhy = (value: string) => fireEvent.change(panel().getByLabelText(t('substitutes.reason')), { target: { value } });

  it('înlocuirea nouă: perioada propusă nu e o modificare, garda urmează salvarea', async () => {
    await show({ [substitutesPath]: 8 });
    await startSubstitute();
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.click(await panel().findByRole('button', { name: 'Bogdan' }));
    await expectSaveCycle(() => {
      fireEvent.click(panel().getByRole('button', { name: t('common.save') }));
    });
    expect(panel().queryByLabelText(t('substitutes.reason'))).toBeNull();
  });

  it('alt tab și ștergerea unei înlocuiri păstrează formularul, alt utilizator întreabă, „Anulează” nu', async () => {
    await show({ [`${substitutesPath}/{id}`]: true });
    changeReads({ [substitutesPath]: [substitute] });
    await startSubstitute();
    typeWhy('Concediu');
    openTab(t('user.tab.account'));
    noQuestion();
    openTab(t('user.tab.substitutes'));
    fireEvent.click(await panel().findByRole('button', { name: t('substitutes.delete') }));
    await waitFor(() => expect(writes).toHaveLength(1));
    await unlocked();
    expect(panel().getByLabelText<HTMLInputElement>(t('substitutes.reason')).value).toBe('Concediu');
    openUser('Bogdan');
    await answerLeave(false);
    fireEvent.click(panel().getByRole('button', { name: t('common.cancel') }));
    noQuestion();
    await expectClean();
  });

  it('prima citire eșuată se vede, în loc de „niciun înlocuitor”', async () => {
    await show();
    changeReads({ [substitutesPath]: failedRead });
    openTab(t('user.tab.substitutes'));
    expect(await panel().findByRole('alert')).toBeInTheDocument();
    expect(panel().queryByText(t('substitutes.none'))).toBeNull();
  });
});

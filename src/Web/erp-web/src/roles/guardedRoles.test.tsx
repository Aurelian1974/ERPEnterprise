import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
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
  refusedRow,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { RolesTab } from './RolesTab';

// Rolurile și excepțiile utilizatorilor rămân pe ecran după salvare (UI-18): ce se scrie după ea e păzit, iar modificarea unui coleg
// nu se suprascrie.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

afterEach(() => unsavedChanges.clear());

const matrixPath = '/api/core/roles/matrix';
const savePath = '/api/core/users/{id}/permission-overrides';
const role = (id: number, code: string, permissionIds: readonly number[], patch: object = {}) => ({
  id,
  code,
  name: `Rol ${code}`,
  description: null,
  isSystem: false,
  hasAllPermissions: false,
  userCount: 1,
  rowVersion: `R${id}`,
  permissionIds,
  ...patch,
});
const permission = (id: number, code: string) => ({ id, code, moduleCode: 'Core', description: code });
const matrixUser = (id: number, displayName: string, roleIds: readonly number[] = [10]) => ({
  id,
  displayName,
  userName: displayName.toLowerCase(),
  isActive: true,
  roleIds,
  assignments: [],
});
const override = (userId: number, permissionId: number, effect: string, reason: string | null) => ({ userId, permissionId, companyId: 1, effect, reason });
const matrix = {
  permissions: [permission(1, 'Core.Partner.View'), permission(2, 'Core.Partner.Manage'), permission(3, 'Core.Item.View')],
  roles: [role(10, 'VANZARI', [1]), role(11, 'STOC', [2])],
  users: [matrixUser(7, 'Ana'), matrixUser(8, 'Bogdan')],
  companies: [{ id: 1, code: 'F1', name: 'Firma' }],
  overrides: [] as unknown[],
};
const admin = { userId: 1, companyId: 1, permissions: [], modules: [] } as unknown as CurrentUser;

async function show(answers: Readonly<Record<string, unknown>> = {}, start: object = matrix) {
  const view = showScreen(<RolesTab user={admin} />, { reads: { [matrixPath]: start }, writes: answers });
  await screen.findByRole('heading', { name: 'Rol VANZARI' });
  return view;
}
const field = (key: 'field.code' | 'field.name') => screen.getByLabelText<HTMLInputElement>(t(key));
const type = (key: 'field.code' | 'field.name', value: string) => fireEvent.change(field(key), { target: { value } });
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const pressRole = (name: string) => fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${name}`) }));
const save = () => press(t('common.save'));
const unlocked = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));

describe('fișa rolului', () => {
  it('garda urmează salvarea, iar un drept bifat și debifat nu e o modificare', async () => {
    await show({ '/api/core/roles/{id}': { id: 10, rowVersion: 'R10b' } });
    expect(unsavedChanges.any()).toBe(false);
    const [first] = screen.getAllByRole('checkbox', { checked: false });
    fireEvent.click(first as HTMLElement);
    await expectDirty();
    fireEvent.click(first as HTMLElement);
    await expectClean();
    type('field.name', 'Scris');
    changeReads({ [matrixPath]: { ...matrix, roles: [role(10, 'VANZARI', [1], { name: 'Scris', rowVersion: 'R10b' }), matrix.roles[1]] } });
    await expectSaveCycle(save);
  });

  it('după salvarea cu recitirea eșuată, ce se scrie rămâne și pleacă de la versiunea primită', async () => {
    const { client } = await show({ '/api/core/roles/{id}': { id: 10, rowVersion: 'R10b' } });
    type('field.name', 'Unu');
    changeReads({
      [matrixPath]: () => {
        throw new Error('rețea');
      },
    });
    save();
    await expectClean();
    await unlocked();
    type('field.name', 'Doi');
    await expectDirty();
    changeReads({ [matrixPath]: { ...matrix, roles: [role(10, 'VANZARI', [1], { name: 'Unu', rowVersion: 'R10b' }), matrix.roles[1]] } });
    await rereadAll(client);
    expect(field('field.name').value).toBe('Doi');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ id: 10, name: 'Doi', permissionIds: [1], rowVersion: 'R10b' });
  });

  it('un coleg care schimbă rolul: drepturile neatinse le iau pe ale lui, iar numele scris de amândoi pleacă cu versiunea veche', async () => {
    const { client } = await show();
    type('field.name', 'Scris');
    changeReads({ [matrixPath]: { ...matrix, roles: [role(10, 'VANZARI', [1, 3], { name: 'Coleg', rowVersion: 'R10b' }), matrix.roles[1]] } });
    await rereadAll(client);
    expect(field('field.name').value).toBe('Scris');
    expect(screen.getAllByRole('checkbox', { checked: true })).toHaveLength(2);
    failWrites(true);
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.body).toMatchObject({ name: 'Scris', permissionIds: [1, 3], rowVersion: 'R10' });
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
  });

  it('alt rol, rolul nou, copia și cealaltă vedere întreabă; același rol nu', async () => {
    await show();
    type('field.name', 'Scris');
    pressRole('Rol VANZARI');
    noQuestion();
    for (const leave of [
      () => pressRole('Rol STOC'),
      () => press(t('role.new')),
      () => press(t('role.copy')),
      () => fireEvent.click(screen.getByRole('tab', { name: t('role.view.users') })),
    ]) {
      leave();
      await answerLeave(false);
      expect(field('field.name').value).toBe('Scris');
    }
    pressRole('Rol STOC');
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: 'Rol STOC' })).toBeInTheDocument();
    expect(field('field.name').value).toBe('Rol STOC');
  });

  it('copia unui rol se poate salva fără editare, dar valorile propuse nu sunt o modificare', async () => {
    await show({ '/api/core/roles': { id: 12, rowVersion: 'R12' } });
    press(t('role.copy'));
    expect(await screen.findByRole('heading', { name: t('role.newTitle') })).toBeInTheDocument();
    expect(unsavedChanges.any()).toBe(false);
    type('field.code', 'copie');
    await expectDirty();
    changeReads({ [matrixPath]: { ...matrix, roles: [...matrix.roles, role(12, 'COPIE', [1])] } });
    save();
    expect(await screen.findByRole('heading', { name: 'Rol COPIE' })).toBeInTheDocument();
    expect(writes[0]?.body).toMatchObject({ id: null, code: 'COPIE', permissionIds: [1], rowVersion: null });
    await expectClean();
  });

  it('ștergerea întreabă de ce e nesalvat și pleacă de la rolul citit', async () => {
    await show({ '/api/core/roles/{id}/delete': true });
    type('field.name', 'Scris');
    press(t('role.delete'));
    press(t('role.confirmDelete'));
    await answerLeave(false);
    expect(writes).toHaveLength(0);
    changeReads({ [matrixPath]: { ...matrix, roles: [matrix.roles[1]] } });
    press(t('role.confirmDelete'));
    await answerLeave(true);
    expect(await screen.findByText(t('role.empty'))).toBeInTheDocument();
    expect(writes[0]?.body).toEqual({ rowVersion: 'R10' });
  });
});

describe('excepțiile utilizatorilor', () => {
  const cell = (name: string, action: 'View' | 'Manage') =>
    screen.getByRole('button', { name: new RegExp(`^${name} · ${t('role.res.Core.Partner')} · ${t(`role.act.${action}`)}:`) });
  const reason = (name: string) => screen.getByLabelText<HTMLInputElement>(new RegExp(`^${t('role.pending.reason')} · ${name}`));
  const explain = (name: string, value: string) => fireEvent.change(reason(name), { target: { value } });
  const sent = () => writes.map((w) => (w.body as { overrides: unknown }).overrides);

  async function showUsers(answers: Readonly<Record<string, unknown>> = { [savePath]: true }, overrides: readonly unknown[] = []) {
    const view = await show(answers, { ...matrix, overrides });
    fireEvent.click(screen.getByRole('tab', { name: t('role.view.users') }));
    await waitFor(() => expect(cell('Ana', 'View')).toBeInTheDocument());
    return view;
  }

  it('garda urmează salvarea; revenirea la valoarea citită nu e o modificare', async () => {
    await showUsers({
      [savePath]: () => {
        changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 1, 'R', null)] } });
        return true;
      },
    });
    fireEvent.click(cell('Ana', 'View'));
    await expectDirty();
    fireEvent.click(cell('Ana', 'View'));
    await expectClean();
    fireEvent.click(cell('Ana', 'View'));
    await expectSaveCycle(save);
    expect(sent().at(-1)).toEqual([{ permissionId: 1, effect: 'R', reason: null }]);
  });

  it('matricea n-are numere de rând: refuzul numește dreptul (R260)', async () => {
    await showUsers({ [savePath]: refusedRow({ 'overrides[0].reason': 'Rândul 1: Motivul: cel mult 200 de caractere.' }) });
    fireEvent.click(cell('Ana', 'View'));
    save();
    expect(await screen.findByText(/Parteneri · Vizualizare: Motivul: cel mult 200 de caractere\./)).toBeInTheDocument();
  });

  it('cealaltă vedere întreabă, „Anulează” nu', async () => {
    await showUsers();
    fireEvent.click(cell('Ana', 'View'));
    fireEvent.click(screen.getByRole('tab', { name: t('role.view.byRole') }));
    await answerLeave(false);
    expect(screen.getByText(t('role.pending.title'))).toBeInTheDocument();
    press(t('common.cancel'));
    noQuestion();
    await expectClean();
  });

  it('cu recitirea eșuată, a doua salvare a aceluiași utilizator păstrează excepția abia salvată', async () => {
    await showUsers();
    fireEvent.click(cell('Ana', 'View'));
    changeReads({
      [matrixPath]: () => {
        throw new Error('rețea');
      },
    });
    save();
    await expectClean();
    await unlocked();
    fireEvent.click(cell('Ana', 'Manage'));
    explain('Ana', 'Înlocuire');
    save();
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(sent()[1]).toEqual([
      { permissionId: 1, effect: 'R', reason: null },
      { permissionId: 2, effect: 'G', reason: 'Înlocuire' },
    ]);
  });

  it('excepția pusă între timp de un coleg la alt drept se păstrează la salvare', async () => {
    const { client } = await showUsers();
    fireEvent.click(cell('Ana', 'View'));
    changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 3, 'G', 'Coleg')] } });
    await rereadAll(client);
    save();
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(sent()[0]).toEqual([
      { permissionId: 1, effect: 'R', reason: null },
      { permissionId: 3, effect: 'G', reason: 'Coleg' },
    ]);
  });

  it('același drept schimbat și de un coleg: salvarea se oprește și spune de ce', async () => {
    const { client } = await showUsers();
    fireEvent.click(cell('Ana', 'View'));
    changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 1, 'G', 'Coleg')] } });
    await rereadAll(client);
    save();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(0);
    await expectDirty();
  });

  it('același câmp schimbat de un coleg oprește salvarea și la a doua modificare, iar motivul curățat la salvare nu e a altcuiva', async () => {
    const { client } = await showUsers();
    fireEvent.click(cell('Ana', 'Manage'));
    explain('Ana', '  Înlocuire ');
    // Recitirea de după salvare aduce deja schimbarea colegului.
    changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 2, 'G', 'Înlocuire'), override(7, 1, 'R', 'Coleg')] } });
    save();
    await expectClean();
    await unlocked();
    expect(sent()[0]).toEqual([{ permissionId: 2, effect: 'G', reason: 'Înlocuire' }]);
    fireEvent.click(cell('Ana', 'Manage'));
    changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 2, 'G', 'Prelungire')] } });
    await rereadAll(client);
    save();
    expect(await screen.findByText(t('app.changedByOther'))).toBeInTheDocument();
    expect(writes).toHaveLength(1);
  });

  it('modificarea făcută la fel și de un coleg, ca și cea a unui utilizator ieșit din vedere, nu mai e de salvat', async () => {
    const { client } = await showUsers();
    fireEvent.click(cell('Ana', 'View'));
    fireEvent.click(cell('Bogdan', 'View'));
    await expectDirty();
    changeReads({ [matrixPath]: { ...matrix, users: [matrix.users[0]], overrides: [override(7, 1, 'R', null)] } });
    await rereadAll(client);
    await expectClean();
    expect(screen.queryByText(t('role.pending.title'))).toBeNull();
  });

  it('la o salvare oprită la mijloc, utilizatorul salvat iese din listă, iar celălalt rămâne', async () => {
    let calls = 0;
    await showUsers({
      [savePath]: () => {
        calls += 1;
        if (calls === 2) throw new Error('Refuzat.');
        return true;
      },
    });
    fireEvent.click(cell('Ana', 'View'));
    fireEvent.click(cell('Bogdan', 'View'));
    changeReads({ [matrixPath]: { ...matrix, overrides: [override(7, 1, 'R', null)] } });
    save();
    expect(await screen.findByText('Bogdan: Refuzat.')).toBeInTheDocument();
    const pending = within(screen.getByText(t('role.pending.title')).closest('div') as HTMLElement);
    expect([pending.queryByText('Ana'), pending.queryByText('Bogdan') === null]).toEqual([null, false]);
    await expectDirty();
  });

  it('salvarea blochează ecranul până la răspuns', async () => {
    const { gate, open } = held();
    await showUsers({ [savePath]: () => gate });
    fireEvent.click(cell('Ana', 'View'));
    save();
    await expectLockedUntil(open);
  });
});

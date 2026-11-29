import { BookOpen, Wallet } from 'lucide-react';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { describe, expect, it } from 'vitest';
import type { CurrentUser } from '../api/session';
import type { MenuGroup } from './menu';
import { Sidebar } from './Sidebar';

const groups: readonly MenuGroup[] = [
  { module: 'Core', label: 'menu.nomenclatures', icon: BookOpen, items: [{ id: 'p', label: 'menu.partners', path: '/nomenclatoare/parteneri' }] },
  {
    module: 'Finance',
    icon: Wallet,
    items: [
      { id: 'c', label: 'menu.cashDesk', path: '/finante/trezorerie/casa', section: 'menu.treasury' },
      { id: 'b', label: 'menu.bankStatements', path: '/finante/banca/extrase', section: 'menu.bank' },
    ],
  },
];

const user = { modules: ['Core', 'Finance'], permissions: [] } as unknown as CurrentUser;

const moduleButtons = () => screen.getAllByRole('button').filter((b) => b.classList.contains('group-head'));

function renderAt(path: string) {
  render(
    <MemoryRouter initialEntries={[path]}>
      <Sidebar user={user} groups={groups} />
    </MemoryRouter>,
  );
}

describe('meniul lateral', () => {
  it('deschide implicit numai modulul ecranului curent', () => {
    renderAt('/finante/trezorerie/casa');

    const [core, finance] = moduleButtons();
    expect(core).toHaveAttribute('aria-expanded', 'false');
    expect(finance).toHaveAttribute('aria-expanded', 'true');
    expect(screen.queryByRole('link', { name: 'Parteneri' })).toBeNull();
  });

  it('fiecare modul se extinde și se strânge la clic', () => {
    renderAt('/');

    const [core] = moduleButtons();
    if (core === undefined) throw new Error('lipsește butonul modulului');
    expect(core).toHaveAttribute('aria-expanded', 'false');

    act(() => core.click());
    expect(core).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getAllByRole('link').length).toBeGreaterThan(1);

    act(() => core.click());
    expect(core).toHaveAttribute('aria-expanded', 'false');
  });

  it('submeniurile modulului se extind separat; e deschis numai cel al ecranului curent', () => {
    renderAt('/finante/trezorerie/casa');

    const treasury = screen.getByRole('button', { name: 'Trezorerie' });
    const bank = screen.getByRole('button', { name: 'Bancă' });
    expect(treasury).toHaveAttribute('aria-expanded', 'true');
    expect(bank).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByRole('link', { name: 'Casa' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Extrase bancare' })).toBeNull();

    act(() => bank.click());
    expect(bank).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('link', { name: 'Extrase bancare' })).toBeVisible();
  });
});

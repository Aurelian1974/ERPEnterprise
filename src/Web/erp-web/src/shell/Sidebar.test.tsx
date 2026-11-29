import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { describe, expect, it } from 'vitest';
import type { CurrentUser } from '../api/session';
import type { MenuGroup } from './menu';
import { Sidebar } from './Sidebar';

const groups: readonly MenuGroup[] = [
  { module: 'Core', label: 'menu.nomenclatures', icon: '▤', items: [{ id: 'p', label: 'menu.partners', path: '/nomenclatoare/parteneri', icon: '' }] },
  { module: 'Finance', icon: '▥', items: [{ id: 'c', label: 'menu.cashDesk', path: '/finante/trezorerie/casa', icon: '' }] },
];

const user = { modules: ['Core', 'Finance'], permissions: [] } as unknown as CurrentUser;

const moduleButtons = () => screen.getAllByRole('button').filter((b) => b.hasAttribute('aria-controls'));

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
});

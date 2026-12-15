import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { describe, expect, it } from 'vitest';
import type { CurrentUser } from '../api/session';
import { ConfigNav } from './ConfigPage';
import { CONFIG_TABS } from './configTabs';

const user = {
  modules: ['Core'],
  permissions: ['Core.NumberSeries.Manage', 'Core.Settings.Manage', 'Core.License.Manage', 'Fin.Treasury.Configure'],
} as unknown as CurrentUser;
const allowed = CONFIG_TABS.filter((tab) => tab.allowed(user));
function tab(slug: string) {
  const found = allowed.find((x) => x.slug === slug);
  if (found === undefined) {
    throw new Error(slug);
  }
  return found;
}

function renderAt(slug: string) {
  render(
    <MemoryRouter initialEntries={[`/admin/config/${slug}`]}>
      <ConfigNav tabs={allowed} current={tab(slug)} />
    </MemoryRouter>,
  );
}

describe('meniul Configurare', () => {
  it('arată numai tab-urile permise; Finanțe lipsește fără modulul licențiat', () => {
    expect(allowed.map((x) => x.slug)).toEqual(['serii', 'setari', 'licenta']);
  });

  it('deschide implicit numai familia tab-ului curent', () => {
    renderAt('setari');

    expect(screen.getByRole('button', { name: /Documente/ })).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByRole('button', { name: /Sistem/ })).toHaveAttribute('aria-expanded', 'true');
    expect(screen.queryByRole('link', { name: /Serii/ })).toBeNull();
    expect(screen.getByRole('link', { name: /Licență/ })).toBeInTheDocument();
  });

  it('caută fără diacritice și deschide familiile găsite', () => {
    renderAt('serii');

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'LICENTA' } });

    expect(screen.getByRole('link', { name: /Licență/ })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Serii/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Documente/ })).toBeNull();
  });

  it('spune când nimic nu se potrivește', () => {
    renderAt('serii');

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'xyz' } });

    expect(screen.getByText('Niciun ecran nu se potrivește.')).toBeInTheDocument();
  });
});

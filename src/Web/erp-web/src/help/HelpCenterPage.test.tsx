import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { HelpCenterPage } from './HelpCenterPage';
import { helpChapters } from './helpChapters';
import { t } from '../i18n';

function renderAt(path: string, modules: string[]) {
  const user = { modules, permissions: [] } as unknown as CurrentUser;
  const router = createMemoryRouter(
    [
      {
        path: '/',
        element: <Outlet context={user} />,
        children: [
          { path: 'ajutor', element: <HelpCenterPage /> },
          { path: 'ajutor/:chapter', element: <HelpCenterPage /> },
        ],
      },
    ],
    { initialEntries: [path] },
  );
  render(<RouterProvider router={router} />);
}

describe('manualul /ajutor', () => {
  it('arată capitolul cerut cu fluxul, erorile frecvente, legătura spre ecran și tipărirea', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    renderAt('/ajutor/comenzi-furnizor', ['Purchasing']);
    const chapter = screen.getByRole('article', { name: 'Comenzile către furnizori' });
    expect(within(chapter).getByText('Pe scurt')).toBeInTheDocument();
    expect(within(chapter).getAllByText(/Necesar|Comandă|Aprobare|Trimitere|Recepție \(NIR\)|Factură/, { selector: '.help-flow-step' })).toHaveLength(6);
    expect(within(chapter).getByRole('cell', { name: '53204' })).toBeInTheDocument();
    expect(within(chapter).getByRole('link', { name: 'Deschide ecranul' })).toHaveAttribute('href', '/achizitii/comenzi');
    await userEvent.click(within(chapter).getByRole('button', { name: 'Tipărește' }));
    expect(print).toHaveBeenCalledTimes(1);
  });

  it('căutarea ignoră majusculele și diacriticele și restrânge cuprinsul; capitolele modulelor nelicențiate nu apar', async () => {
    renderAt('/ajutor', ['Purchasing']);
    const toc = screen.getByRole('navigation', { name: 'Cuprins' });
    expect(within(toc).getAllByRole('link')).toHaveLength(helpChapters.length);

    await userEvent.type(screen.getByRole('searchbox', { name: 'Caută în manual' }), 'PRET PROPUS');
    expect(
      within(toc)
        .getAllByRole('link')
        .map((l) => l.textContent),
    ).toEqual([t('help.po.title')]);

    await userEvent.clear(screen.getByRole('searchbox', { name: 'Caută în manual' }));
    await userEvent.type(screen.getByRole('searchbox', { name: 'Caută în manual' }), 'zzzz');
    expect(screen.getByRole('status')).toHaveTextContent('Niciun capitol nu conține textul căutat.');
  });

  it('fără licența Achizițiilor, capitolul comenzilor lipsește din cuprins și nu se deschide', () => {
    renderAt('/ajutor/comenzi-furnizor', []);
    expect(screen.queryByRole('link', { name: t('help.po.title') })).toBeNull();
    expect(screen.getByText('Capitolul cerut nu există. Alegeți unul din cuprins.')).toBeInTheDocument();
  });
});

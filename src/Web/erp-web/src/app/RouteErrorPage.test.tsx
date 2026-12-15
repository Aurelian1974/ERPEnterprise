import { render, screen } from '@testing-library/react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { RouteErrorPage } from './RouteErrorPage';

function Broken(): never {
  throw new Error('ecran stricat');
}

describe('RouteErrorPage', () => {
  it('o eroare a ecranului arată mesajul și reîncărcarea, cu meniul păstrat', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const router = createMemoryRouter(
      [
        {
          path: '/',
          element: (
            <div>
              <nav>Meniu</nav>
              <Outlet />
            </div>
          ),
          errorElement: <RouteErrorPage />,
          children: [{ errorElement: <RouteErrorPage />, children: [{ path: 'x', element: <Broken /> }] }],
        },
      ],
      { initialEntries: ['/x'] },
    );
    render(<RouterProvider router={router} />);

    expect(await screen.findByRole('heading', { name: 'Ecranul nu a putut fi afișat' })).toBeInTheDocument();
    expect(screen.getByText('ecran stricat')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reîncarcă pagina' })).toBeInTheDocument();
    expect(screen.getByText('Meniu')).toBeInTheDocument();
  });
});

import { act, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { MatchingRulesPage } from './MatchingRulesPage';

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const rule = (id: number, name: string, isActive = true) => ({
  id,
  priority: id * 10,
  name,
  operationTypeId: 1,
  operationTypeCode: 'PLATA',
  isActive,
  autoValidate: false,
  rowVersion: 'AA',
});
let rules = [rule(1, 'Chirie'), rule(2, 'Comisioane')];
const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string) =>
      Promise.resolve(
        ok(path.includes('matching-rules') ? rules : { operationTypes: [{ id: 1, name: 'Plată', code: 'PLATA', requiresPartner: false }], accounts: [] }),
      ),
    PUT: () => {
      // Salvarea dezactivează regula: ea iese din lista „Active”.
      rules = [rule(1, 'Chirie sediu', false), rule(2, 'Comisioane')];
      return Promise.resolve(ok({ id: 1 }));
    },
  },
}));

function show() {
  const user = { permissions: ['Fin.BankRule.Manage'] };
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: <MatchingRulesPage /> }] }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const heading = () => screen.getByRole('heading', { level: 2 }).textContent;
const name = () => {
  const [box] = screen.getAllByRole('textbox');
  if (box === undefined) throw new Error('Fișa regulii nu are câmpuri.');
  return box as HTMLInputElement;
};
const answer = (discard: boolean) =>
  act(async () => {
    unsavedChanges.answer(discard);
    await Promise.resolve();
  });

describe('Reguli de potrivire: selecția păzită (UI-12, UI-18, R202)', () => {
  afterEach(() => {
    unsavedChanges.clear();
    rules = [rule(1, 'Chirie'), rule(2, 'Comisioane')];
  });

  it('alegerea altei reguli sau a regulii noi întreabă înainte să piardă modificările; „Rămân” păstrează fișa și textul', async () => {
    show();
    await screen.findByRole('heading', { level: 2, name: /Chirie/ });
    fireEvent.change(name(), { target: { value: 'Chirie sediu' } });
    fireEvent.click(screen.getByText('Comisioane'));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(false);
    expect(name().value).toBe('Chirie sediu');

    fireEvent.click(screen.getByRole('button', { name: '+ Regulă nouă' }));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(true);
    expect(name().value).toBe('');
  });

  it('salvarea care scoate regula din lista filtrată nu arată altă regulă: fișa salvată rămâne deschisă', async () => {
    show();
    await screen.findByRole('heading', { level: 2, name: /Chirie/ });
    fireEvent.change(name(), { target: { value: 'Chirie sediu' } });
    const seen: (string | null)[] = [];
    const watch = new MutationObserver(() => seen.push(heading()));
    watch.observe(document.body, { childList: true, subtree: true, characterData: true });
    fireEvent.click(screen.getByRole('button', { name: 'Dezactivează' }));
    await screen.findByRole('heading', { level: 2, name: /Chirie sediu/ });
    watch.disconnect();
    expect(screen.queryByText('Chirie sediu', { selector: 'strong' })).toBeNull();
    expect(seen.some((text) => text?.includes('Comisioane') === true)).toBe(false);
    expect(unsavedChanges.any()).toBe(false);
  });
});

import { fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ComponentProps, ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { MovePortfolioForm } from './AgentsPage';
import { GrantForm, PriceListSection } from './CustomerTermsPanel';
import { AssignGroup, LineForm } from './PriceListsPage';

// Formularele mici ale fișelor din Vânzări: completarea lor e o modificare nesalvată (UI-18, R202).
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string) =>
      Promise.resolve({
        response: new Response(null, { status: 200 }),
        data: path.includes('price-lists')
          ? [{ id: 7, code: 'L7', name: 'Lista 7', isActive: true, partnerId: null, currencyCode: 'RON' }]
          : [{ id: 3, code: 'G3', name: 'Grupa 3', isActive: true, reasonKind: 0 }],
      }),
  },
}));
vi.mock('../api/session', () => ({ useCurrentUser: () => ({ data: { permissions: [], modules: ['Sales'] } }) }));
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null, VariantPicker: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));

const client = () => new QueryClient({ defaultOptions: { queries: { retry: false } } });
const show = (ui: ReactElement, queryClient = client()) => render(<QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>);
const nothing = () => undefined;
const firstTextbox = () => {
  const [box] = screen.getAllByRole('textbox');
  if (box === undefined) {
    throw new Error('Formularul nu are niciun câmp de text.');
  }
  return box;
};

describe('formularele mici din Vânzări se înregistrează la garda modificărilor nesalvate (UI-18)', () => {
  afterEach(() => unsavedChanges.clear());

  it('deblocarea în curs de completare; la închiderea formularului garda o uită', () => {
    const view = show(<GrantForm partnerId={1} onDone={nothing} onSaved={() => Promise.resolve()} />);
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.change(firstTextbox(), { target: { value: '500' } });
    expect(unsavedChanges.any()).toBe(true);
    view.unmount();
    expect(unsavedChanges.any()).toBe(false);
  });

  it('lista de prețuri aleasă și încă neatribuită a clientului', async () => {
    show(<PriceListSection partnerId={1} currentId={7} currency="RON" canAssign />);
    await screen.findByRole('option', { name: /L7/ });
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '' } });
    expect(unsavedChanges.any()).toBe(true);
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '7' } });
    expect(unsavedChanges.any()).toBe(false);
  });

  it('lista atribuită clientului pe altă cale nu apare ca modificare nesalvată', async () => {
    const queryClient = client();
    const view = show(<PriceListSection partnerId={1} currentId={null} currency="RON" canAssign />, queryClient);
    await screen.findByRole('option', { name: /L7/ });
    view.rerender(
      <QueryClientProvider client={queryClient}>
        <PriceListSection partnerId={1} currentId={7} currency="RON" canAssign />
      </QueryClientProvider>,
    );
    expect(screen.getByRole<HTMLSelectElement>('combobox').value).toBe('7');
    expect(unsavedChanges.any()).toBe(false);
  });

  it('mutarea portofoliului cu agentul de destinație ales', () => {
    type Agents = ComponentProps<typeof MovePortfolioForm>['agents'];
    const one = { id: 1, name: 'Agent Unu', isActive: true } as unknown as Agents[number];
    const two = { id: 2, name: 'Agent Doi', isActive: true } as unknown as Agents[number];
    show(<MovePortfolioForm agent={one} agents={[one, two]} onDone={nothing} />);
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '2' } });
    expect(unsavedChanges.any()).toBe(true);
  });

  it('linia de preț în curs de completare', () => {
    const list = { id: 1, currencyCode: 'RON', pricesIncludeVat: false, kind: 1 } as unknown as ComponentProps<typeof LineForm>['list'];
    show(<LineForm list={list} onDone={nothing} />);
    expect(unsavedChanges.any()).toBe(false);
    fireEvent.change(firstTextbox(), { target: { value: '12,50' } });
    expect(unsavedChanges.any()).toBe(true);
  });

  it('grupa aleasă pentru o listă de prețuri nu rămâne aleasă pe altă listă', async () => {
    type List = ComponentProps<typeof AssignGroup>['list'];
    const queryClient = client();
    const view = show(<AssignGroup list={{ id: 1, groupCount: 0 } as unknown as List} />, queryClient);
    await screen.findByRole('option', { name: /G3/ });
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '3' } });
    expect(screen.getByRole<HTMLSelectElement>('combobox').value).toBe('3');
    view.rerender(
      <QueryClientProvider client={queryClient}>
        <AssignGroup list={{ id: 2, groupCount: 0 } as unknown as List} />
      </QueryClientProvider>,
    );
    expect(screen.getByRole<HTMLSelectElement>('combobox').value).toBe('');
  });
});

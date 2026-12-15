import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { AnafConnectionsTab } from './AnafConnectionsTab';
import { browser } from './integrationsApi';

const get = vi.fn();
const post = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
    PUT: (path: string, init: unknown) => put(path, init) as unknown,
  },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const connection = {
  id: 3,
  name: 'Reprezentant Pop',
  environment: 2,
  clientId: 'client-x',
  redirectUri: 'https://erp.exemplu.ro/api/integrations/anaf/callback',
  status: 3,
  isAuthorized: true,
  accessTokenExpiresAt: '2027-03-01T10:00:00Z',
  refreshTokenExpiresAt: '2026-12-30T10:00:00Z',
  authorizedByName: 'Ana Pop',
  authorizedAt: '2025-12-30T10:00:00Z',
  companyCount: 1,
  rowVersion: 'AAAAAAAAB9E=',
};
const companies = [
  {
    companyId: 1,
    companyName: 'Exemplu Distribuție SRL',
    fiscalCode: '18547290',
    connectionId: 3,
    connectionName: 'Reprezentant Pop',
    eInvoiceSendEnabled: true,
    eInvoiceInboxEnabled: false,
    eTransportEnabled: false,
    inboxSyncedUntil: null,
    rowVersion: 'AAAAAAAAB9F=',
  },
];
const settings = {
  callsPerMinute: 500,
  accessRefreshDays: 14,
  reauthorizeAlertDays: 30,
  maxAttempts: 24,
  javaPath: null,
  dukIntegratorFolder: null,
  dukTimeoutSeconds: 120,
  rowVersion: 'AAAAAAAAB9G=',
};

function user(permissions: string[]): CurrentUser {
  return { companyId: 1, permissions, modules: ['Core', 'Integrations'] } as unknown as CurrentUser;
}

function renderTab(permissions = ['Intg.Connection.View', 'Intg.Connection.Manage'], url = '/admin/config/integrari-anaf') {
  render(
    <MemoryRouter initialEntries={[url]}>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <AnafConnectionsTab user={user(permissions)} />
      </QueryClientProvider>
    </MemoryRouter>,
  );
}

describe('Configurare › Integrări ANAF (i1-01)', () => {
  const assign = vi.fn<(url: string) => void>();

  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    put.mockReset();
    get.mockImplementation((path: string) => {
      switch (path) {
        case '/api/integrations/anaf/connections':
          return Promise.resolve(ok([connection]));
        case '/api/integrations/anaf/companies':
          return Promise.resolve(ok(companies));
        case '/api/integrations/anaf/settings':
          return Promise.resolve(ok(settings));
        case '/api/integrations/anaf/connections/{id}/authorize':
          return Promise.resolve(ok({ authorizeUrl: 'https://logincert.anaf.ro/anaf-oauth2/v1/authorize?state=s' }));
        default:
          return Promise.reject(new Error(path));
      }
    });
    vi.spyOn(browser, 'origin').mockReturnValue('https://erp.exemplu.ro');
    vi.spyOn(browser, 'go').mockImplementation(assign);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    assign.mockReset();
  });

  it('arată conexiunea fără secrete și trimite browserul la ANAF pentru autorizare', async () => {
    renderTab();
    const row = (await screen.findByText('Reprezentant Pop', { selector: 'td' })).closest('tr') as HTMLElement;
    expect(within(row).getByText('Expiră curând')).toBeInTheDocument();
    expect(within(row).getByText('Producție')).toBeInTheDocument();
    expect(within(row).getByText('30.12.2026')).toBeInTheDocument();
    // Secretul nu vine din API si nu are camp afisat in afara formularului de modificare.
    expect(document.querySelector('input[type="password"]')).toBeNull();

    await userEvent.click(within(row).getByRole('button', { name: 'Conectează la ANAF' }));
    await waitFor(() => expect(assign).toHaveBeenCalledWith('https://logincert.anaf.ro/anaf-oauth2/v1/authorize?state=s'));
    expect(get).toHaveBeenCalledWith('/api/integrations/anaf/connections/{id}/authorize', { params: { path: { id: 3 } } });
  });

  it('creează o conexiune cu adresa de callback a instalării și secretul introdus', async () => {
    post.mockResolvedValue(ok({ ...connection, id: 4, name: 'Nouă', status: 1, isAuthorized: false }));
    renderTab();
    await userEvent.click(await screen.findByRole('button', { name: 'Adaugă conexiune' }));
    await userEvent.type(screen.getByLabelText('Nume'), 'Nouă');
    await userEvent.type(screen.getByLabelText('Client id'), 'client-n');
    await userEvent.type(screen.getByLabelText(/Secretul clientului/), 'S3CRET');
    expect(screen.getByLabelText(/Adresa de callback/)).toHaveValue('https://erp.exemplu.ro/api/integrations/anaf/callback');
    const form = screen.getByText('Conexiune ANAF nouă').closest('.card') as HTMLElement;
    await userEvent.click(within(form).getByRole('button', { name: 'Salvează' }));

    await waitFor(() =>
      expect(post).toHaveBeenCalledWith('/api/integrations/anaf/connections', {
        body: {
          id: null,
          name: 'Nouă',
          environment: 1,
          clientId: 'client-n',
          clientSecret: 'S3CRET',
          redirectUri: 'https://erp.exemplu.ro/api/integrations/anaf/callback',
          rowVersion: null,
        },
      }),
    );
    expect(await screen.findByText('Nouă', { selector: 'td' })).toBeInTheDocument();
  });

  it('pornește serviciile pe firma curentă cu versiunea ei', async () => {
    put.mockResolvedValue(ok({ ...companies[0], eInvoiceInboxEnabled: true, rowVersion: 'AAAAAAAAB9H=' }));
    renderTab();
    await userEvent.click(await screen.findByLabelText('Descărcarea facturilor primite'));
    const card = screen.getByText(/Firma curentă/).closest('.card') as HTMLElement;
    await userEvent.click(within(card).getByRole('button', { name: 'Salvează' }));
    await waitFor(() =>
      expect(put).toHaveBeenCalledWith('/api/integrations/anaf/companies/current', {
        body: { connectionId: 3, eInvoiceSendEnabled: true, eInvoiceInboxEnabled: true, eTransportEnabled: false, rowVersion: 'AAAAAAAAB9F=' },
      }),
    );
  });

  it('afișează rezultatul întoarcerii de la ANAF', async () => {
    renderTab(undefined, '/admin/config/integrari-anaf?anaf=error&code=INTG_OAUTH_STATE_INVALID');
    expect(await screen.findByRole('alert')).toHaveTextContent('nu a putut fi verificată');
  });

  it('fără dreptul de administrare totul este doar citire', async () => {
    renderTab(['Intg.Connection.View']);
    await screen.findByText('Reprezentant Pop', { selector: 'td' });
    expect(screen.queryByRole('button', { name: 'Conectează la ANAF' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Adaugă conexiune' })).toBeNull();
    expect(await screen.findByLabelText(/Apeluri pe minut/)).toBeDisabled();
  });
});

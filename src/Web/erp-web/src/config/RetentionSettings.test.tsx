import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { RetentionSettings } from './RetentionSettings';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const defaults = { outboxDays: 30, idempotencyHours: 24, loginEventDays: 365, readNotificationDays: 90, reportAttachmentDays: 30 };
const current = {
  outboxDays: 60,
  idempotencyHours: 48,
  loginEventDays: 730,
  readNotificationDays: 90,
  reportAttachmentDays: 14,
  defaults,
  rowVersion: 'AAAAAAAAB9E=',
};

function renderCard() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RetentionSettings />
    </QueryClientProvider>,
  );
}

describe('Configurare › Setări › Păstrarea datelor tehnice', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    get.mockResolvedValue({ data: current, response: new Response(null, { status: 200 }) });
  });

  it('arată duratele salvate cu valorile implicite și salvează cu versiunea citită', async () => {
    put.mockResolvedValue({ data: current, response: new Response(null, { status: 200 }) });
    renderCard();

    expect(await screen.findByText('Mesaje interne procesate (zile)')).toBeInTheDocument();
    expect(screen.getByText('Jurnalul autentificărilor (zile)')).toBeInTheDocument();
    expect(screen.getAllByText('Implicit: 30')).toHaveLength(2);
    expect(screen.getByText('Implicit: 365')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));

    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put).toHaveBeenCalledWith('/api/core/settings/retention', {
      body: { outboxDays: 60, idempotencyHours: 48, loginEventDays: 730, readNotificationDays: 90, reportAttachmentDays: 14, rowVersion: 'AAAAAAAAB9E=' },
    });
  });

  it('eroarea 400 a serverului ajunge pe câmpul ei', async () => {
    put.mockResolvedValue({
      error: {
        title: 'Datele trimise nu sunt valide.',
        status: 400,
        code: 'CORE_VALIDATION',
        errors: { loginEventDays: ['Valoarea este între 365 și 3650 zile.'] },
      },
      response: new Response(null, { status: 400 }),
    });
    renderCard();

    await userEvent.click(await screen.findByRole('button', { name: 'Salvează' }));

    expect(await screen.findByText('Valoarea este între 365 și 3650 zile.')).toBeInTheDocument();
  });
});

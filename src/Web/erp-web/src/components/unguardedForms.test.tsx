import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { CloseChecklistSettings } from '../finance/CloseChecklistSettings';
import { StockReportsTab } from '../inventory/StockConfigTabs';
import { t } from '../i18n';
import { unsavedChanges } from './UnsavedChanges';

// Două formulare de configurare care pierdeau fără întrebare ce era scris în ele (UI-18, R235 c).

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string) => get(path) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

vi.mock('./Notifier', () => ({ useNotifier: () => ({ notify: () => undefined }) }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

function show(element: ReactElement) {
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{element}</QueryClientProvider>);
}

beforeEach(() => {
  get.mockReset();
  put.mockReset();
});

afterEach(() => unsavedChanges.clear());

it('pasul nou al listei de închidere: modificare nesalvată cât are ceva scris, curată după adăugare', async () => {
  const checklist = { autoSoftCloseDay: null, steps: [] };
  put.mockResolvedValue(ok(checklist));
  show(<CloseChecklistSettings checklist={checklist} />);
  expect(unsavedChanges.any()).toBe(false);

  const [code, name] = screen.getAllByRole('textbox');
  await userEvent.type(code as HTMLElement, 'PAS');
  expect(unsavedChanges.any()).toBe(true);
  await userEvent.type(name as HTMLElement, 'Pas propriu');
  await userEvent.click(screen.getByRole('button', { name: t('close.addStep') }));
  await waitFor(() => expect(unsavedChanges.any()).toBe(false));
  expect(put).toHaveBeenCalledOnce();
});

it('intervalele de vechime ale stocului: modificare nesalvată până la salvare', async () => {
  const buckets = [{ fromDays: 0, depreciationPct: '0' }];
  get.mockImplementation((path: string) => (path === '/api/inventory/aging-buckets' ? Promise.resolve(ok(buckets)) : new Promise(() => undefined)));
  put.mockResolvedValue(ok(buckets));
  show(<StockReportsTab />);
  const percent = await screen.findByRole('textbox', { name: t('inv.cfg.depreciationPct') });
  expect(unsavedChanges.any()).toBe(false);

  await userEvent.type(percent, '5');
  expect(unsavedChanges.any()).toBe(true);
  await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
  await waitFor(() => expect(unsavedChanges.any()).toBe(false));
});

import { screen, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';

import { isoToday } from '../users/userModel';
import { PartnerFinancePage } from './PartnerFinancePage';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

const daysFromToday = (days: number) => new Date(Date.parse(isoToday()) + days * 86_400_000).toISOString().slice(0, 10);

describe('fișa financiară a partenerului', () => {
  // R254: prima rată e achitată, deci factura nu mai e restantă de la scadența ei.
  it('scadența și întârzierea unei facturi în rate sunt ale ratei neachitate', async () => {
    const invoice = (id: number, dueDate: string, nextDueDate: string) => ({
      openItemId: id,
      role: 1,
      kind: 1,
      documentNo: `F-${String(id)}`,
      documentDate: daysFromToday(-60),
      dueDate,
      nextDueDate,
      currencyCode: 'RON',
      amount: '900.00',
      openAmount: '600.00',
      eInvoiceStatus: 0,
      vatAmount: '0.00',
      rowVersion: 'AAAA',
    });
    showScreen(<PartnerFinancePage />, {
      path: '/partener/:id',
      at: '/partener/7',
      reads: {
        '/api/core/partners/{id}': { id: 7, name: 'Partener', code: 'P7' },
        '/api/finance/partners/{partnerId}/open-items': [
          invoice(1, daysFromToday(-30), daysFromToday(-10)),
          invoice(2, daysFromToday(-30), daysFromToday(20)),
          invoice(3, daysFromToday(-30), isoToday()),
        ],
      },
    });
    const row = async (id: number) => within((await screen.findByText(`F-${String(id)}`)).closest('tr') as HTMLElement);
    const ro = (iso: string) => iso.split('-').reverse().join('.');
    expect((await row(1)).getByText(t('settle.days', { count: 10 }))).toBeVisible();
    expect((await row(1)).getByText(ro(daysFromToday(-10)))).toBeVisible();
    expect((await row(2)).getByText(t('settle.inTerm'))).toBeVisible();
    expect((await row(3)).getByText(t('settle.dueToday'))).toBeVisible();
  });
});

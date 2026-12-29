import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { VatJournalPage } from './DeclarationsPages';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

const row = (id: number, documentNumber: string, vatRon: string, deductibleVatRon: string | null) => ({
  id,
  documentNumber,
  documentDate: '2026-11-05',
  exigibilityDate: '2026-11-05',
  partnerName: 'Furnizor',
  partnerFiscalCode: 'RO1',
  partnerCountryCode: 'RO',
  operationTypeCode: 'A-S21',
  vatRateCode: 'S21',
  vatRatePercent: '21.00',
  baseRon: '200.00',
  vatRon,
  isVatOnCollection: false,
  isReversal: false,
  entryId: id,
  eInvoiceStatus: 1,
  deductionPercent: '100.00',
  deductibleVatRon,
});

describe('jurnalele de TVA', () => {
  it('TVA-ul dedus apare sub TVA numai pe rândul la care diferă de el (R209)', async () => {
    showScreen(<VatJournalPage />, {
      reads: {
        '/api/finance/vat-journal': {
          year: 2026,
          month: 11,
          direction: 2,
          totals: [],
          rows: [row(1, 'FF-DIFERIT', '42.00', '31.50'), row(2, 'FF-EGAL', '42.00', '42.00'), row(3, 'DECONT', '42.00', null)],
        },
        '/api/finance/tax-waiting-documents': [],
      },
    });
    expect((await screen.findByText('FF-DIFERIT')).closest('tr')).toHaveTextContent(t('tax.deductedVat', { amount: '31,50' }));
    expect(screen.getAllByText(/^TVA dedus/)).toHaveLength(1);
  });
});

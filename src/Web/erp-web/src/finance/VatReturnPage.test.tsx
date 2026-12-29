import { fireEvent, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { VatReturnPage } from './DeclarationsPages';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

const line = (columnCode: string, calculatedValue: string) => ({
  rowCode: 'A-IMP-E',
  columnCode,
  label: 'Import scutit',
  isManual: false,
  calculatedValue,
  manualValue: null,
  originalValue: null,
});
const document = (documentNumber: string, entryId: number | null, entryNumber: string | null, baseRon: string) => ({
  entryId,
  entryNumber,
  sourceDocumentType: 'Purchasing.ImportCustomsDeclaration',
  documentNumber,
  documentDate: '2026-11-05',
  partnerName: 'Ningbo Test Co.',
  partnerFiscalCode: null,
  operationTypeCode: 'A-IMP-E',
  baseRon,
  vatRon: '0.00',
});

/** Decontul deschis pe documentele rândului „Import scutit”. */
async function showDocuments(documents: readonly ReturnType<typeof document>[]) {
  showScreen(<VatReturnPage />, {
    reads: {
      '/api/finance/tax-returns': 5,
      '/api/finance/tax-returns/{id}': {
        id: 5,
        formCode: 'D300',
        formName: 'Decont de TVA',
        kind: 1,
        status: 1,
        periodFrom: '2026-11-01',
        periodTo: '2026-11-30',
        rowVersion: 'V1',
        lines: [line('BASE', '1200.00'), line('VAT', '0.00')],
        comparison: [],
        files: [],
        issues: [],
      },
      '/api/finance/tax-returns/{id}/rows/{rowCode}/documents': documents,
    },
  });
  fireEvent.click(await screen.findByRole('button', { name: t('tax.showDocuments') }));
}

describe('decontul de TVA', () => {
  afterEach(() => vi.restoreAllMocks());

  it('validarea și stornarea aceleiași declarații fără notă, cu numele furnizorului schimbat între ele, sunt două rânduri diferite (R211)', async () => {
    const errors = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    await showDocuments([
      document('DVI-FARA-NOTA', null, null, '700.00'),
      { ...document('DVI-FARA-NOTA', null, null, '-700.00'), partnerName: 'Ningbo Test Holding' },
    ]);
    expect(await screen.findAllByText('DVI-FARA-NOTA', { exact: false })).toHaveLength(2);
    expect(errors.mock.calls.filter((c) => String(c[0]).includes('same key'))).toEqual([]);
  });

  it('declarația vamală fără notă contabilă apare între documentele rândului fără legătură spre notă (R211)', async () => {
    await showDocuments([document('DVI-FARA-NOTA', null, null, '700.00'), document('DVI-CU-NOTA', 41, 'IMP-7', '500.00')]);
    const row = async (documentNumber: string) => within((await screen.findByText(documentNumber, { exact: false })).closest('tr') as HTMLElement);
    expect((await row('DVI-FARA-NOTA')).queryByRole('link')).toBeNull();
    expect((await row('DVI-CU-NOTA')).getByRole('link', { name: 'IMP-7' })).toHaveAttribute('href', '/finante/contabilitate/note/41');
  });
});

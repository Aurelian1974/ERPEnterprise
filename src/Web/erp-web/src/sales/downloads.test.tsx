import { fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { AssetSaleInvoicePage } from '../fixedAssets/AssetSaleInvoicesPage';
import { t } from '../i18n';
import { held, showScreen } from '../testing/formHarness';
import { InvoicePage } from './InvoicesPages';
import { SalesOrderPage } from './OrdersPages';
import { ProformaPage } from './ProformasPages';
import { QuotePage } from './QuotesPages';
import { SalesMarginPage } from './ReportsPages';

// PDF-urile, XML-ul e-Factura și exportul marjei nu scriu nimic: cât se pregătește fișierul, ecranul rămâne liber (UI-18, R236-5).

const downloadFile = vi.hoisted(() => vi.fn<() => Promise<unknown>>());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', async (original) => ({ ...(await original<object>()), downloadFile }));
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/SavedViews', () => ({ SavedViews: () => null }));
vi.mock('../purchasing/DocumentTrailPanel', () => ({ DocumentTrailPanel: () => null }));

afterEach(() => {
  unsavedChanges.clear();
  downloadFile.mockReset();
});

const header = {
  id: 1,
  number: '1',
  docDate: '2026-12-20',
  status: 3,
  kind: 1,
  revision: 0,
  partnerId: 3,
  partnerName: 'Client',
  currencyCode: 'RON',
  netAmount: '100',
  vatAmount: '21',
  totalAmount: '121',
  totalAmountRon: '121',
  amountDue: '121',
  advanceSettledAmount: '0',
  paidAmount: '0',
  transactionCode: 'TR',
  createdByName: 'Ana',
  eInvoiceStatus: 2,
  salesOrderId: 4,
  rowVersion: 'V1',
};
const document = { header, lines: [], vat: [], sends: [], dueDates: [], payments: [] };
const total = { qtyBase: '0', netAmountRon: '0', collectedAmountRon: '0' };
const me = { userId: 1, modules: ['Sales'], permissions: ['Sales.EInvoice.View'] };

const XML = '/api/sales/invoices/{id}/e-invoice/xml';
const cases: readonly (readonly [name: string, screen: ReactElement, read: string, button: string])[] = [
  ['oferta', <QuotePage key="q" />, '/api/sales/quotes/{id}', t('sales.doc.pdf')],
  ['comanda', <SalesOrderPage key="o" />, '/api/sales/orders/{id}', t('sales.doc.pdf')],
  ['proforma', <ProformaPage key="p" />, '/api/sales/proformas/{id}', t('sales.doc.pdf')],
  ['factura', <InvoicePage key="i" />, '/api/sales/invoices/{id}', t('sales.doc.pdf')],
  ['factura mijloacelor fixe', <AssetSaleInvoicePage key="a" />, '/api/sales/asset-sale-invoices/{id}', t('sales.doc.pdf')],
  ['XML-ul e-Factura', <InvoicePage key="x" />, '/api/sales/invoices/{id}', t('sales.einv.xml')],
  ['exportul marjei', <SalesMarginPage key="m" />, '/api/sales/reports/sales-margin', t('sales.an.exportXlsx')],
];

describe('descărcarea nu blochează ecranul', () => {
  it.each(cases)('%s', async (_, element, path, name) => {
    const { gate, open } = held();
    const xml = vi.fn(() => gate.then(() => ({ errors: ['Lipsește CIF'], fileName: 'f.xml', xml: '' })));
    downloadFile.mockReturnValue(gate);
    const answer = path.endsWith('sales-margin') ? { groupBy: 1, rows: [], total, showsMargin: false, costChanges: [] } : document;
    const read = vi.fn(() => answer);
    showScreen(element, { reads: { '/api/core/me': me, [path]: read, [XML]: xml }, path: '/fisa/:id', at: '/fisa/1' });
    const button = await screen.findByRole<HTMLButtonElement>('button', { name });
    const reads = read.mock.calls.length;
    fireEvent.click(button);
    await waitFor(() => expect(button.disabled).toBe(true));
    expect(downloadFile.mock.calls.length + xml.mock.calls.length).toBe(1);
    expect(screenLock.isLocked()).toBe(false);
    await open();
    await waitFor(() => expect(button.disabled).toBe(false));
    expect(read).toHaveBeenCalledTimes(reads);
  });
});

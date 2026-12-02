import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// Datele demonstrative ale bazei de dezvoltare (build/dev-sample-data.sql): firma EXD (1), furnizorul P-2026-000001 (1), gestiunea G01 (2), articolul stocabil
// A-2026-000001 „Lanterna” (varianta 1), fara lot.
const company = 1;
const supplier = 1;
const warehouse = 2;
const variant = 1;

async function headers(page: Page) {
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

/** Un NIR manual validat, prin API; întoarce NIR-ul (linia cu UM-ul, valoarea și TVA-ul). */
async function validatedReceipt(page: Page, qty: number, price: number) {
  const h = await headers(page);
  const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });
  const created = await page.request.post('/api/purchasing/receipts', {
    headers: h,
    data: {
      id: null, transactionTypeId: null, partnerId: supplier, depotId: null, warehouseId: warehouse, receiptDate: today, currencyCode: 'RON', docKind: 1,
      supplierDocNo: `E2E ${Date.now()}`, supplierDocDate: today, notes: null, rowVersion: null,
      lines: [{ id: null, itemVariantId: variant, uomId: null, countedQty: qty, refusedQty: null, unitPrice: price, discountPct: null, vatRateId: null, costCenterId: null,
        projectId: null, closeSourceRemainder: false, overToleranceReason: null, notes: null, tracking: null }],
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  const { id } = (await created.json()) as { id: number };
  const validated = await page.request.post(`/api/purchasing/receipts/${id}/validate`, { headers: h });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  const detail = await page.request.get(`/api/purchasing/receipts/${id}`, { headers: h });
  return (await detail.json()) as { lines: { uomId: number; netAmountRon: number; vatAmountRon: number }[] };
}

/** Rândul din catalogul furnizorului cu codul lui, ca e-Factura să găsească articolul sigur (A1 4.3). */
async function catalogCode(page: Page, uomId: number, code: string) {
  const saved = await page.request.post('/api/purchasing/supplier-items', {
    headers: await headers(page),
    data: { id: null, partnerId: supplier, itemVariantId: variant, allCompanies: false, supplierCode: code, supplierName: 'Lanternă LED', gtin: null, purchaseUomId: uomId,
      minOrderQty: null, orderMultiple: null, leadTimeDays: null, isPreferred: false, countryOfOriginCode: null, source: 1, isActive: true, rowVersion: null },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
}

function invoiceXml(number: string, fiscalCode: string, code: string, qty: number, price: number, net: number, vat: number): string {
  const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });
  return `<?xml version="1.0" encoding="UTF-8"?>
<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
         xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
  <cbc:ID>${number}</cbc:ID><cbc:IssueDate>${today}</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>RON</cbc:DocumentCurrencyCode>
  <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>RO${fiscalCode}</cbc:CompanyID></cac:PartyTaxScheme></cac:Party></cac:AccountingSupplierParty>
  <cac:TaxTotal><cbc:TaxAmount currencyID="RON">${vat.toFixed(2)}</cbc:TaxAmount></cac:TaxTotal>
  <cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount currencyID="RON">${net.toFixed(2)}</cbc:TaxExclusiveAmount>
    <cbc:TaxInclusiveAmount currencyID="RON">${(net + vat).toFixed(2)}</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="RON">${(net + vat).toFixed(2)}</cbc:PayableAmount>
  </cac:LegalMonetaryTotal>
  <cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:InvoicedQuantity unitCode="H87">${qty}</cbc:InvoicedQuantity>
    <cbc:LineExtensionAmount currencyID="RON">${net.toFixed(2)}</cbc:LineExtensionAmount>
    <cac:Item><cbc:Name>Lanternă LED</cbc:Name><cac:SellersItemIdentification><cbc:ID>${code}</cbc:ID></cac:SellersItemIdentification></cac:Item>
    <cac:Price><cbc:PriceAmount currencyID="RON">${price}</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
</Invoice>`;
}

test('e-Factura încărcată în inbox se potrivește cu NIR-ul, se înregistrează ca FF-EF și se validează din fișa facturii', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const receipt = await validatedReceipt(page, 4, 25);
  const line = receipt.lines[0];
  const code = `E2E-LANT-${Date.now()}`;
  await catalogCode(page, line.uomId, code);
  const partner = (await (await page.request.get(`/api/core/partners/${supplier}`, { headers: await headers(page) })).json()) as { fiscalCode: string };
  const number = `E2E FA ${Date.now()}`;
  const xml = invoiceXml(number, partner.fiscalCode.replace(/^RO/i, ''), code, 4, 25, line.netAmountRon, line.vatAmountRon);

  // Inbox-ul (a5-01): încărcarea XML-ului creează elementul „Gata”, cu articolul găsit sigur și NIR-ul propus.
  await page.goto('/achizitii/facturi/inbox');
  await expect(page.getByRole('heading', { level: 1, name: 'Inbox e-Factura' })).toBeVisible();
  await page.getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)').setInputFiles({ name: 'factura.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost adăugată în inbox.' })).toBeVisible();
  const detail = page.getByRole('region', { name: `Factura ${number}` });
  await expect(detail.getByText('Gata', { exact: true })).toBeVisible();
  await expect(detail.getByRole('row', { name: /Lanternă LED/ })).toContainText('sigur');
  await expect(detail.getByRole('row', { name: /Lanternă LED/ })).toContainText('NIR');

  // Aceeași factură încărcată a doua oară e refuzată (53402).
  await page.getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)').setInputFiles({ name: 'alt-nume.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  await expect(page.getByText(/deja în inbox/)).toBeVisible();

  // Înregistrarea deschide fișa facturii (a5-06), în ciornă, cu sursa NIR și indexul SPV.
  await detail.getByRole('button', { name: 'Înregistrează factura' }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText(`Factură ${number}`);
  await expect(page.getByText('Ciornă', { exact: true })).toBeVisible();
  await expect(page.getByText(/primită prin e-Factura/)).toBeVisible();
  const row = page.getByRole('row', { name: /A-2026-000001/ });
  await expect(row).toContainText('NIR');
  await expect(row).toContainText('Potrivită');

  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText(/Factură FF/);
  await expect(page.getByText('Validată', { exact: true })).toBeVisible();

  // Lista facturilor (a5-05) o conține printre cele validate.
  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'Facturi de furnizor' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Facturi de furnizor' })).toBeVisible();
  await page.getByRole('button', { name: 'Validate' }).click();
  await expect(page.getByRole('row', { name: new RegExp(number) })).toBeVisible();
});

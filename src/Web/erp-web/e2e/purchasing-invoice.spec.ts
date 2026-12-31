import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime, todayRo } from './helpers';
import { apiHeaders, company, newItem, purchasingData, validatedReceipt, type PurchasingData } from './purchasing-fixture';

/** Rândul din catalogul furnizorului cu codul lui, ca e-Factura să găsească articolul sigur (A1 4.3). */
async function catalogCode(page: Page, data: PurchasingData, uomId: number, code: string) {
  const saved = await page.request.post('/api/purchasing/supplier-items', {
    headers: await apiHeaders(page),
    data: {
      id: null,
      partnerId: data.supplier.id,
      itemVariantId: data.variant,
      allCompanies: false,
      supplierCode: code,
      supplierName: 'Lanternă LED',
      gtin: null,
      purchaseUomId: uomId,
      minOrderQty: null,
      orderMultiple: null,
      leadTimeDays: null,
      isPreferred: false,
      countryOfOriginCode: null,
      source: 1,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
}

/** TVA-ul liniei ca în CIUS-RO: categoria și procentul; motivul scutirii stă în totalul de TVA al categoriei. */
interface XmlVat {
  readonly category: string;
  readonly pct: number;
  readonly reason?: string;
}

function invoiceXml(
  day: string,
  number: string,
  fiscalCode: string,
  code: string,
  qty: number,
  price: number,
  net: number,
  vat: number,
  tax: XmlVat = { category: 'S', pct: 21 },
): string {
  const reason = tax.reason === undefined ? '' : `<cbc:TaxExemptionReasonCode>${tax.reason}</cbc:TaxExemptionReasonCode>`;
  const scheme = '<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>';
  return `<?xml version="1.0" encoding="UTF-8"?>
<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
         xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
  <cbc:ID>${number}</cbc:ID><cbc:IssueDate>${day}</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>RON</cbc:DocumentCurrencyCode>
  <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme><cbc:CompanyID>RO${fiscalCode}</cbc:CompanyID></cac:PartyTaxScheme></cac:Party></cac:AccountingSupplierParty>
  <cac:TaxTotal><cbc:TaxAmount currencyID="RON">${vat.toFixed(2)}</cbc:TaxAmount>
    <cac:TaxSubtotal><cbc:TaxableAmount currencyID="RON">${net.toFixed(2)}</cbc:TaxableAmount><cbc:TaxAmount currencyID="RON">${vat.toFixed(2)}</cbc:TaxAmount>
      <cac:TaxCategory><cbc:ID>${tax.category}</cbc:ID><cbc:Percent>${tax.pct}</cbc:Percent>${reason}${scheme}</cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>
  <cac:LegalMonetaryTotal><cbc:TaxExclusiveAmount currencyID="RON">${net.toFixed(2)}</cbc:TaxExclusiveAmount>
    <cbc:TaxInclusiveAmount currencyID="RON">${(net + vat).toFixed(2)}</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="RON">${(net + vat).toFixed(2)}</cbc:PayableAmount>
  </cac:LegalMonetaryTotal>
  <cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:InvoicedQuantity unitCode="H87">${qty}</cbc:InvoicedQuantity>
    <cbc:LineExtensionAmount currencyID="RON">${net.toFixed(2)}</cbc:LineExtensionAmount>
    <cac:Item><cbc:Name>Lanternă LED</cbc:Name><cac:SellersItemIdentification><cbc:ID>${code}</cbc:ID></cac:SellersItemIdentification>
      <cac:ClassifiedTaxCategory><cbc:ID>${tax.category}</cbc:ID><cbc:Percent>${tax.pct}</cbc:Percent>${scheme}</cac:ClassifiedTaxCategory></cac:Item>
    <cac:Price><cbc:PriceAmount currencyID="RON">${price}</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
</Invoice>`;
}

test('e-Factura încărcată în inbox se potrivește cu NIR-ul, se înregistrează ca FF-EF și se validează din fișa facturii', async ({ page }) => {
  // Contarea facturii o face Worker-ul, din outbox.
  test.setTimeout(150_000);
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const data = await purchasingData(page);
  const receipt = await validatedReceipt(page, data, 4, 25);
  const line = receipt.lines[0];
  const code = `E2E-LANT-${Date.now()}`;
  await catalogCode(page, data, line.uomId, code);
  const number = `E2E FA ${Date.now()}`;
  // Ziua facturii se citește o singură dată: jurnalul se caută în luna ei, și dacă rularea trece de miezul nopții.
  const day = todayRo();
  const xml = invoiceXml(day, number, data.supplier.fiscalCode, code, 4, 25, Number(line.netAmountRon), Number(line.vatAmountRon));

  // Inbox-ul (a5-01): încărcarea XML-ului creează elementul „Gata”, cu articolul găsit sigur și NIR-ul propus.
  await page.goto('/achizitii/facturi/inbox');
  await expect(page.getByRole('heading', { level: 1, name: 'Inbox e-Factura' })).toBeVisible();
  await page
    .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
    .setInputFiles({ name: 'factura.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost adăugată în inbox.' })).toBeVisible();
  const detail = page.getByRole('region', { name: `Factura ${number}` });
  await expect(detail.getByText('Gata', { exact: true })).toBeVisible();
  await expect(detail.getByRole('row', { name: /Lanternă LED/ })).toContainText('sigur');
  await expect(detail.getByRole('row', { name: /Lanternă LED/ })).toContainText('NIR');

  // Aceeași factură încărcată a doua oară e refuzată (53402).
  await page
    .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
    .setInputFiles({ name: 'alt-nume.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  await expect(page.getByText(/deja în inbox/)).toBeVisible();

  // Înregistrarea deschide fișa facturii (a5-06), în ciornă, cu sursa NIR și indexul SPV.
  await detail.getByRole('button', { name: 'Înregistrează factura' }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText(`Factură ${number}`);
  await expect(page.getByText('Ciornă', { exact: true })).toBeVisible();
  await expect(page.getByText(/primită prin e-Factura/)).toBeVisible();
  const row = page.getByRole('row', { name: new RegExp(data.itemCode) });
  await expect(row).toContainText('NIR');
  await expect(row).toContainText('Potrivită');

  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  const heading = page.getByRole('heading', { level: 1 });
  await expect(heading).toContainText(/^Factură \S+-\d{4}-\d{6}$/);
  const invoiceNumber = ((await heading.textContent()) ?? '').replace('Factură ', '').trim();
  await expect(page.getByText('Validată', { exact: true })).toBeVisible();

  // Lista facturilor (a5-05) o conține printre cele validate.
  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'Facturi de furnizor' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Facturi de furnizor' })).toBeVisible();
  // Registrul e paginat pe server: căutarea după numărul furnizorului o aduce singură, cu totalul căutării.
  await page.getByRole('button', { name: 'Validate' }).click();
  await page.getByRole('searchbox', { name: 'Număr, numărul furnizorului sau furnizor…' }).fill(number);
  await expect(page.getByRole('row', { name: new RegExp(number) })).toBeVisible();
  await expect(page.getByText('1–1 din 1')).toBeVisible();

  // Factura pentru marfa din NIR ajunge, după contarea ei de către Worker, în jurnalul de cumpărări, cu baza și TVA-ul ei (R209).
  const [year, month] = day.split('-').map(Number);
  const headers = await apiHeaders(page);
  await expect
    .poll(
      async () => {
        const journal = await page.request.get(`/api/finance/vat-journal?year=${year}&month=${month}&direction=2`, { headers });
        expect(journal.ok(), await journal.text()).toBeTruthy();
        return ((await journal.json()) as { rows: { documentNumber: string }[] }).rows.some((r) => r.documentNumber === invoiceNumber);
      },
      { timeout: 90_000, intervals: [500, 1_000, 2_000] },
    )
    .toBe(true);
  await page.goto('/finante/declaratii/jurnale-tva');
  await page.getByLabel('Luna').fill(day.slice(0, 7));
  await page.getByRole('button', { name: 'Jurnal de cumpărări' }).click();
  const journalRow = page.getByRole('row', { name: new RegExp(invoiceNumber) });
  await expect(journalRow).toContainText('A-S21');
  await expect(journalRow).toContainText('100,00');
  await expect(journalRow).toContainText('21,00');
  await expect(journalRow).not.toContainText('TVA dedus');
});

test('e-Factura unui serviciu fără NIR sau comandă se înregistrează cu TVA-ul scris de furnizor și se validează (R303)', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  // Articolul are cota de 21%; furnizorul facturează scutit, cu motiv.
  const base = await purchasingData(page);
  const service = await newItem(page, `Chirie E2E ${Date.now()}`, false);
  const code = `E2E-CHIRIE-${Date.now()}`;
  await catalogCode(page, { ...base, ...service }, service.baseUomId, code);
  const number = `E2E CH ${Date.now()}`;
  const xml = invoiceXml(todayRo(), number, base.supplier.fiscalCode, code, 1, 1500, 1500, 0, { category: 'E', pct: 0, reason: 'VATEX-EU-135' });

  await page.goto('/achizitii/facturi/inbox');
  await page
    .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
    .setInputFiles({ name: 'chirie.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  const detail = page.getByRole('region', { name: `Factura ${number}` });
  const line = detail.getByRole('row', { name: /Lanternă LED/ });
  await expect(line).toContainText('sigur');
  await expect(line).toContainText('Scutit');
  await expect(line).toContainText('VATEX-EU-135 · Scutire pentru operațiuni financiare și închirieri');

  await detail.getByRole('button', { name: 'Înregistrează factura' }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText(`Factură ${number}`);
  await expect(page.getByRole('row', { name: new RegExp(service.itemCode) })).toContainText('1.500,00');
  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByText('Validată', { exact: true })).toBeVisible();
});

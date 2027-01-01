import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { pick, signInFirstTime, todayRo } from './helpers';
import { apiHeaders, company, newItem, purchasingData, validatedReceipt, type PurchasingData } from './purchasing-fixture';
import { pickPartner } from './sales-fixture';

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

/** Un EAN-13 nefolosit, cu cifra de control GS1. */
function newEan13(): string {
  const body = `20${String(Date.now()).slice(-10)}`;
  const sum = Array.from(body, Number).reduce((total, digit, i) => total + digit * (i % 2 === 0 ? 1 : 3), 0);
  return `${body}${(10 - (sum % 10)) % 10}`;
}

/** TVA-ul liniei ca în CIUS-RO: categoria și procentul; motivul scutirii stă în totalul de TVA al categoriei. */
interface XmlVat {
  readonly category: string;
  readonly pct: number;
  readonly reason?: string;
}

/** O linie a furnizorului; fără cod, e-Factura o poartă numai cu denumirea. */
interface XmlLine {
  readonly name: string;
  readonly code?: string;
  readonly gtin?: string;
  readonly qty: number;
  readonly price: number;
  readonly net: number;
}

function invoiceXml(day: string, number: string, fiscalCode: string, lines: readonly XmlLine[], vat: number, tax: XmlVat = { category: 'S', pct: 21 }): string {
  const net = lines.reduce((sum, line) => sum + line.net, 0);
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
${lines
  .map(
    (line, i) => `  <cac:InvoiceLine><cbc:ID>${i + 1}</cbc:ID><cbc:InvoicedQuantity unitCode="H87">${line.qty}</cbc:InvoicedQuantity>
    <cbc:LineExtensionAmount currencyID="RON">${line.net.toFixed(2)}</cbc:LineExtensionAmount>
    <cac:Item><cbc:Name>${line.name}</cbc:Name>${line.code === undefined ? '' : `<cac:SellersItemIdentification><cbc:ID>${line.code}</cbc:ID></cac:SellersItemIdentification>`}
      ${line.gtin === undefined ? '' : `<cac:StandardItemIdentification><cbc:ID schemeID="0160">${line.gtin}</cbc:ID></cac:StandardItemIdentification>`}
      <cac:ClassifiedTaxCategory><cbc:ID>${tax.category}</cbc:ID><cbc:Percent>${tax.pct}</cbc:Percent>${scheme}</cac:ClassifiedTaxCategory></cac:Item>
    <cac:Price><cbc:PriceAmount currencyID="RON">${line.price}</cbc:PriceAmount></cac:Price></cac:InvoiceLine>`,
  )
  .join('\n')}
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
  const lantern = { name: 'Lanternă LED', code, qty: 4, price: 25, net: Number(line.netAmountRon) };
  const xml = invoiceXml(day, number, data.supplier.fiscalCode, [lantern], Number(line.vatAmountRon));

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

test('e-Factura unui serviciu fără NIR sau comandă se înregistrează cu TVA-ul scris de furnizor, se corectează și se validează (R303, R315)', async ({
  page,
}) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  // Articolul are cota de 21%; furnizorul facturează scutit, cu motiv.
  const base = await purchasingData(page);
  const service = await newItem(page, `Chirie E2E ${Date.now()}`, false);
  const code = `E2E-CHIRIE-${Date.now()}`;
  await catalogCode(page, { ...base, ...service }, service.baseUomId, code);
  const number = `E2E CH ${Date.now()}`;
  const rent = { name: 'Chirie spațiu', code, qty: 1, price: 1500, net: 1500 };
  const xml = invoiceXml(todayRo(), number, base.supplier.fiscalCode, [rent], 0, { category: 'E', pct: 0, reason: 'VATEX-EU-135' });

  await page.goto('/achizitii/facturi/inbox');
  await page
    .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
    .setInputFiles({ name: 'chirie.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  const detail = page.getByRole('region', { name: `Factura ${number}` });
  const line = detail.getByRole('row', { name: /Chirie spațiu/ });
  await expect(line).toContainText('sigur');
  await expect(line).toContainText('Scutit');
  await expect(line).toContainText('VATEX-EU-135 · Scutire pentru operațiuni financiare și închirieri');

  await detail.getByRole('button', { name: 'Înregistrează factura' }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText(`Factură ${number}`);
  await expect(page.getByRole('row', { name: new RegExp(service.itemCode) })).toContainText('1.500,00');

  // Articolul greșit se schimbă pe ciornă, deși factura n-are nicio sursă; cota și totalul rămân ale documentului (R315).
  const other = await newItem(page, `Chirie depozit E2E ${Date.now()}`, false);
  await page.getByRole('link', { name: 'Modifică' }).click();
  const edited = page.locator('table.order-lines tbody tr').first();
  await pick(page, edited.locator('.variant-picker'), other.itemCode);
  await expect(edited.getByLabel('UM', { exact: true })).not.toHaveValue('');
  await expect(page.getByText('Fără TVA 1.500,00 · TVA 0,00 · Total 1.500,00 RON')).toBeVisible();
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('row', { name: new RegExp(other.itemCode) })).toContainText('1.500,00');

  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByText('Validată', { exact: true })).toBeVisible();
});

test('liniile necunoscute din e-Factura se potrivesc împreună cu un articol, iar factura următoare vine gata (R312)', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const { supplier } = await purchasingData(page);
  // Denumirile sunt ale rulării: învățate la alt furnizor, ar veni ca propunere, nu nepotrivite.
  const stamp = Date.now();
  const pastry = await newItem(page, `Patiserie E2E ${stamp}`, false);
  const lines = [
    { name: `Croissant ${stamp}`, qty: 10, price: 5, net: 50 },
    { name: `Covrig ${stamp}`, qty: 20, price: 2.5, net: 50 },
  ];
  await page.goto('/achizitii/facturi/inbox');
  const upload = async (number: string) => {
    await page.getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)').setInputFiles({
      name: 'patiserie.xml',
      mimeType: 'text/xml',
      buffer: Buffer.from(invoiceXml(todayRo(), number, supplier.fiscalCode, lines, 21), 'utf8'),
    });
    return page.getByRole('region', { name: `Factura ${number}` });
  };

  const detail = await upload(`E2E PT1 ${Date.now()}`);
  await expect(detail.getByText('Potrivit parțial', { exact: true })).toBeVisible();
  await expect(detail.getByText('nepotrivit')).toHaveCount(2);
  await detail.getByRole('checkbox', { name: 'Alege toate liniile' }).check();
  const form = detail.getByRole('group', { name: 'Potrivește liniile alese' });
  await expect(form.getByRole('checkbox', { name: 'Ține minte pentru acest furnizor' })).toBeChecked();
  await pick(page, form.locator('.variant-picker'), pastry.itemCode);
  // UM-ul vine după citirea articolului; fără el potrivirea nu pleacă.
  await expect(form.getByLabel('UM', { exact: true })).not.toHaveValue('');
  await form.getByRole('button', { name: 'Potrivește', exact: true }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Liniile alese au fost potrivite.' })).toBeVisible();
  await expect(detail.getByText('Gata', { exact: true })).toBeVisible();
  await expect(detail.getByText('ales manual')).toHaveCount(2);
  await expect(form).toHaveCount(0);

  // Factura următoare, cu aceleași denumiri, vine gata singură și păstrează liniile furnizorului.
  const next = await upload(`E2E PT2 ${Date.now()}`);
  await expect(next.getByText('Gata', { exact: true })).toBeVisible();
  await expect(next.getByText('după denumirea din catalogul furnizorului')).toHaveCount(2);
  await next.getByRole('button', { name: 'Înregistrează factura' }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  await expect(page.getByRole('row', { name: new RegExp(pastry.itemCode) })).toHaveCount(2);
  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
});

test('articolul care lipsește se creează din linia e-Facturii, iar linia și factura următoare se potrivesc cu el (R314)', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const { supplier } = await purchasingData(page);
  const gtin = newEan13();
  const name = `Telemea E2E ${gtin}`;
  await page.goto('/achizitii/facturi/inbox');
  const upload = async (number: string) => {
    const xml = invoiceXml(todayRo(), number, supplier.fiscalCode, [{ name, gtin, qty: 4, price: 25, net: 100 }], 11, { category: 'S', pct: 11 });
    await page
      .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
      .setInputFiles({ name: 'telemea.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
    return page.getByRole('region', { name: `Factura ${number}` });
  };

  const detail = await upload(`E2E TL1 ${Date.now()}`);
  await expect(detail.getByText('nepotrivit')).toHaveCount(1);
  await detail.getByRole('checkbox', { name: 'Alege toate liniile' }).check();
  await detail.getByRole('button', { name: '+ Articol nou' }).click();
  const card = detail.getByRole('form', { name: 'Articol nou' });
  await expect(card.getByLabel('Denumire *')).toHaveValue(name);
  await expect(card.getByLabel('Cod de bare')).toHaveValue(gtin);
  await card.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Liniile alese au fost potrivite.' })).toBeVisible();
  await expect(card).toHaveCount(0);
  await expect(detail.getByRole('row', { name: new RegExp(name) })).toContainText('ales manual');

  // Articolul are codul de bare și cota scrise de furnizor.
  const found = await page.request.get(`/api/core/items?Search=${gtin}`, { headers: await apiHeaders(page) });
  expect(found.ok(), await found.text()).toBeTruthy();
  const { items } = (await found.json()) as { items: { name: string; vatPercent: string }[] };
  expect(items.map((i) => [i.name, Number(i.vatPercent)])).toEqual([[name, 11]]);

  const next = await upload(`E2E TL2 ${Date.now()}`);
  const line = next.getByRole('row', { name: new RegExp(name) });
  await expect(line).toContainText('sigur');
  await expect(line).toContainText('după codul de bare');
});

test('marfa cumpărată fără comandă și fără NIR intră în stoc la validarea facturii din inbox, în gestiunea aleasă (R313)', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const data = await purchasingData(page);
  const headers = await apiHeaders(page);
  const goods = await newItem(page, `Pix E2E ${Date.now()}`);
  const code = `E2E-PIX-${Date.now()}`;
  await catalogCode(page, { ...data, ...goods }, goods.baseUomId, code);
  const number = `E2E PX ${Date.now()}`;
  const xml = invoiceXml(todayRo(), number, data.supplier.fiscalCode, [{ name: 'Pix albastru', code, qty: 10, price: 3, net: 30 }], 6.3);

  await page.goto('/achizitii/facturi/inbox');
  await page
    .getByLabel('Încarcă e-Factura (XML sau ZIP din SPV)')
    .setInputFiles({ name: 'pixuri.xml', mimeType: 'text/xml', buffer: Buffer.from(xml, 'utf8') });
  const detail = page.getByRole('region', { name: `Factura ${number}` });
  await expect(detail.getByRole('row', { name: /Pix albastru/ })).toContainText('sigur');
  await detail.getByLabel('Gestiunea în care intră marfa').selectOption(String(data.warehouse));
  await detail.getByRole('button', { name: 'Înregistrează factura' }).click();

  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  const reception = page.getByRole('region', { name: 'Recepția' });
  await expect(reception).toContainText('E2E-ACH · Depozit E2E Achiziții');
  await expect(reception.getByRole('row', { name: new RegExp(goods.itemCode) })).toContainText('10');
  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată, iar marfa a intrat în stoc cu' })).toBeVisible();
  await expect(reception).toHaveCount(0);

  await page.getByRole('link', { name: 'NIR-ul făcut din factură' }).click();
  await expect(page).toHaveURL(/\/achizitii\/receptii\/\d+$/);
  await expect(page.getByText('Validat', { exact: true })).toBeVisible();
  await expect(page.getByRole('row', { name: new RegExp(goods.itemCode) }).first()).toBeVisible();
  const receiptId = page.url().split('/').pop() ?? '';
  const receipt = await page.request.get(`/api/purchasing/receipts/${receiptId}`, { headers });
  expect(receipt.ok(), await receipt.text()).toBeTruthy();
  const { header, lines } = (await receipt.json()) as {
    header: { warehouseId: number; supplierDocNo: string | null };
    lines: { itemVariantId: number; acceptedQty: string; unitPrice: string }[];
  };
  expect([header.warehouseId, header.supplierDocNo]).toEqual([data.warehouse, number]);
  expect(lines.map((l) => [l.itemVariantId, Number(l.acceptedQty), Number(l.unitPrice)])).toEqual([[goods.variant, 10, 3]]);
});

test('factura de energie se scrie de mână, cu centru de cost și total de control, și se validează (R315)', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const { supplier } = await purchasingData(page);
  const headers = await apiHeaders(page);
  const partner = await page.request.get(`/api/core/partners/${supplier.id}`, { headers });
  const supplierName = ((await partner.json()) as { name: string }).name;
  const stamp = Date.now();
  const energy = await newItem(page, `Energie E2E ${stamp}`, false);
  const costCenter = `E2E-EN-${stamp}`;
  const created = await page.request.post('/api/core/dimensions', {
    headers,
    data: {
      id: null,
      companyId: company,
      dimensionType: 'COST_CENTER',
      code: costCenter,
      name: 'Sediu E2E',
      parentId: null,
      responsibleUserId: null,
      validFrom: null,
      validTo: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();

  await page.goto('/achizitii/facturi');
  await page.getByRole('link', { name: 'Factură nouă' }).click();
  await pickPartner(page, page.locator('.order-header'), supplier.fiscalCode, supplierName);
  const number = `E2E EN ${stamp}`;
  await page.getByLabel('Numărul facturii').fill(number);
  const line = page.locator('table.order-lines tbody tr').first();
  await pick(page, line.locator('.variant-picker'), energy.itemCode);
  await expect(line.getByLabel('UM', { exact: true })).not.toHaveValue('');
  await line.getByLabel('Cantitate').fill('1500');
  await line.getByLabel('Preț fără TVA').fill('0,75');
  await line.getByLabel('Centru de cost').selectOption({ label: `${costCenter} · Sediu E2E` });
  // Totalul e calculat de server; cel scris greșit de pe factură se vede înainte de salvare.
  await expect(page.getByText('Fără TVA 1.125,00 · TVA 236,25 · Total 1.361,25 RON')).toBeVisible();
  const control = page.getByLabel('Totalul de pe factură, cu TVA');
  await control.fill('1361,2');
  await expect(page.getByText(/diferă de cel calculat \(1\.361,25 RON\)/)).toBeVisible();
  await control.fill('1361,25');
  await expect(page.getByText(/diferă de cel calculat/)).toHaveCount(0);
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost salvată în ciornă.' })).toBeVisible();

  // Fișa ciornei: centrul de cost e pe linie, iar „Modifică” deschide aceeași factură.
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);
  // Furnizorul din România nu are date de comerț exterior: fișa nu arată o citire eșuată.
  await page.waitForLoadState('networkidle');
  await expect(page.getByText('Datele nu au putut fi încărcate')).toHaveCount(0);
  await expect(page.getByRole('row', { name: new RegExp(energy.itemCode) })).toContainText(costCenter);
  await page.getByRole('link', { name: 'Modifică' }).click();
  await expect(page.getByRole('heading', { name: `Modifică factura ${number}` })).toBeVisible();
  await expect(line.getByLabel('Cantitate')).toHaveValue('1500');
  await page.getByLabel('Observații').fill('Decembrie');
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/achizitii\/facturi\/\d+$/);

  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Modifică' })).toHaveCount(0);
});

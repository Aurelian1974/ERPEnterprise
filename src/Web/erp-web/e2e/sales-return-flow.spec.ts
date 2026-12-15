import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';
import { apiHeaders, company, purchasingData, validatedReceipt } from './purchasing-fixture';

// Vanzari V6: fluxul returului de la client din interfata (RC-AV din aviz si RC-MAN fara aviz): salvarea, autorizarea, receptia in gestiunea de retur,
// decizia de calitate si nota de credit. Stocul vine dintr-un NIR al fixture-ului Achizitiilor; avizul se creeaza si se valideaza prin API.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

const toast = (page: Page, text: string | RegExp) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });

async function customer(page: Page, headers: Record<string, string>): Promise<{ id: number; name: string }> {
  const name = `Client Retur E2E ${Date.now().toString(36).toUpperCase()} SRL`;
  const created = await page.request.post('/api/core/partners', {
    headers,
    data: {
      id: null,
      code: null,
      name,
      partnerType: 1,
      fiscalCode: newFiscalCode(),
      isCustomer: true,
      isSupplier: false,
      partnerGroupId: null,
      vatPayer: true,
      vatOnCollection: false,
      anafInactive: false,
      tradeRegisterNo: null,
      address: 'Str. Horea 3',
      city: 'Cluj-Napoca',
      countyCode: 'CJ',
      countryCode: 'RO',
      postalCode: null,
      phone: null,
      email: null,
      intraGroupCompanyId: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  return { id: ((await created.json()) as { id: number }).id, name };
}

/** Gestiunea de retur „E2E-RET” (destinatia Retururi de la clienti), creata la prima rulare si asociata gestiunii fixture-ului. */
async function returnWarehouse(page: Page, headers: Record<string, string>, warehouseId: number) {
  const found = await page.request.get('/api/inventory/warehouses?Search=E2E-RET', { headers });
  expect(found.ok(), await found.text()).toBeTruthy();
  const list = (await found.json()) as { warehouses: { id: number; code: string }[]; lookups: { locations: { id: number }[] } };
  let returnId = list.warehouses.find((w) => w.code === 'E2E-RET')?.id;
  if (returnId === undefined) {
    const created = await page.request.post('/api/inventory/warehouses', {
      headers,
      data: {
        id: null,
        code: 'E2E-RET',
        name: 'Retururi E2E',
        locationId: list.lookups.locations[0]?.id ?? null,
        kind: 1,
        valuationBasis: 1,
        retailPriceListId: null,
        thirdPartyId: null,
        negativeStockPolicy: null,
        defaultCostCenterId: null,
        deliveryOrderMode: 0,
        returnWarehouseId: null,
        purpose: 2,
        rowVersion: null,
      },
    });
    expect(created.ok(), await created.text()).toBeTruthy();
    returnId = ((await created.json()) as { id: number }).id;
  }
  const detail = await page.request.get(`/api/inventory/warehouses/${warehouseId}`, { headers });
  expect(detail.ok(), await detail.text()).toBeTruthy();
  const w = (await detail.json()) as Record<string, unknown>;
  if (w.returnWarehouseId === returnId) return;
  const saved = await page.request.put(`/api/inventory/warehouses/${warehouseId}`, {
    headers,
    data: {
      id: warehouseId,
      code: w.code,
      name: w.name,
      locationId: w.locationId,
      kind: w.kind,
      valuationBasis: w.valuationBasis,
      retailPriceListId: w.retailPriceListId,
      thirdPartyId: w.thirdPartyId,
      negativeStockPolicy: w.negativeStockPolicy,
      defaultCostCenterId: w.defaultCostCenterId,
      deliveryOrderMode: w.deliveryOrderMode,
      returnWarehouseId: returnId,
      purpose: w.purpose,
      rowVersion: w.rowVersion,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
}

/** Alege din lista cu cautare (Syncfusion): deschide lista, scrie textul, confirma randul focalizat. */
async function pick(page: Page, picker: string, text: string) {
  await page.waitForLoadState('networkidle');
  await page.locator(`.${picker} .e-ddl`).first().click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(text, { delay: 30 });
  await expect(popup.locator('li.e-item-focus')).toHaveCount(1);
  await expect(popup.locator('li.e-item-focus')).toContainText(text);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
}

async function chooseReason(page: Page) {
  const reason = page.getByLabel('Motiv *');
  await reason.selectOption({ index: 1 });
}

/** Autorizeaza, receptioneaza cantitatea anuntata si repune marfa in stoc; intoarce pagina pe retur. */
async function approveReceiveRestock(page: Page) {
  await page.getByRole('button', { name: 'Autorizează' }).click();
  await expect(toast(page, 'Returul a fost autorizat.')).toBeVisible();
  await page.getByRole('button', { name: 'Recepționează' }).click();
  await expect(page.getByText('Recepționat la')).toBeVisible();
  await page
    .getByLabel(/^Decizie /)
    .first()
    .selectOption({ label: 'Repune în stoc' });
  await page.getByRole('button', { name: 'Salvează deciziile' }).click();
  await expect(toast(page, /Deciziile (de calitate )?au fost salvate/)).toBeVisible();
}

test('Returul din aviz (RC-AV): se alege avizul clientului, se autorizează, se recepționează, se repune în stoc și se generează nota de credit', async ({
  page,
}) => {
  await page.goto('/');
  const data = await purchasingData(page);
  await validatedReceipt(page, data, 10, 20);
  const headers = await apiHeaders(page);
  const client = await customer(page, headers);
  await returnWarehouse(page, headers, data.warehouse);
  // Firma de test primeste setarile si seriile Vanzarilor la prima deschidere (ca ecranul de setari).
  const settings = await page.request.get('/api/sales/settings', { headers });
  expect(settings.ok(), await settings.text()).toBeTruthy();
  const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });
  const saved = await page.request.post('/api/sales/delivery-notes', {
    headers,
    data: {
      id: null,
      transactionTypeId: null,
      docDate: today,
      partnerId: client.id,
      deliveryPointId: null,
      warehouseId: data.warehouse,
      currencyCode: 'RON',
      customerOrderRef: null,
      shippingMethodId: null,
      carrierPartnerId: null,
      vehicleNo: null,
      trailerNo: null,
      driverName: null,
      delegateName: null,
      delegateIdDocument: null,
      packagesCount: null,
      netWeightKg: null,
      grossWeightKg: null,
      printValues: true,
      noteToCustomer: null,
      lines: [
        { salesOrderLineId: null, itemVariantId: data.variant, uomId: null, qty: '4', unitPrice: '50', discountPct: null, customerItemCode: null, lots: null },
      ],
      rowVersion: null,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
  const note = (await saved.json()) as { id: number; rowVersion: string };
  const validated = await page.request.post(`/api/sales/delivery-notes/${note.id}/validate`, { headers, data: { id: note.id, rowVersion: note.rowVersion } });
  expect(validated.ok(), await validated.text()).toBeTruthy();

  // Avizul se factureaza (FV-AV): nota de credit se face numai pentru cantitatea facturata; cea nefacturata inchide returul fara nota.
  const types = await page.request.get('/api/core/transaction-types', { headers });
  expect(types.ok(), await types.text()).toBeTruthy();
  const fvAv = ((await types.json()) as { transactions: { id: number; code: string; isActive: boolean }[] }).transactions.find(
    (x) => x.code === 'FV-AV' && x.isActive,
  );
  expect(fvAv, 'tranzacția FV-AV').toBeDefined();
  const detail = await page.request.get(`/api/sales/delivery-notes/${note.id}`, { headers });
  expect(detail.ok(), await detail.text()).toBeTruthy();
  const noteLine = ((await detail.json()) as { lines: { id: number }[] }).lines[0]?.id;
  const generated = await page.request.post('/api/sales/invoices/generate', {
    headers,
    data: {
      transactionTypeId: fvAv?.id,
      picks: [{ sourceDocumentType: 'Sales.DeliveryNote', sourceDocumentId: note.id, sourceLineId: noteLine, qty: '4', amount: null, amountRon: null }],
      docDate: null,
      invoiceId: null,
      rowVersion: null,
    },
  });
  expect(generated.ok(), await generated.text()).toBeTruthy();
  const invoice = (await generated.json()) as { id: number; rowVersion: string };
  const invoiced = await page.request.post(`/api/sales/invoices/${invoice.id}/validate`, { headers, data: { id: invoice.id, rowVersion: invoice.rowVersion } });
  expect(invoiced.ok(), await invoiced.text()).toBeTruthy();

  await page.goto('/vanzari/retururi');
  await page.getByRole('button', { name: 'Retur nou' }).click();
  await pick(page, 'partner-picker', client.name);
  await page.getByRole('button', { name: 'Alege' }).first().click();
  await expect(page).toHaveURL(new RegExp(`/vanzari/retururi/nou\\?aviz=${note.id}$`));

  // Fara motiv si cantitate peste rest: erorile apar si nimic nu se trimite.
  await page
    .getByLabel(/^Cantitate returnată /)
    .first()
    .fill('5');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByText('Câmpul este obligatoriu.')).toBeVisible();
  await expect(page.getByText(/Cantitate între 0 și 4/)).toBeVisible();
  await chooseReason(page);
  await page
    .getByLabel(/^Cantitate returnată /)
    .first()
    .fill('2');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page).toHaveURL(/\/vanzari\/retururi\/\d+$/);

  await approveReceiveRestock(page);
  // Cantitatea facturata se crediteaza: nota de credit se genereaza in ciorna odata cu decizia (setarea implicita a firmei), legata de retur.
  await expect(toast(page, 'Deciziile au fost salvate; nota de credit a fost generată în ciornă.')).toBeVisible();
  await page.getByRole('link', { name: 'ciornă' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  await expect(page.locator('section.card', { has: page.getByRole('heading', { name: 'Nota de credit' }) })).toContainText('Retur');
});

test('Returul fără aviz (RC-MAN): cere gestiunea și explicația, intră la costul introdus și parcurge autorizarea și recepția', async ({ page }) => {
  await page.goto('/');
  const data = await purchasingData(page);
  const headers = await apiHeaders(page);
  await returnWarehouse(page, headers, data.warehouse);
  const client = await customer(page, headers);

  await page.goto('/vanzari/retururi');
  await page.getByRole('button', { name: 'Retur nou' }).click();
  await pick(page, 'partner-picker', client.name);
  await page.getByRole('button', { name: 'Retur fără aviz (RC-MAN)' }).click();
  await expect(page.getByRole('heading', { name: 'Retur fără aviz (RC-MAN)' })).toBeVisible();

  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByText('Returul fără aviz cere explicația scrisă a motivului.')).toBeVisible();
  await expect(page.getByText('Scrieți cantitatea returnată pe cel puțin o linie.')).toBeVisible();

  await chooseReason(page);
  await page.getByRole('combobox', { name: 'Gestiune' }).selectOption(String(data.warehouse));
  await page.getByLabel('Explicație *').fill('Marfă primită fără aviz, verificată la recepție');
  await pick(page, 'variant-picker', data.itemCode);
  await page.getByLabel('Cantitate returnată 1').fill('3');
  await page.getByLabel('Cost unitar 1').fill('12,5');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page).toHaveURL(/\/vanzari\/retururi\/\d+$/);
  await expect(page.getByText('Fără aviz sursă')).toBeVisible();

  await approveReceiveRestock(page);
  await expect(page.locator('table.simple tbody tr').first()).toContainText('12,5');
});

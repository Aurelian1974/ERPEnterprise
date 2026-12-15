import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';

// Datele demonstrative ale bazei de dezvoltare (build/dev-sample-data.sql): firma EXD (1).
const company = 1;

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

test('Configurare › Vânzări: setările firmei se salvează, iar nomenclatoarele arată modalitățile de plată cu codul UNCL', async ({ page }) => {
  await page.goto('/admin/config/vanzari-generale');
  await expect(page.getByRole('heading', { name: 'Vânzări', exact: true })).toBeVisible();
  const row = page.locator('label.setting-row', { hasText: 'Valabilitatea ofertei' }).locator('input');
  const current = await row.inputValue();
  await row.fill(current === '30' ? '31' : '30');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByRole('status')).toContainText('Modificările au fost salvate.');

  await page.goto('/admin/config/vanzari-nomenclatoare');
  await expect(page.getByRole('cell', { name: 'OP', exact: true })).toBeVisible();
  await expect(page.getByText('42 · ', { exact: false }).first()).toBeVisible();
  await page.getByRole('tab', { name: 'Grupe comerciale' }).click();
  await expect(page.getByRole('cell', { name: 'HORECA', exact: true })).toBeVisible();
});

test('Agenți și zone: o zonă nouă apare în arbore; Clienți: condițiile unui client nou se salvează din fișa de vânzări', async ({ page }) => {
  const code = `E2E${Date.now().toString(36).slice(-6).toUpperCase()}`;
  await page.goto('/vanzari/agenti');
  await page.getByRole('tab', { name: 'Zone' }).click();
  await page.getByRole('button', { name: '+ Zonă' }).click();
  await page.getByLabel('Cod *').fill(code);
  await page.getByLabel('Denumire *').fill(`Zona ${code}`);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByRole('status')).toContainText('Modificările au fost salvate.');
  await expect(page.getByRole('cell', { name: new RegExp(code) })).toBeVisible();

  // Un client nou, creat prin API cu sesiunea paginii; condițiile lui se creează la prima salvare din ecran.
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
  const groups = await page.request.get('/api/sales/nomenclatures/1', { headers });
  expect(groups.ok(), await groups.text()).toBeTruthy();
  const horeca = ((await groups.json()) as { id: number; code: string }[]).find((g) => g.code === 'HORECA');
  expect(horeca).toBeDefined();
  const created = await page.request.post('/api/core/partners', {
    headers,
    data: {
      id: null,
      code: null,
      name: `Client E2E ${code} SRL`,
      partnerType: 1,
      fiscalCode: newFiscalCode(),
      isCustomer: true,
      isSupplier: false,
      partnerGroupId: null,
      vatPayer: false,
      vatOnCollection: false,
      anafInactive: false,
      tradeRegisterNo: null,
      address: 'Str. Memorandumului 1',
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
  const { id } = (await created.json()) as { id: number };
  const saved = await page.request.put(`/api/sales/customers/${id}/terms`, {
    headers,
    data: {
      partnerId: id,
      customerGroupId: horeca?.id,
      salesChannelId: null,
      currencyCode: 'RON',
      paymentTermDays: null,
      paymentMethodId: null,
      creditLimitAmount: '5000',
      creditCheckMode: null,
      overdueBlockDays: null,
      cashOnly: false,
      payerPartnerId: null,
      salesAgentId: null,
      salesZoneId: null,
      shippingMethodId: null,
      defaultWarehouseId: null,
      invoiceGrouping: 1,
      requiresCustomerOrderRef: false,
      requiresCustomerItemCodes: false,
      printCustomerNames: false,
      printValuesOnDeliveryNote: true,
      allowPartialDelivery: true,
      reservationPriority: 5,
      requiredAdvancePct: null,
      consignmentReportFrequency: null,
      incoterm: null,
      incotermPlace: null,
      transportModeCode: null,
      transactionNatureCode: null,
      defaultQuoteTransactionTypeId: null,
      defaultOrderTransactionTypeId: null,
      defaultDeliveryTransactionTypeId: null,
      defaultInvoiceTransactionTypeId: null,
      emailOnValidation: null,
      invoiceEmail: null,
      isBlocked: false,
      blockReason: null,
      notes: null,
      rowVersion: null,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();

  await page.goto('/vanzari/clienti');
  await page.getByRole('searchbox', { name: 'Filtrează lista…' }).fill(code);
  await page.getByRole('button', { name: `Client E2E ${code} SRL` }).click();
  await expect(page.getByText('Condițiile clientului în firmă')).toBeVisible();
  await expect(page.getByText('Limită de credit', { exact: true })).toBeVisible();
  await page.getByLabel('Termen de plată (zile)').fill('75');
  await page.getByRole('button', { name: 'Salvează' }).click();
  // Peste pragul firmei (60 de zile) salvarea trece cu avertizare (Legea 72/2013).
  await expect(page.getByRole('status')).toContainText('Modificările au fost salvate.');
  await expect(page.getByRole('status')).toContainText('Termenul de plată');
});

import { expect, type Locator, type Page } from '@playwright/test';
import { newFiscalCode } from './helpers';

// Datele comune ale testelor de vanzari pe baza de dezvoltare (build/dev-sample-data.sql), firma EXD (1).
export const company = 1;
export const toast = (page: Page, text: string | RegExp) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });

/**
 * Vanzarile firmei, initializate: baza demonstrativa nu trece prin evenimentul de firma, deci setarile implicite, seriile si lista
 * BAZA apar la prima citire a setarilor. Un test care are nevoie de ele le cere singur, ca sa nu depinda de ordinea suitei.
 */
export async function ensureSalesSettings(page: Page): Promise<void> {
  const settings = await page.request.get('/api/sales/settings', { headers: { 'X-Company-Id': String(company) } });
  expect(settings.ok(), await settings.text()).toBeTruthy();
}

/** Un client nou (persoana juridica din Cluj, cu conditiile de vanzare), creat prin API cu sesiunea paginii. */
export async function newCustomer(page: Page): Promise<{ id: number; name: string; code: string }> {
  const code = `E2E${Date.now().toString(36).slice(-6).toUpperCase()}`;
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
  const groups = await page.request.get('/api/sales/nomenclatures/1', { headers });
  expect(groups.ok(), await groups.text()).toBeTruthy();
  const group = ((await groups.json()) as { id: number; code: string }[])[0];
  const name = `${code} Client Facturare SRL`;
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
      customerGroupId: group?.id,
      salesChannelId: null,
      currencyCode: 'RON',
      paymentTermDays: 30,
      paymentMethodId: null,
      creditLimitAmount: null,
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
      invoiceSplitDays: '10,20',
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
  return { id, name, code };
}

/** Alege clientul in lista cu cautare (Syncfusion): deschide lista, scrie codul unic, alege randul. */
export async function pickPartner(page: Page, scope: Locator, code: string, name: string) {
  await page.waitForLoadState('networkidle');
  await scope.locator('.partner-picker .e-ddl').first().click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup).toBeVisible();
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(code, { delay: 30 });
  const focused = popup.locator('li.e-item-focus');
  await expect(focused).toHaveCount(1);
  await expect(focused).toContainText(name);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
  await expect(scope.locator('.partner-picker input').first()).toHaveValue(name);
}

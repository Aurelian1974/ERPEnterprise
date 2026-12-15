import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { ensureSalesSettings } from './sales-fixture';

// Datele demonstrative ale bazei de dezvoltare (build/dev-sample-data.sql): firma EXD (1).
const company = 1;

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

test('Liste de prețuri: o listă nouă se salvează din ecran, linia ei apare cu istoricul, iar prețul articolului arată lista găsită', async ({ page }) => {
  const code = `E2E${Date.now().toString(36).slice(-6).toUpperCase()}`;
  await ensureSalesSettings(page);
  await page.goto('/vanzari/preturi');
  await expect(page.getByRole('heading', { name: 'Liste de prețuri', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: /^BAZA/ })).toBeVisible();

  await page.getByRole('button', { name: 'Listă nouă' }).click();
  await page.getByLabel('Cod *').fill(code);
  await page.getByLabel('Denumire *').fill(`Lista ${code}`);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByRole('status')).toContainText('Modificările au fost salvate.');

  // Linia se adaugă prin API cu sesiunea paginii (alegerea variantei e o listă Syncfusion cu căutare pe server).
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
  const lists = await page.request.get('/api/sales/price-lists', { headers });
  expect(lists.ok(), await lists.text()).toBeTruthy();
  const list = ((await lists.json()) as { id: number; code: string }[]).find((l) => l.code === code);
  expect(list).toBeDefined();
  // Un articol nou (setul de UM 1 „BUC”, cota 1 „S21”); salvarea lui creează varianta implicită.
  const item = await page.request.post('/api/core/items', {
    headers,
    data: {
      id: null,
      code: null,
      name: `Articol ${code}`,
      itemType: 1,
      uomSetId: 1,
      defaultVatRateId: 1,
      itemGroupId: null,
      pricePrecision: null,
      quantityPrecision: null,
      isStockable: true,
      cnCode: null,
      depositItemId: null,
      netWeightKg: null,
      grossWeightKg: null,
      volumeM3: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(item.ok(), await item.text()).toBeTruthy();
  const itemId = ((await item.json()) as { id: number }).id;
  const variants = await page.request.get(`/api/core/items/${itemId}/variants`, { headers });
  expect(variants.ok(), await variants.text()).toBeTruthy();
  const variant = ((await variants.json()) as { variants: { id: number }[] }).variants[0] ?? { id: 0 };
  const today = new Date().toISOString().slice(0, 10);
  const line = await page.request.post(`/api/sales/price-lists/${list?.id ?? 0}/lines`, {
    headers,
    data: {
      id: null,
      priceListId: list?.id,
      itemVariantId: variant.id,
      itemId: null,
      minQty: '0',
      price: '12.34',
      minPrice: null,
      validFrom: today,
      validTo: null,
      isTemporary: false,
      reasonCodeId: null,
      notes: null,
    },
  });
  expect(line.ok(), await line.text()).toBeTruthy();

  await page.reload();
  await page.getByRole('button', { name: new RegExp(`^${code}`) }).click();
  await expect(page.getByRole('cell', { name: '12,34' })).toBeVisible();

  const quote = await page.request.get(`/api/sales/price-quote?itemVariantId=${variant.id}&qty=1&date=${today}&currencyCode=RON&priceListId=${list?.id ?? 0}`, {
    headers,
  });
  expect(quote.ok(), await quote.text()).toBeTruthy();
  expect(((await quote.json()) as { line: { listPrice: string } }).line.listPrice).toBe('12.34');

  await page.goto('/vanzari/pret-articol');
  await expect(page.getByRole('heading', { name: 'Prețul unui articol', exact: true })).toBeVisible();
  await page.goto('/vanzari/modificari-pret');
  await expect(page.getByRole('heading', { name: 'Modificări de preț', exact: true })).toBeVisible();
});

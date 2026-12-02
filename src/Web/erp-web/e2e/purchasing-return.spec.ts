import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// Datele demonstrative ale bazei de dezvoltare (build/dev-sample-data.sql): firma EXD (1), furnizorul P-2026-000001 (1), gestiunea G01 (2), articolul stocabil
// A-2026-000001 „Lanterna” (varianta 1), fara lot.
const company = 1;
const supplier = 1;
const warehouse = 2;
const variant = 1;

/** Un NIR manual validat, creat prin API cu sesiunea paginii (cookie-ul, tokenul antiforgery, firma EXD); întoarce Id-ul lui. */
async function validatedReceipt(page: Page, qty: number, price: number): Promise<number> {
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
  const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });
  const created = await page.request.post('/api/purchasing/receipts', {
    headers,
    data: {
      id: null, transactionTypeId: null, partnerId: supplier, depotId: null, warehouseId: warehouse, receiptDate: today, currencyCode: 'RON', docKind: 1,
      supplierDocNo: `E2E ${Date.now()}`, supplierDocDate: today, notes: null, rowVersion: null,
      lines: [{ id: null, itemVariantId: variant, uomId: null, countedQty: qty, refusedQty: null, unitPrice: price, discountPct: null, vatRateId: null, costCenterId: null,
        projectId: null, closeSourceRemainder: false, overToleranceReason: null, notes: null, tracking: null }],
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  const { id } = (await created.json()) as { id: number };
  const validated = await page.request.post(`/api/purchasing/receipts/${id}/validate`, { headers });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  return id;
}

test('returul la furnizor din NIR: cantitatea și motivul pe fișa NIR-ului, apoi validarea dă numărul din seria RT', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  // Firma EXD, fixată înaintea aplicației la fiecare navigare (altfel răspunsul /api/core/me al primei pagini o poate schimba).
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  const receiptId = await validatedReceipt(page, 10, 12.5);

  await page.goto(`/achizitii/receptii/${receiptId}`);
  await expect(page.getByRole('heading', { level: 1 })).toContainText('NIR');
  await page.getByRole('button', { name: 'Retur la furnizor' }).click();

  // Fără cantitate și motiv, returul nu se poate crea.
  const create = page.getByRole('button', { name: 'Creează returul' });
  await expect(create).toBeDisabled();
  await page.getByLabel('Cantitatea de returnat pentru A-2026-000001').fill('3');
  await page.getByLabel('Motivul returului').fill('Carcasă fisurată la 3 bucăți');
  await create.click();

  await expect(page).toHaveURL(/\/achizitii\/retururi\/\d+$/);
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Ciorna returului a fost creată.' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Retur la furnizor #');
  await expect(page.getByText('Ciornă', { exact: true })).toBeVisible();
  const row = page.getByRole('row', { name: /A-2026-000001/ });
  await expect(row).toContainText('12,5');
  await expect(row.getByRole('link')).toContainText('NIR');

  // Cantitatea se poate micșora în ciornă; validarea o salvează întâi.
  await page.getByLabel('Cantitatea de returnat pentru A-2026-000001').fill('2');
  await page.getByRole('button', { name: 'Validează returul' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Returul a fost validat' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText(/Retur la furnizor RT/);
  await expect(page.getByText('Validat', { exact: true })).toBeVisible();
  // Costul ieșirii e costul NIR-ului: 2 × 12,50 = 25,00 lei.
  await expect(row).toContainText('25,00');
  await expect(page.getByRole('button', { name: 'Validează returul' })).toHaveCount(0);

  // Fișa NIR-ului arată returul legat; lista retururilor îl conține.
  await row.getByRole('link').click();
  await expect(page.getByText(/Retururi: RT/)).toBeVisible();
  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'Retururi la furnizor' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Retururi la furnizor' })).toBeVisible();
  await expect(page.getByRole('link', { name: /^RT/ }).first()).toBeVisible();

  // Confirmarea serviciilor pe NIR (A4 4.9) se pornește din Configurare › Achiziții și rămâne salvată.
  await page.goto('/admin/config/achizitii-generale');
  const toggle = page.getByRole('checkbox', { name: /Confirmarea serviciilor pe NIR/ });
  await expect(toggle).toBeVisible();
  const before = await toggle.isChecked();

  await toggle.setChecked(!before);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Setările de achiziții au fost salvate.' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('checkbox', { name: /Confirmarea serviciilor pe NIR/ })).toBeChecked({ checked: !before });

  // Valoarea inițială la loc, ca baza de dezvoltare să rămână neschimbată.
  await page.getByRole('checkbox', { name: /Confirmarea serviciilor pe NIR/ }).setChecked(before);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Setările de achiziții au fost salvate.' }).last()).toBeVisible();
});

import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, purchasingData, validatedReceipt } from './purchasing-fixture';

// R239: „1.500” se poate citi și 1500, și 1,5, deci nicio scriere nu pleacă cât e pe ecran. Ieșirea din câmp, focusul întors și
// regiunea notificărilor se văd numai în browser. Primele două ecrane nu cer date pregătite și nu salvează nimic.
test('Nota manuală: suma „1.500” se explică la ieșirea din câmp și oprește salvarea; „1.500,25” e citită', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/finante/contabilitate/note');
  await page.getByRole('button', { name: '+ Notă manuală' }).click();
  const lines = page.getByRole('region', { name: 'Linii' });
  const amount = lines.getByLabel('Sumă lei').first();
  const message = page.getByRole('status').getByText('„1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.');
  const writes: string[] = [];
  page.on('request', (request) => {
    if (request.method() !== 'GET') {
      writes.push(request.url());
    }
  });

  await amount.pressSequentially('1.500');
  await page.keyboard.press('Tab');
  await expect(message).toBeAttached();
  await expect(amount).not.toBeFocused();

  await page.getByRole('button', { name: 'Salvează ciorna' }).click();
  await expect(amount).toBeFocused();
  await expect(amount).toHaveValue('1.500');
  expect(writes).toEqual([]);

  await amount.fill('1.500,25');
  await page.keyboard.press('Tab');
  await expect(lines.getByText('1.500,25').first()).toBeVisible();
});

test('Lista de prețuri: prețul „1.500” se explică la schimbarea tabului, iar salvarea îl aduce înapoi pe ecran', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/achizitii/furnizori/preturi');
  await page.getByRole('button', { name: 'Listă nouă' }).click();
  // Lista nouă pornește cu o linie goală, în tabul „Linii”.
  const price = page.getByLabel('Preț unitar', { exact: true });
  const message = page.getByRole('status').getByText('„1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.');
  const writes: string[] = [];
  page.on('request', (request) => {
    if (request.method() !== 'GET') {
      writes.push(request.url());
    }
  });

  await price.pressSequentially('1.500');
  await page.getByRole('tab', { name: 'Antet' }).click();
  await expect(message).toBeAttached();
  await expect(price).toHaveCount(0);

  await page.getByRole('tab', { name: /^Linii/ }).click();
  await expect(price).toHaveValue('1.500');
  // Focusul nu mai e în câmp de mult: salvarea îl întoarce, cu ambele scrieri.
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page.getByText('Corectați câmpurile marcate. „1.500” se poate citi în două feluri. Scrieți 1500 sau 1,5.')).toBeVisible();
  await expect(price).toBeFocused();
  expect(writes).toEqual([]);

  await page.getByRole('button', { name: 'Anulează', exact: true }).click();
  await expect(price).toHaveCount(0);
});

// Ordinea dintre închiderea întrebării, redesenarea câmpului și plecarea cererii se vede numai în browser: „1.500”, la care s-a
// renunțat, nu mai oprește anularea.
test('Retur la furnizor: după „Renunț la modificări” ciorna cu „1.500” scris se anulează din primul clic', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const receiptId = (await validatedReceipt(page, data, 10, 12.5)).id;
  await page.goto(`/achizitii/receptii/${receiptId}`);
  await page.getByRole('button', { name: 'Retur la furnizor' }).click();
  const quantity = page.getByLabel(`Cantitatea de returnat pentru ${data.itemCode}`);
  await quantity.fill('3');
  await page.getByLabel('Motivul returului').fill('Ambalaj deteriorat');
  await page.getByRole('button', { name: 'Creează returul' }).click();
  await expect(page).toHaveURL(/\/achizitii\/retururi\/\d+$/);

  await quantity.fill('1.500');
  const writes: string[] = [];
  page.on('request', (request) => {
    if (request.method() !== 'GET') {
      writes.push(new URL(request.url()).pathname);
    }
  });
  const cancel = page.getByRole('button', { name: 'Anulează ciorna' });
  await cancel.click();
  await page.getByRole('button', { name: 'Rămân' }).click();
  await expect(quantity).toHaveValue('1.500');
  expect(writes).toEqual([]);

  await cancel.click();
  await page.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Ciorna returului a fost anulată.' })).toBeVisible();
  await expect(page).toHaveURL(/\/achizitii\/retururi$/);
  expect(writes).toEqual([expect.stringMatching(/^\/api\/purchasing\/returns\/\d+\/cancel$/)]);
});

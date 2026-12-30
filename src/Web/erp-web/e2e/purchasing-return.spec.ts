import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, purchasingData, validatedReceipt } from './purchasing-fixture';

test('returul la furnizor din NIR: cantitatea și motivul pe fișa NIR-ului, apoi validarea dă numărul din seria retururilor', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  // Firma 1, fixată înaintea aplicației la fiecare navigare (altfel răspunsul /api/core/me al primei pagini o poate schimba).
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const receiptId = (await validatedReceipt(page, data, 10, 12.5)).id;

  await page.goto(`/achizitii/receptii/${receiptId}`);
  await expect(page.getByRole('heading', { level: 1 })).toContainText('NIR');
  await page.getByRole('button', { name: 'Retur la furnizor' }).click();

  // Fără cantitate și motiv, returul nu se poate crea.
  const create = page.getByRole('button', { name: 'Creează returul' });
  await expect(create).toBeDisabled();
  await page.getByLabel(`Cantitatea de returnat pentru ${data.itemCode}`).fill('3');
  await page.getByLabel('Motivul returului').fill('Carcasă fisurată la 3 bucăți');
  await create.click();

  await expect(page).toHaveURL(/\/achizitii\/retururi\/\d+$/);
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Ciorna returului a fost creată.' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Retur la furnizor #');
  await expect(page.getByText('Ciornă', { exact: true })).toBeVisible();
  const row = page.getByRole('row', { name: new RegExp(data.itemCode) });
  await expect(row).toContainText('12,5');
  await expect(row.getByRole('link')).toContainText('NIR');

  // Cantitatea se poate micșora în ciornă; validarea o salvează întâi.
  await page.getByLabel(`Cantitatea de returnat pentru ${data.itemCode}`).fill('2');
  await page.getByRole('button', { name: 'Validează returul' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Returul a fost validat' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(/^Retur la furnizor \S+-\d{4}-\d{6}$/);
  const number = ((await page.getByRole('heading', { level: 1 }).textContent()) ?? '').replace('Retur la furnizor ', '').trim();
  await expect(page.getByText('Validat', { exact: true })).toBeVisible();
  // Costul ieșirii e costul NIR-ului: 2 × 12,50 = 25,00 lei.
  await expect(row).toContainText('25,00');
  await expect(page.getByRole('button', { name: 'Validează returul' })).toHaveCount(0);

  // Fișa NIR-ului arată returul legat; lista retururilor îl conține.
  await row.getByRole('link').click();
  await expect(page.getByText(`Retururi: ${number}`)).toBeVisible();
  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'Retururi la furnizor' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Retururi la furnizor' })).toBeVisible();
  await page.getByRole('link', { name: number }).click();

  // Stornarea cere motivul și face un retur nou; marfa revine în gestiune, deci se poate returna din nou toată.
  await page.getByRole('button', { name: 'Stornează' }).click();
  await expect(page.getByRole('button', { name: 'Stornează' }).last()).toBeDisabled();
  await page.getByLabel('Motivul stornării').fill('Marfa a fost găsită bună');
  await page.getByRole('button', { name: 'Stornează' }).last().click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Returul a fost stornat' })).toBeVisible();
  await expect(page.getByText('Stornat', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Stornează' })).toHaveCount(0);
  await page.getByText('Stornat prin').getByRole('link').click();
  await expect(page.getByText('Stornarea returului').getByRole('link', { name: number })).toBeVisible();
  await expect(page.getByText('Validat', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Stornează' })).toHaveCount(0);

  await page.goto(`/achizitii/receptii/${receiptId}`);
  await page.getByRole('button', { name: 'Retur la furnizor' }).click();
  await page.getByLabel(`Cantitatea de returnat pentru ${data.itemCode}`).fill('10');
  await page.getByLabel('Motivul returului').fill('Toată marfa, din nou');
  await page.getByRole('button', { name: 'Creează returul' }).click();
  await expect(page).toHaveURL(/\/achizitii\/retururi\/\d+$/);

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

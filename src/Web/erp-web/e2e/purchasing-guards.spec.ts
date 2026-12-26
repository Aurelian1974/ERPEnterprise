import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, draftReceipt, purchasingData } from './purchasing-fixture';

// UI-18 (R236-6): Achizițiile, în browser: dialogul nativ la plecarea din NIR-ul început, a doua salvare pe aceeași fișă, taburile care
// păstrează ce s-a scris și „Anulează” fără întrebare. Datele sunt reale.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
});

const dialog = (page: Page) => page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
const toast = (page: Page, text: string) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });

test('NIR în ciornă: plecarea întreabă, a doua salvare nu e refuzată, iar validarea trimite și cantitatea nesalvată', async ({ page }) => {
  const id = await draftReceipt(page, await purchasingData(page), 5, 10);
  await page.goto(`/achizitii/receptii/${id}`);
  const counted = page.getByLabel('Numărat', { exact: true });
  await expect(counted).toHaveValue('5');
  await counted.fill('4');
  await page.locator('.crumb').getByRole('link', { name: 'Recepții (NIR)' }).click();
  await expect(dialog(page)).toBeVisible();
  await dialog(page).getByRole('button', { name: 'Rămân' }).click();
  await expect(counted).toHaveValue('4');

  // Alt tab al fișei și înapoi: cantitatea scrisă rămâne.
  const tabs = page.getByRole('tab');
  await tabs.nth(1).click();
  await tabs.first().click();
  await expect(counted).toHaveValue('4');

  const save = page.getByRole('button', { name: 'Salvează', exact: true });
  await save.click();
  await expect(toast(page, 'NIR-ul a fost salvat.')).toBeVisible();
  await expect(save).toBeDisabled();

  // Fișa rămâne pe ecran: a doua salvare pleacă de la versiunea primită la prima.
  await counted.fill('3');
  const secondSave = page.waitForResponse((r) => r.request().method() === 'PUT' && new URL(r.url()).pathname === `/api/purchasing/receipts/${id}`);
  await save.click();
  expect((await secondSave).status()).toBe(200);
  await expect(save).toBeDisabled();
  await expect(counted).toHaveValue('3');
  await expect(page.getByRole('alert')).toHaveCount(0);

  await counted.fill('2');
  await page.getByRole('button', { name: 'Validează NIR-ul' }).click();
  await expect(toast(page, 'NIR-ul a fost validat.')).toBeVisible();
  await expect(dialog(page)).toBeHidden();
  await expect(page.getByLabel('Numărat', { exact: true })).toHaveCount(0);
  await page.locator('.crumb').getByRole('link', { name: 'Recepții (NIR)' }).click();
  await expect(page).toHaveURL(/\/achizitii\/receptii$/);
});

test('Comanda nouă: altă pagină întreabă, „Renunț” pleacă, iar „Anulează” nu întreabă', async ({ page }) => {
  await page.goto('/achizitii/comenzi/nou');
  await page.getByLabel('Notă internă').fill('Începută');
  await page.locator('.crumb').getByRole('link', { name: 'Comenzi' }).click();
  await expect(dialog(page)).toBeVisible();
  await dialog(page).getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(page).toHaveURL(/\/achizitii\/comenzi$/);

  await page.goto('/achizitii/comenzi/nou');
  await page.getByLabel('Notă internă').fill('Începută din nou');
  await page.getByRole('button', { name: 'Anulează' }).click();
  await expect(page).toHaveURL(/\/achizitii\/comenzi$/);
  await expect(dialog(page)).toBeHidden();
});

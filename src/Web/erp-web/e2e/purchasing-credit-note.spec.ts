import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, invoiceFromReceipt, purchasingData, validatedReceipt } from './purchasing-fixture';

test('nota de credit din factura de furnizor: motivul pe liniile din NIR, „se refacturează” numai pe linia întreagă, apoi NIR-ul se facturează din nou', async ({
  page,
}) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  // Firma 1, fixată înaintea aplicației la fiecare navigare (altfel răspunsul /api/core/me al primei pagini o poate schimba).
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const receiptId = (await validatedReceipt(page, data, 10, 12.5)).id;
  const invoiceId = await invoiceFromReceipt(page, receiptId, 10);

  await page.goto(`/achizitii/facturi/${invoiceId}`);
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Factură');
  // Din tastatură: după Enter pe buton, focusul e în formularul deschis, pe primul câmp.
  await page.getByRole('button', { name: 'Notă de credit', exact: true }).press('Enter');
  await expect(page.getByLabel('Numărul notei furnizorului')).toBeFocused();

  // Fără numărul furnizorului, cantitate și motiv (linia vine din NIR), nota nu se poate crea.
  const create = page.getByRole('button', { name: 'Creează nota de credit' });
  await expect(create).toBeDisabled();
  await page.getByLabel('Numărul notei furnizorului').fill(`NC ${Date.now().toString(36).toUpperCase()}`);
  await page.getByLabel(`Cantitatea de creditat pentru ${data.itemCode}`).fill('4');
  await expect(create).toBeDisabled();

  // „Facturat în plus” pe o factură egală cu recepția: serverul refuză și trimite la nota din retur și la cea manuală.
  await page.getByLabel('Motivul (pentru liniile din NIR)').selectOption({ label: 'Facturat în plus' });
  await create.click();
  await expect(page.getByText(/ca „facturat în plus” se pot credita cel mult 0/)).toBeVisible();
  await expect(page.getByText(/\(FS-RT\).*\(FS-MAN\)/)).toBeVisible();

  // „Se refacturează”: cantitatea devine toată linia și nu mai poate fi modificată.
  await page.getByLabel('Motivul (pentru liniile din NIR)').selectOption({ label: 'Se refacturează' });
  await expect(page.getByLabel(`Cantitatea de creditat pentru ${data.itemCode}`)).toHaveCount(0);
  const whole = page.getByRole('checkbox', { name: `Creditează toată linia ${data.itemCode}` });
  await expect(whole).toBeChecked();
  await create.click();

  await expect(page).toHaveURL(new RegExp(`/achizitii/facturi/(?!${invoiceId}$)\\d+$`));
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Nota de credit a fost creată ca ciornă.' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Notă de credit');
  await expect(page.getByText('motiv: Se refacturează')).toBeVisible();
  await expect(page.getByRole('row', { name: new RegExp(data.itemCode) })).toContainText('-10');

  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByText('Validată', { exact: true })).toBeVisible();
  // Asistentul nu apare pe nota de credit însăși: nici panoul rămas deschis, nici butonul care îl deschide.
  await expect(page.getByRole('button', { name: 'Creează nota de credit' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Notă de credit', exact: true })).toHaveCount(0);

  // NIR-ul a redevenit facturabil: o factură nouă pe toată cantitatea lui se generează și se validează.
  const again = await invoiceFromReceipt(page, receiptId, 10);
  expect(again).toBeGreaterThan(invoiceId);
});

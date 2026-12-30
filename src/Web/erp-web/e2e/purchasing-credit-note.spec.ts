import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { assetInvoice, company, invoiceBeforeReceipt, invoiceFromReceipt, purchasingData, validatedReceipt } from './purchasing-fixture';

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
  await page.getByRole('combobox', { name: /^Motivul/ }).selectOption({ label: 'Facturat în plus' });
  await create.click();
  await expect(page.getByText(/ca „facturat în plus” se pot credita cel mult 0/)).toBeVisible();
  await expect(page.getByText(/\(FS-RT\).*\(FS-MAN\)/)).toBeVisible();

  // „Se refacturează”: cantitatea devine toată linia și nu mai poate fi modificată.
  await page.getByRole('combobox', { name: /^Motivul/ }).selectOption({ label: 'Se refacturează' });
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

test('factura sosită înaintea mărfii: nota „se refacturează” ia linia întreagă, iar NIR-ul făcut din ea se facturează din nou', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const { invoiceId, receiptId, receiptNumber } = await invoiceBeforeReceipt(page, data, 10, 12.5);

  await page.goto(`/achizitii/facturi/${invoiceId}`);
  await page.getByRole('button', { name: 'Notă de credit', exact: true }).click();
  await page.getByLabel('Numărul notei furnizorului').fill(`NC ${Date.now().toString(36).toUpperCase()}`);
  // Fără motiv, linia se creditează pe cantitate, ca înainte; „se refacturează” o ia întreagă.
  await page.getByLabel(`Cantitatea de creditat pentru ${data.itemCode}`).fill('4');
  const create = page.getByRole('button', { name: 'Creează nota de credit' });
  await expect(create).toBeEnabled();
  await page.getByRole('combobox', { name: /^Motivul/ }).selectOption({ label: 'Se refacturează' });
  await expect(page.getByRole('checkbox', { name: `Creditează toată linia ${data.itemCode}` })).toBeChecked();
  await create.click();

  await expect(page).toHaveURL(new RegExp(`/achizitii/facturi/(?!${invoiceId}$)\\d+$`));
  await expect(page.getByText('motiv: Se refacturează')).toBeVisible();
  await expect(page.getByRole('row', { name: new RegExp(data.itemCode) })).toContainText('-10');
  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();

  // NIR-ul, fără să fie stornat, a redevenit facturabil: factura nouă pe toată cantitatea lui se generează, se validează și îl arată ca sursă.
  const again = await invoiceFromReceipt(page, receiptId, 10);
  await page.goto(`/achizitii/facturi/${again}`);
  const line = page.getByRole('row', { name: new RegExp(data.itemCode) });
  await expect(line).toContainText('125,00');
  await expect(line).toContainText(receiptNumber);
});

test('reducerea de preț pe factura de furnizor: valoarea fără TVA pe linia de marfă, apoi corecția costului pe nota validată', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const receiptId = (await validatedReceipt(page, data, 10, 12.5)).id;
  const invoiceId = await invoiceFromReceipt(page, receiptId, 10);

  await page.goto(`/achizitii/facturi/${invoiceId}`);
  await page.getByRole('button', { name: 'Notă de credit', exact: true }).click();
  await page.getByLabel('Numărul notei furnizorului').fill(`RP ${Date.now().toString(36).toUpperCase()}`);
  await page.getByRole('combobox', { name: /^Motivul/ }).selectOption({ label: 'Reducere de preț' });
  const rebate = page.getByLabel(`Reducerea de preț pentru ${data.itemCode}`);
  const create = page.getByRole('button', { name: 'Creează nota de credit' });
  await expect(create).toBeDisabled();

  // Peste valoarea liniei (10 × 12,50): serverul spune cât a rămas.
  await rebate.fill('125,001');
  await create.click();
  await expect(page.getByText(/cu cel mult două zecimale/)).toBeVisible();
  await rebate.fill('125,01');
  await create.click();
  await expect(page.getByText(/trece de valoarea rămasă, 125,00 fără TVA/)).toBeVisible();
  await rebate.fill('25');
  await create.click();

  await expect(page).toHaveURL(new RegExp(`/achizitii/facturi/(?!${invoiceId}$)\\d+$`));
  await expect(page.getByText('motiv: Reducere de preț')).toBeVisible();
  await expect(page.getByRole('row', { name: new RegExp(data.itemCode) })).toContainText('-25,00');
  await page.getByRole('button', { name: 'Validează factura' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  await expect(page.getByText('corecția costului mărfii: -25,00 lei')).toBeVisible();

  // Nota trimite la factura redusă, iar factura la nota ei.
  await page.getByRole('region', { name: 'Facturi reduse' }).getByRole('link').click();
  await expect(page).toHaveURL(new RegExp(`/achizitii/facturi/${invoiceId}$`));
  const rebates = page.getByRole('region', { name: 'Reduceri de preț' });
  await expect(rebates.getByRole('row', { name: /Notă de credit/ })).toContainText('-25,00');
});

test('nota de credit pe linia de mijloc fix: o bucată, apoi o reducere de preț, iar coada „Imobilizări de preluat” arată ce a rămas', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const asset = await assetInvoice(page, data, 3, 1000);
  const credit = async (label: string, value: string, reason?: string) => {
    await page.goto(`/achizitii/facturi/${asset.id}`);
    await page.getByRole('button', { name: 'Notă de credit', exact: true }).click();
    await page.getByLabel('Numărul notei furnizorului').fill(`NI ${Date.now().toString(36).toUpperCase()}`);
    if (reason !== undefined) {
      await page.getByRole('combobox', { name: /^Motivul/ }).selectOption({ label: reason });
    }
    await page.getByLabel(`${label} pentru ${asset.itemCode}`).fill(value);
    await page.getByRole('button', { name: 'Creează nota de credit' }).click();
    await expect(page).toHaveURL(new RegExp(`/achizitii/facturi/(?!${asset.id}$)\\d+$`));
    await page.getByRole('button', { name: 'Validează factura' }).click();
    await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Factura a fost validată.' })).toBeVisible();
  };

  // Pe bucăți, fără motiv: linia nu vine din NIR.
  await credit('Cantitatea de creditat', '1');
  await expect(page.getByRole('row', { name: new RegExp(asset.itemCode) })).toContainText('-1.000,00');
  await credit('Reducerea de preț', '100', 'Reducere de preț');
  await expect(page.getByRole('row', { name: new RegExp(asset.itemCode) })).toContainText('-100,00');

  // Din 3 bucăți de 1.000 rămân 2, la 1.900: 950 bucata.
  await page.goto('/mijloace-fixe/de-preluat');
  const pending = page.getByRole('row', { name: new RegExp(asset.itemCode) });
  await expect(pending.getByRole('cell').filter({ hasText: /^2$/ })).toBeVisible();
  await expect(pending).toContainText('950,00');
});

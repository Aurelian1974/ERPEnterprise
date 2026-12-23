import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { apiHeaders, company, costInvoice, draftReceipt, purchasingData, validatedReceipt } from './purchasing-fixture';

/** Alege factura de cost ca utilizatorul: deschide lista, scrie documentul furnizorului (fără spații, cu litere mici), Enter. */
async function chooseInvoice(page: Page, supplierDocNo: string) {
  await page.waitForLoadState('networkidle');
  await page.locator('#f-invoiceId').locator('xpath=ancestor::span[contains(@class,"e-ddl")]').click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(supplierDocNo.replace(' ', '').toLowerCase(), { delay: 30 });
  await expect(popup.locator('li[role="option"]')).toHaveCount(1);
  await expect(popup.locator('li.e-item-focus')).toHaveCount(1);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
}

const toast = (page: Page, text: string) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });

test('costul de transport se repartizează pe NIR-ul căutat pe server, iar pe ciornă se aplică liniile de cost alese', async ({ page }, info) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const data = await purchasingData(page);
  const receipt = await validatedReceipt(page, data, 10, 12.5);
  const reversed = await validatedReceipt(page, data, 5, 10);
  const headers = await apiHeaders(page);
  const storno = await page.request.post(`/api/purchasing/receipts/${reversed.id}/reverse`, {
    headers,
    data: { lineIds: null, reversalDate: null, reason: 'Gestiune greșită' },
  });
  expect(storno.ok(), await storno.text()).toBeTruthy();
  const number = ((await (await page.request.get(`/api/purchasing/receipts/${receipt.id}`, { headers })).json()) as { header: { number: string } }).header
    .number;
  const transport = await costInvoice(page, data, 100);

  await page.goto('/achizitii/repartizari');
  await expect(page.getByRole('table', { name: 'NIR-urile' })).toBeVisible();

  // Fără alegeri, formularul arată ce lipsește pe fiecare câmp și nu trimite nimic.
  await page.getByRole('button', { name: 'Repartizează' }).click();
  await expect(page.getByText('Alege factura de cost.')).toBeVisible();
  await expect(page.getByText('Alege cel puțin un NIR.')).toBeVisible();

  await chooseInvoice(page, transport.supplierDocNo);
  await expect(page.locator('#f-invoiceId')).toHaveValue(/Furnizor E2E/);
  await expect(page.getByText('Alege factura de cost.')).toHaveCount(0);
  await page
    .getByRole('table', { name: 'Liniile de cost' })
    .getByLabel(/Transport E2E/)
    .check();
  // Alegerea făcută prin căutare rămâne la vedere și după bifarea liniei.
  await expect(page.locator('#f-invoiceId')).toHaveValue(/Furnizor E2E/);

  // Numai NIR-ul validat și nestornat al furnizorului; nici stornatul, nici stornarea lui.
  const receipts = page.getByRole('table', { name: 'NIR-urile' });
  const supplier = (await page.locator('#f-invoiceId').inputValue()).split(' · ')[1] ?? '';
  await page.getByRole('searchbox', { name: 'NIR-urile' }).fill(supplier);
  await expect(receipts.getByRole('row')).toHaveCount(1);
  await receipts.getByLabel(number).check();
  await page.getByRole('searchbox', { name: 'NIR-urile' }).fill('niciun document cu textul acesta');
  await expect(page.getByText('Niciun NIR validat nu corespunde căutării.')).toBeVisible();
  await expect(receipts.getByLabel(number)).toBeChecked();
  await page.getByRole('searchbox', { name: 'NIR-urile' }).fill('');
  await page.screenshot({ path: info.outputPath('a6-03.png'), fullPage: true });

  await page.getByRole('button', { name: 'Repartizează' }).click();
  await expect(toast(page, 'Costul a fost repartizat.')).toBeVisible();
  await expect(page.getByRole('heading', { level: 2, name: /Repartizat 100,00 lei/ })).toBeVisible();
  await expect(page.getByRole('table', { name: 'Liniile de cost' })).toHaveCount(0);
  await page.screenshot({ path: info.outputPath('a6-03-rezultat.png'), fullPage: true });

  // Linia abia repartizată apare marcată cu documentul care a consumat-o (repartizarea CA, după dată) și nu se mai poate bifa.
  await chooseInvoice(page, transport.supplierDocNo);
  const consumed = page.getByRole('table', { name: 'Liniile de cost' });
  await expect(consumed.getByText(/^repartizată pe CA din \d{2}\.\d{2}\.\d{4}$/)).toBeVisible();
  await expect(consumed.getByLabel(/Transport E2E/)).toBeDisabled();
  await expect(consumed.getByLabel(/Transport E2E/)).not.toBeChecked();
  await page.screenshot({ path: info.outputPath('a6-03-linie-repartizata.png'), fullPage: true });

  // a6-02: pe ciorna NIR-ului, DVI-ul sau o linie de cost e obligatorie; linia aleasă își primește componenta.
  const second = await costInvoice(page, data, 50);
  const draft = await draftReceipt(page, data, 2, 10);
  await page.goto(`/achizitii/receptii/${draft}`);
  await page.getByRole('button', { name: 'Aplică costurile de import' }).click();
  await expect(page.getByText('Alege DVI-ul sau cel puțin o linie de cost.')).toBeVisible();
  // Aceeași linie, repartizată deja în CA, e marcată și pe ciorna NIR-ului; linia liberă a altei facturi se bifează.
  await chooseInvoice(page, transport.supplierDocNo);
  await expect(page.getByRole('table', { name: 'Liniile de cost' }).getByText(/^repartizată pe CA din /)).toBeVisible();
  await expect(page.getByRole('table', { name: 'Liniile de cost' }).getByLabel(/Transport E2E/)).toBeDisabled();
  await page.screenshot({ path: info.outputPath('a6-02-linie-repartizata.png'), fullPage: true });
  await chooseInvoice(page, second.supplierDocNo);
  await expect(page.getByRole('table', { name: 'Liniile de cost' }).getByText(/repartizată pe/)).toHaveCount(0);
  await page
    .getByRole('table', { name: 'Liniile de cost' })
    .getByLabel(/Transport E2E/)
    .check();
  await expect(page.getByText('Alege DVI-ul sau cel puțin o linie de cost.')).toHaveCount(0);
  await page.getByLabel('Componenta liniei 1').selectOption('Transport extern');
  await page.screenshot({ path: info.outputPath('a6-02.png'), fullPage: true });
  await page.getByRole('button', { name: 'Aplică costurile de import' }).click();
  await expect(toast(page, 'Costurile de import au fost aplicate.')).toBeVisible();
});

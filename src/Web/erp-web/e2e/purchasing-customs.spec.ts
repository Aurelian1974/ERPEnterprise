import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, draftCustomsDeclaration } from './purchasing-fixture';

test('declarația vamală cu o cotă de TVA care nu e în vigoare: refuzul, avertizarea despre TVA-ul rămas de la cota veche, apoi validarea (R211)', async ({
  page,
}) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  // Firma 1, fixată înaintea aplicației la fiecare navigare (altfel răspunsul /api/core/me al primei pagini o poate schimba).
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  const id = await draftCustomsDeclaration(page);
  await page.goto(`/achizitii/dvi/${id}`);

  const form = page.getByRole('region', { name: 'Modifică DVI-ul' });
  const rate = form.getByLabel('Cotă TVA % 1', { exact: true });
  const vat = form.getByLabel('TVA 1', { exact: true });
  const edit = page.getByRole('button', { name: 'Modifică DVI-ul' });
  const save = form.getByRole('button', { name: 'Salvează' });
  const validate = page.getByRole('button', { name: 'Validează DVI-ul' });

  // Țările vin din datele facturii sau se completează aici; TVA-ul golit se recalculează: 20% din 1.000.
  await edit.click();
  await form.getByLabel('Țara de expediere').fill('CN');
  await form.getByLabel('Origine 1', { exact: true }).fill('CN');
  await rate.fill('20');
  await vat.fill('');
  await save.click();
  await expect(form).toHaveCount(0);

  // Cota nu e în vigoare: validarea e refuzată pe ecran, cu linia, cota și ce e de făcut; declarația rămâne ciornă.
  await validate.click();
  const refusal = page.getByText(/Linia 1: 20% nu e o cotă de TVA în vigoare la .*200,00 lei.*goliți TVA-ul liniei/);
  await expect(refusal).toBeVisible();
  await expect(validate).toBeEnabled();

  // Corectată numai cota: TVA-ul rămas de la 20% e semnalat, iar formularul rămâne deschis; golit, se recalculează. Refuzul stă la vedere până la salvare.
  await edit.click();
  await expect(form).toBeVisible();
  await expect(refusal).toBeVisible();
  await rate.fill('21');
  await save.click();
  await expect(refusal).toHaveCount(0);
  await expect(form.getByText(/TVA-ul din DVI 200,00 nu este 21% din baza TVA 1\.000,00/)).toBeVisible();
  await vat.fill('');
  await save.click();
  await expect(form).toHaveCount(0);
  await expect(page.getByRole('row', { name: /39191080|3919 10 80/ })).toContainText('210,00');

  await validate.click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'DVI-ul a fost validat.' })).toBeVisible();
  await expect(validate).toHaveCount(0);
});

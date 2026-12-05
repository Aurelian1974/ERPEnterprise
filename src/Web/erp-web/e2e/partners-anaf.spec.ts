import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { anafSimulator, newFiscalCode, signInFirstTime } from './helpers';

// „Preia de la ANAF” pe fișa partenerului, prin Erp.Host până la serviciul de verificare a contribuabililor. Doar cu simulatorul ANAF din
// mediul e2e (build/test-e2e.ps1, WireMock): pe baza de dezvoltare cererea ar pleca la ANAF-ul real.
test.skip(!anafSimulator, 'Doar în mediul e2e din Docker, cu simulatorul ANAF (build/test-e2e.ps1).');

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '1');` });
});

test('Partener nou: „Preia de la ANAF” completează denumirea și starea e-Factura din serviciul ANAF', async ({ page }) => {
  const cui = newFiscalCode();
  await page.goto('/nomenclatoare/parteneri');
  await page.getByRole('button', { name: '+ Partener nou' }).click();
  await page.getByLabel('CUI *').fill(cui);
  await page.getByRole('button', { name: 'Preia de la ANAF' }).click();

  await expect(page.getByLabel('Denumire *')).toHaveValue(`SIMULAT ANAF ${cui} SRL`);
  await expect(page.getByText('e-Factura: înregistrat')).toBeVisible();
});

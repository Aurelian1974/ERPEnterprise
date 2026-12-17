import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, ensureSalesSettings, newCustomer, toast } from './sales-fixture';

// O singura limita de credit, cea din conditiile clientului (R98): fisa partenerului o arata, iar limitele vechi se trec de mana in Vanzari.
test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

test('Fișa partenerului arată limita din Vânzări, doar de citit, și trimite la fila unde se modifică', async ({ page }, testInfo) => {
  const customer = await newCustomer(page);
  await page.goto('/nomenclatoare/parteneri');
  await page.getByRole('textbox', { name: 'Caută după denumire, cod sau CUI…' }).fill(customer.code);
  await page
    .getByRole('cell', { name: new RegExp(customer.code) })
    .first()
    .click();
  await page.getByRole('tab', { name: 'Blocare și credit' }).click();
  const credit = page.getByRole('region', { name: 'Limita de credit' });
  await expect(credit).toContainText('fără limită');
  await expect(credit.getByRole('textbox')).toHaveCount(0);

  await credit.getByRole('button', { name: 'Modifică în fila Vânzări' }).click();
  await expect(page.getByRole('tab', { name: 'Vânzări', exact: true })).toHaveAttribute('aria-selected', 'true');
  await page.getByLabel('Limită de credit (lei)').fill('7500');
  await page.getByRole('tabpanel', { name: 'Vânzări' }).getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.').first()).toBeVisible();

  await page.getByRole('tab', { name: 'Blocare și credit' }).click();
  await expect(credit).toContainText('7.500,00');
  await page.screenshot({ path: testInfo.outputPath('blocare-si-credit.png'), fullPage: true });
});

test('Vânzări › Clienți: limita veche de pe fișa partenerului iese din listă după ce e completată în condițiile clientului', async ({ page }, testInfo) => {
  await ensureSalesSettings(page);
  // Clientul cu limita veche vine din datele demonstrative (build/dev-sample-data.sql).
  const name = 'Cafe Unirii Limită Veche SRL';
  await page.goto('/vanzari/clienti');
  const former = page.locator('details.former-limits');
  await former.locator('summary').click();
  const row = former.getByRole('row', { name: new RegExp(name) });
  await expect(row).toContainText('10.000,00');
  await expect(row).toContainText('Blocare');
  await page.screenshot({ path: testInfo.outputPath('limite-vechi.png'), fullPage: true });

  await row.getByRole('button', { name }).click();
  await expect(page.getByRole('heading', { name })).toBeVisible();
  // Nimic nu s-a copiat singur: campul e gol.
  const limit = page.getByLabel('Limită de credit (lei)');
  await expect(limit).toHaveValue('');
  // Clientul nu avea conditii in firma: prima salvare cere si grupa comerciala.
  await page.getByLabel('Grupă comercială *').selectOption({ label: 'HORECA · Hoteluri, restaurante, cafenele' });
  await limit.fill('10000');
  await page.getByRole('button', { name: 'Salvează' }).first().click();
  await expect(toast(page, 'Modificările au fost salvate.').first()).toBeVisible();
  await expect(former).toHaveCount(0);
});

import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';

// Mijloace fixe M6 (pasul M6.7): un bun al tertilor inregistrat din ecranul m6-05 (proprietarul creat prin API), vazut in lista cu contul 8031 si
// totalul, apoi restituit din ecran; ecranele obiectelor de inventar m6-01…m6-05 fotografiate pentru verificarea vizuala (test-results/fa-m6/*.png).
// Fluxurile cu documente (darea din bon, transferul, predarea la plecare) sunt acoperite de testele de integrare SQL (M6-A1…A7). Firma 1 a bazei E2E.
const company = 1;
const shots = 'test-results/fa-m6';

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  mkdirSync(shots, { recursive: true });
});

async function apiHeaders(page: Page): Promise<Record<string, string>> {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

/** Seria implicita a obiectelor de inventar (baza E2E nu o are), creata daca lipseste. */
async function objectSeries(page: Page, headers: Record<string, string>) {
  const nomenclatures = (await (await page.request.get('/api/fixed-assets/nomenclatures', { headers })).json()) as {
    inventoryNumberSeries: { kind: number; isDefault: boolean; isActive: boolean }[];
  };
  if (nomenclatures.inventoryNumberSeries.some((x) => x.kind === 2 && x.isDefault && x.isActive)) return;
  const created = await page.request.post('/api/fixed-assets/inventory-number-series', {
    headers,
    data: { id: 0, kind: 2, prefix: 'OB', nextNumber: 1, padding: 6, isDefault: true, isActive: true, rowVersion: null },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
}

async function owner(page: Page, headers: Record<string, string>): Promise<{ id: number; code: string; name: string }> {
  const suffix = Date.now().toString(36).toUpperCase();
  const name = `Leasing Utilaje E2E ${suffix} SRL`;
  const created = await page.request.post('/api/core/partners', {
    headers,
    data: {
      id: null,
      code: `BT${suffix}`,
      name,
      partnerType: 1,
      fiscalCode: newFiscalCode(),
      isCustomer: false,
      isSupplier: true,
      partnerGroupId: null,
      vatPayer: true,
      vatOnCollection: false,
      anafInactive: false,
      tradeRegisterNo: null,
      address: 'Str. Lungă 7',
      city: 'Brașov',
      countyCode: 'BV',
      countryCode: 'RO',
      postalCode: null,
      phone: null,
      email: null,
      intraGroupCompanyId: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  return { id: ((await created.json()) as { id: number }).id, code: `BT${suffix}`, name };
}

test('bunul unui terț se înregistrează pe 8031 și se restituie; ecranele M6 pentru verificarea vizuală', async ({ page }) => {
  const headers = await apiHeaders(page);
  await objectSeries(page, headers);
  const partner = await owner(page, headers);
  const lookups = (await (await page.request.get('/api/fixed-assets/document-lookups', { headers })).json()) as { locations: { id: number; name: string }[] };
  const location = lookups.locations[0];
  expect(location, 'firma E2E are cel puțin o locație').toBeDefined();
  const assetName = `Presă hidraulică E2E ${Date.now().toString(36)}`;

  // m6-05: înregistrarea din ecran (chirie, 8031).
  await page.goto('/mijloace-fixe/bunuri-terti');
  await expect(page.getByRole('heading', { name: 'Bunuri ale terților', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Bun al terților' }).click();
  const form = page.locator('section.card').first();
  await form.getByLabel('Denumire').fill(assetName);
  // Primele rezultate refac lista, iar căutarea primește focusul după deschidere: fără așteptare se pierd primele litere.
  await page.waitForLoadState('networkidle');
  await form.locator('.partner-picker .e-ddl').first().click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(partner.code, { delay: 30 });
  await expect(popup.locator('li.e-item-focus')).toContainText(partner.name);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
  await form.getByLabel('Contract', { exact: true }).fill('CT-E2E/2026');
  await form.getByLabel('Valoare declarată').fill('48000,00');
  await form.getByLabel('Loc').selectOption(String(location?.id));
  await page.screenshot({ path: `${shots}/m6-05-bun-nou.png`, fullPage: true });
  await form.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Bunul terților a fost salvat.' })).toBeVisible();
  const row = page.getByRole('row').filter({ hasText: assetName });
  await expect(row).toContainText('8031');
  await expect(row).toContainText('48.000,00');
  await page.screenshot({ path: `${shots}/m6-05-bunuri-terti.png`, fullPage: true });

  // Restituirea: bunul iese din lista celor active și apare cu data la „Restituit”.
  await row.getByRole('button', { name: 'Restituire' }).click();
  await page.locator('section.card').filter({ hasText: 'Data restituirii' }).getByRole('button', { name: 'Restituire' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'restituit' })).toBeVisible();
  await expect(page.getByRole('row').filter({ hasText: assetName })).toHaveCount(0);
  await page.getByLabel('Stare').selectOption('2');
  await expect(page.getByRole('row').filter({ hasText: assetName })).toContainText('Restituit');

  // m6-01…m6-04 și „Bunurile mele”, pentru verificarea vizuală.
  for (const [path, shot] of [
    ['/mijloace-fixe/obiecte-folosinta', 'm6-01-obiecte-folosinta'],
    ['/mijloace-fixe/dare-folosinta', 'm6-02-dare-folosinta'],
    ['/mijloace-fixe/miscari-folosinta', 'm6-miscari-folosinta'],
    ['/mijloace-fixe/fisa-folosinta', 'm6-03-fisa-persoana'],
    ['/mijloace-fixe/predari-plecare', 'm6-04-predari-plecare'],
    ['/mijloace-fixe/bunurile-mele', 'm6-bunurile-mele'],
  ] as const) {
    await page.goto(path);
    await expect(page.locator('h1').first()).toBeVisible();
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }
});

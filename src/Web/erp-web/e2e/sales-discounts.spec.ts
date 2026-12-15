import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';

// Vanzari V2.2: regulile de discount, rabaturile pe rulaj cu decontul lor si setarile de pret (v2-03, v2-04, v2-07, v2-09, v6-06), firma EXD (1).
const company = 1;

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

const toast = (page: Page, text: string | RegExp) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });
const unique = (prefix: string) => `${prefix}${Date.now().toString(36).slice(-6).toUpperCase()}`;

async function apiHeaders(page: Page) {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

test('Discounturi: o regulă procentuală se creează, se activează, apare în listă și se suspendă', async ({ page }) => {
  const code = unique('D');
  await page.goto('/vanzari/discounturi');
  await expect(page.getByRole('heading', { name: 'Discounturi și promoții' })).toBeVisible();
  await page.getByRole('button', { name: 'Regulă nouă' }).click();
  const form = page.locator('form.node-form');
  await expect(form.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await form.getByLabel('Cod *').fill(code);
  await form.getByLabel('Denumire *').fill(`Discount e2e ${code}`);
  await form.getByLabel('Procent (%) *').fill('5');
  await form.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await expect(form.locator('.form-title .pill')).toHaveText('Ciornă');

  await form.getByRole('button', { name: 'Activează' }).click();
  await expect(toast(page, 'Regula a fost activată.')).toBeVisible();
  await expect(form.locator('.form-title .pill')).toHaveText('Activă');

  // Lista: regula activa cu rezumatul ei (felul, nivelul, valoarea).
  await page.getByLabel('Caută după cod sau denumire').fill(code);
  const row = page.locator('table.pick-list tbody tr').filter({ hasText: code });
  await expect(row).toHaveCount(1);
  await expect(row).toContainText('Automat · linie · 5 %');

  await form.getByRole('button', { name: 'Suspendă' }).click();
  await expect(toast(page, 'Regula a fost suspendată.')).toBeVisible();
  await expect(form.locator('.form-title .pill')).toHaveText('Suspendată');
});

test('Rabaturi: acordul se activează, decontul perioadei încheiate se calculează o singură dată și se aprobă', async ({ page }) => {
  const headers = await apiHeaders(page);
  const code = unique('R');
  const customer = `${code} Client Rabat SRL`;
  const created = await page.request.post('/api/core/partners', {
    headers,
    data: {
      id: null,
      code: null,
      name: customer,
      partnerType: 1,
      fiscalCode: newFiscalCode(),
      isCustomer: true,
      isSupplier: false,
      partnerGroupId: null,
      vatPayer: true,
      vatOnCollection: false,
      anafInactive: false,
      tradeRegisterNo: null,
      address: 'Str. Memorandumului 1',
      city: 'Cluj-Napoca',
      countyCode: 'CJ',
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
  const { id: partnerId } = (await created.json()) as { id: number };
  const year = new Date().getFullYear();
  const saved = await page.request.post('/api/sales/rebate-agreements', {
    headers,
    data: {
      id: null,
      code,
      name: `Rabat e2e ${code}`,
      partnerId,
      periodKind: 1,
      basis: 1,
      isRetroactive: true,
      validFrom: `${year - 1}-01-01`,
      validTo: `${year + 1}-12-31`,
      notes: null,
      targets: [],
      tiers: [
        { threshold: '1000', value: '2' },
        { threshold: '5000', value: '3' },
      ],
      rowVersion: null,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();

  await page.goto('/vanzari/rabaturi');
  await expect(page.getByRole('heading', { name: 'Rabaturi pe rulaj' })).toBeVisible();
  await page.getByRole('button', { name: 'Ciorne' }).click();
  await page.locator('table.pick-list tbody tr').filter({ hasText: code }).getByRole('button', { name: code }).click();
  const form = page.locator('form.node-form');
  await expect(form.locator('.form-title')).toContainText(customer);
  await expect(form.locator('.form-title .pill')).toHaveText('Ciornă');
  await form.getByRole('button', { name: 'Activează' }).click();
  await expect(toast(page, 'Acordul a fost activat.')).toBeVisible();
  await expect(form.locator('.form-title .pill')).toHaveText('Activ');

  // Decontul lunii incheiate: se calculeaza o data, apoi butonul dispare.
  const settlements = page.getByRole('region', { name: 'Deconturi' });
  await expect(settlements).toContainText('Nu există încă deconturi pentru acest acord.');
  const calculate = settlements.getByRole('button', { name: /^Calculează decontul/ });
  await calculate.click();
  await expect(toast(page, 'Decontul a fost calculat.')).toBeVisible();
  await expect(calculate).toHaveCount(0);
  const row = settlements.locator('table.simple tbody tr');
  await expect(row).toHaveCount(1);
  await expect(row).toContainText('Calculat');

  await row.getByRole('link').click();
  await expect(page).toHaveURL(/\/vanzari\/rabaturi\/deconturi\/\d+$/);
  await expect(page.getByRole('heading', { name: new RegExp(`Decont de rabat · ${code}`) })).toBeVisible();
  await expect(page.getByText(customer)).toBeVisible();
  await page.getByRole('button', { name: 'Aprobă decontul' }).click();
  await expect(toast(page, 'Decontul a fost aprobat.')).toBeVisible();
  await expect(page.locator('h1 .pill')).toHaveText('Aprobat');
  // Fara rulaj nu exista suma de acordat: nota de reducere nu se poate emite.
  await expect(page.getByRole('button', { name: 'Emite nota de reducere' })).toHaveCount(0);
});

test('Configurare › Prețuri și discounturi: setările se salvează, iar nivelurile de aprobare se văd', async ({ page }) => {
  await page.goto('/admin/config/vanzari-preturi');
  await expect(page.getByRole('heading', { name: 'Prețuri și discounturi', exact: true })).toBeVisible();
  const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Prețuri și discounturi', exact: true }) });
  const max = card.locator('label.setting-row', { hasText: 'Discountul total maxim (%)' }).locator('input');
  const before = await max.inputValue();
  const save = card.getByRole('button', { name: 'Salvează' });
  await expect(save).toBeDisabled();

  await max.fill('101');
  await expect(card.getByText('Introduceți un procent valid.')).toBeVisible();
  await expect(save).toBeDisabled();
  await max.fill(before === '35' ? '36' : '35');
  await save.click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await page.reload();
  await expect(max).toHaveValue(before === '35' ? '36' : '35');
  await max.fill(before);
  await save.click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();

  await expect(page.getByRole('heading', { name: 'Niveluri de aprobare a excepțiilor de preț' })).toBeVisible();
});

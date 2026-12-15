import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { anafSimulator, signInFirstTime } from './helpers';
import { company, newCustomer, pickPartner, toast } from './sales-fixture';

// Integrari 02.14 I7: drumul facturii prin coada ANAF, pe simulatorul WireMock (build/e2e-sim/anaf): conexiunea OAuth, serviciul e-Factura al firmei,
// validarea facturii, incarcarea si starea prin joburile Worker-ului, raspunsul consumat de Vanzari. Doar in mediul e2e din Docker (build/test-e2e.ps1):
// pe baza de dezvoltare cererile ar pleca la ANAF.
test.skip(!anafSimulator, 'Doar în mediul e2e din Docker, cu simulatorul ANAF (build/test-e2e.ps1).');

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

// Firma revine la lucrul manual, ca celelalte teste de facturare sa inregistreze raspunsul ANAF de mana.
test.afterEach(async ({ page }) => {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
  const companies = await page.request.get('/api/integrations/anaf/companies', { headers });
  expect(companies.ok(), await companies.text()).toBeTruthy();
  const current = ((await companies.json()) as { companyId: number; rowVersion: string | null }[]).find((c) => c.companyId === company);
  const saved = await page.request.put('/api/integrations/anaf/companies/current', {
    headers,
    data: { connectionId: null, eInvoiceSendEnabled: false, eInvoiceInboxEnabled: false, eTransportEnabled: false, rowVersion: current?.rowVersion ?? null },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
});

/** Conexiunea ANAF noua, autorizata prin simulator (authorize -> callback cu codul -> token), aleasa pentru trimiterea e-Factura a firmei. */
async function connectCompany(page: Page): Promise<void> {
  const name = `E2E ANAF ${Date.now().toString(36).toUpperCase()}`;
  await page.goto('/admin/config/integrari-anaf');
  await page.getByRole('button', { name: 'Adaugă conexiune' }).click();
  const form = page.locator('.card', { has: page.getByRole('heading', { name: 'Conexiune ANAF nouă' }) });
  await form.getByLabel('Nume').fill(name);
  await form.getByLabel('Client id').fill('e2e-client');
  await form.getByLabel('Secretul clientului').fill('e2e-secret');
  await form.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Conexiunea ANAF a fost salvată.')).toBeVisible();

  await page
    .getByRole('row', { name: new RegExp(name) })
    .getByRole('button', { name: 'Conectează la ANAF' })
    .click();
  await expect(page).toHaveURL(/\/admin\/config\/integrari-anaf\?anaf=ok/);
  await expect(page.getByText('Aplicația a fost autorizată la ANAF.')).toBeVisible();

  const current = page.locator('.card', { has: page.getByRole('heading', { name: /^Firma curentă:/ }) });
  await current.getByLabel('Conexiune').selectOption({ label: name });
  await current.getByLabel('Trimiterea e-Factura').check();
  await current.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Serviciile ANAF ale firmei au fost salvate.')).toBeVisible();
}

test('e-Factura prin Integrări: factura validată pleacă singură în SPV, iar răspunsul ANAF o face „Validată”', async ({ page }) => {
  // Joburile Worker-ului: incarcarea la fiecare minut, prima stare dupa un minut, apoi la doua minute; raspunsul trece prin outbox.
  test.setTimeout(9 * 60_000);
  await connectCompany(page);

  const customer = await newCustomer(page);
  await page.goto('/vanzari/facturi-avans');
  await page.getByRole('button', { name: 'Avans nou' }).click();
  const form = page.locator('section.card', { has: page.getByRole('heading', { name: 'Avans nou' }) });
  await pickPartner(page, form, customer.code, customer.name);
  await form.getByLabel('Suma cu TVA').fill('242');
  const rate = form.getByLabel('Cota TVA');
  await rate.selectOption((await rate.locator('option').filter({ hasText: /^S21/ }).first().getAttribute('value')) ?? { index: 1 });
  await form.getByRole('button', { name: 'Emite avansul' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(toast(page, 'Factura a fost validată.')).toBeVisible();

  // Validarea a pus cererea in coada (fara „Trimite” manual); starea ajunge „Validată” dupa raspunsul simulatorului.
  const title = page.getByRole('heading', { level: 2, name: /^e-Factura/ });
  const einv = page.locator('section.card', { has: title });
  await expect(einv.getByRole('cell', { name: 'De trimis' }).first()).toBeVisible();
  await expect
    .poll(
      async () => {
        await page.reload();
        await expect(title).toBeVisible();
        return title.textContent();
      },
      { timeout: 8 * 60_000, intervals: [15_000] },
    )
    .toContain('Validată');
  await expect(einv.getByRole('cell', { name: 'Validată', exact: true }).first()).toBeVisible();
  await expect(einv.getByRole('cell', { name: '5001' }).first()).toBeVisible();
  await expect(einv.getByRole('button', { name: 'Trimite' })).toHaveCount(0);
});

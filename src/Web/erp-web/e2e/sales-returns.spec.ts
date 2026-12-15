import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';

// Vanzari V6.2: ecranele retururilor si ale notelor de credit (v6-01…v6-08) pe baza de dezvoltare (build/dev-sample-data.sql), firma EXD (1).
const company = 1;

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

const toast = (page: Page, text: string | RegExp) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });

async function apiHeaders(page: Page) {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

/** O factura fara sursa (FV-MAN) validata, cu o linie de serviciu de 10 × 100,00 la cota standard, pe un client nou; creata prin API. */
async function validatedInvoice(page: Page): Promise<{ id: number; customer: string }> {
  const headers = await apiHeaders(page);
  const code = `E2R${Date.now().toString(36).slice(-6).toUpperCase()}`;
  const customer = `${code} Client Retur SRL`;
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

  const get = async <T>(url: string) => {
    const response = await page.request.get(url, { headers });
    expect(response.ok(), await response.text()).toBeTruthy();
    return (await response.json()) as T;
  };
  const transaction = (await get<{ transactions: { id: number; code: string; isActive: boolean }[] }>('/api/core/transaction-types')).transactions.find(
    (x) => x.code === 'FV-MAN' && x.isActive,
  );
  const lookups = await get<{ vatRates: { id: number; code: string; validTo: string | null }[]; units: { id: number; isActive: boolean }[] }>(
    '/api/core/items/lookups',
  );
  const rate = lookups.vatRates.find((x) => x.code.startsWith('S21') && x.validTo === null);
  const uom = lookups.units.find((x) => x.isActive);
  expect(transaction, 'tranzacția FV-MAN').toBeDefined();
  expect(rate, 'cota S21').toBeDefined();
  expect(uom, 'o unitate de măsură').toBeDefined();

  const today = new Date().toISOString().slice(0, 10);
  const saved = await page.request.post('/api/sales/invoices', {
    headers,
    data: {
      id: null,
      transactionTypeId: transaction?.id,
      docDate: today,
      partnerId,
      currencyCode: 'RON',
      paymentTermDays: 30,
      paymentMethodId: null,
      paymentScheduleTemplateId: null,
      customerOrderRef: null,
      contractRef: null,
      buyerReference: null,
      notes: null,
      warehouseId: null,
      deliveryPointId: null,
      lines: [
        {
          salesOrderLineId: null,
          itemVariantId: null,
          serviceText: 'Servicii de amenajare',
          uomId: uom?.id,
          qty: '10',
          unitPrice: '100',
          discountPct: null,
          vatRateId: rate?.id,
          customerItemCode: null,
          lots: null,
        },
      ],
      removeLineIds: null,
      rowVersion: null,
    },
  });
  expect(saved.ok(), await saved.text()).toBeTruthy();
  const draft = (await saved.json()) as { id: number; rowVersion: string };
  const validated = await page.request.post(`/api/sales/invoices/${draft.id}/validate`, { headers, data: { id: draft.id, rowVersion: draft.rowVersion } });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  return { id: draft.id, customer };
}

test('Diferența de preț: nota de credit se creează din factură, se validează și apare în lista notelor de credit', async ({ page }) => {
  const invoice = await validatedInvoice(page);
  await page.goto(`/vanzari/facturi/${invoice.id}`);
  await page.getByRole('link', { name: 'Diferență de preț' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+\/diferenta-pret$/);

  // Fara motiv si fara nicio diferenta, formularul arata erorile si nu trimite nimic.
  await page.getByRole('button', { name: 'Creează nota de credit' }).click();
  await expect(page.getByText('Scrieți diferența de preț pe cel puțin o linie.')).toBeVisible();
  const reason = page.getByLabel('Motiv *');
  await reason.selectOption((await reason.locator('option').filter({ hasText: 'Preț greșit' }).first().getAttribute('value')) ?? { index: 1 });
  await page.getByLabel('Diferență de preț 1').fill('10');
  await expect(page.getByText(/Valoare creditată \(estimare\): -100,00 RON/)).toBeVisible();
  await page.getByRole('button', { name: 'Creează nota de credit' }).click();
  await expect(toast(page, 'Nota de credit a fost creată în ciornă.')).toBeVisible();
  await expect(page).toHaveURL(new RegExp(`/vanzari/facturi/(?!${invoice.id}$)\\d+$`));

  // Nota: valori negative, felul si factura initiala; ciorna nu are actiuni de stornare.
  const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Nota de credit' }) });
  await expect(card).toContainText('Diferență de preț');
  await expect(card.getByRole('link')).toHaveAttribute('href', `/vanzari/facturi/${invoice.id}`);
  await expect(page.getByRole('button', { name: 'Stornează', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(toast(page, 'Factura a fost validată.')).toBeVisible();

  await page.goto('/vanzari/note-credit');
  await page.getByLabel('Caută după număr sau client').fill(invoice.customer);
  const row = page.locator('table.simple tbody tr').filter({ hasText: invoice.customer });
  await expect(row).toHaveCount(1);
  await expect(row).toContainText('Diferență de preț');
  await expect(row).toContainText('-121,00');
});

test('Stornează și refacturează: factura devine stornată, nota e validată, iar factura nouă în ciornă trimite la cea înlocuită', async ({ page }) => {
  const invoice = await validatedInvoice(page);
  await page.goto(`/vanzari/facturi/${invoice.id}`);
  await page.getByRole('button', { name: 'Stornează și refacturează' }).click();
  const form = page.locator('.reason-form');
  const reason = form.getByRole('combobox');
  await reason.selectOption((await reason.locator('option').filter({ hasText: 'Eroare de facturare' }).first().getAttribute('value')) ?? { index: 1 });
  await form.getByRole('button', { name: 'Stornează și refacturează' }).click();
  await expect(toast(page, /Factura a fost stornată cu .+; factura nouă e în ciornă\./)).toBeVisible();
  await expect(page).toHaveURL(new RegExp(`/vanzari/facturi/(?!${invoice.id}$)\\d+$`));

  // Factura noua: ciorna cu aceleasi valori si legatura la factura inlocuita.
  await expect(page.locator('.sub2 .pill').first()).toHaveText('Ciornă');
  const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Stornare și reduceri' }) });
  await expect(card).toContainText('Înlocuiește factura');
  await card.getByRole('link').click();
  await expect(page).toHaveURL(new RegExp(`/vanzari/facturi/${invoice.id}$`));
  await expect(page.locator('.sub2 .pill').first()).toHaveText('Stornată');
  await expect(page.getByRole('button', { name: 'Stornează', exact: true })).toHaveCount(0);
});

test('Retururi și configurare: lista se încarcă, returul nou cere avizul, iar setările și o politică de retur se salvează', async ({ page }) => {
  await page.goto('/vanzari/retururi');
  await expect(page.getByRole('heading', { name: 'Retururi de la clienți' })).toBeVisible();
  await page.getByRole('button', { name: 'Retur nou' }).click();
  await expect(page.getByText('Alegeți clientul, apoi avizul de pe care se întoarce marfa.')).toBeVisible();
  await page.goto('/vanzari/retururi/nou');
  await expect(page.getByText('Returul pornește de la un aviz: alegeți avizul din lista retururilor.')).toBeVisible();

  await page.goto('/admin/config/vanzari-retururi');
  const settings = page.locator('section.card', { has: page.getByRole('heading', { name: 'Retururi și note de credit' }) });
  const day = settings.locator('label.setting-row', { hasText: 'Ziua deconturilor de rabat' }).locator('input');
  const next = (await day.inputValue()) === '5' ? '6' : '5';
  await day.fill('40');
  await expect(settings.getByText('O zi între 1 și 28.')).toBeVisible();
  await expect(settings.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await day.fill(next);
  await settings.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await page.reload();
  await expect(page.locator('label.setting-row', { hasText: 'Ziua deconturilor de rabat' }).locator('input')).toHaveValue(next);

  const policies = page.locator('section.card', { has: page.getByRole('heading', { name: 'Politici de retur' }) });
  const code = `P${Date.now().toString(36).slice(-6).toUpperCase()}`;
  await policies.getByRole('button', { name: 'Politică nouă' }).click();
  await policies.getByRole('button', { name: 'Salvează' }).click();
  await expect(policies.getByText('Câmpul este obligatoriu.').first()).toBeVisible();
  await policies.getByLabel('Cod *').fill(code);
  await policies.getByLabel('Denumire *').fill(`Politica ${code}`);
  await policies.getByLabel('Zile de la livrare *').fill('45');
  await policies.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  const row = policies.locator('table.simple tbody tr').filter({ hasText: code });
  await expect(row).toContainText('45');
  await expect(row).toContainText('toate');

  await expect(page.locator('section.card', { has: page.getByRole('heading', { name: 'Aprobarea notelor fără retur' }) })).toContainText('fără limită');
});

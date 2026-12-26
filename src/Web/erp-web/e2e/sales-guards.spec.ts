import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company, ensureSalesSettings, toast } from './sales-fixture';

// UI-18 (R236-5): Vânzările, în browser: dialogul nativ la plecarea din comanda începută și la alegerea altei reguli, „Anulează” fără
// întrebare, ștergerea unei ciorne cu răspuns întârziat. Factura ștearsă e un răspuns pregătit, restul sunt date reale.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await ensureSalesSettings(page);
});

const dialog = (page: Page) => page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });

test('Comanda nouă: altă pagină întreabă, „Rămân” păstrează ce s-a scris, iar „Anulează” pleacă fără întrebare', async ({ page }) => {
  await page.goto('/vanzari/comenzi/nou');
  const reference = page.getByLabel('Referința clientului');
  await reference.fill('PO-77');
  await page.locator('.crumb').getByRole('link', { name: 'Comenzi' }).click();
  await expect(dialog(page)).toBeVisible();
  await dialog(page).getByRole('button', { name: 'Rămân' }).click();
  await expect(dialog(page)).toBeHidden();
  await expect(reference).toHaveValue('PO-77');
  await page.getByRole('button', { name: 'Anulează' }).click();
  await expect(page).toHaveURL(/\/vanzari\/comenzi$/);
  await expect(dialog(page)).toBeHidden();
});

test('Discounturi: altă regulă din listă întreabă; „Renunț” o deschide pe cea aleasă', async ({ page }) => {
  const code = `G${Date.now().toString(36).slice(-6).toUpperCase()}`;
  await page.goto('/vanzari/discounturi');
  await page.getByRole('button', { name: 'Regulă nouă' }).click();
  const form = page.locator('form.node-form');
  await form.getByLabel('Cod *').fill(code);
  await form.getByLabel('Denumire *').fill(`Regula ${code}`);
  await form.getByLabel('Procent (%) *').fill('5');
  await form.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await expect(form.locator('.form-title .pill')).toHaveText('Ciornă');

  // După salvare, fișa e curată: „Regulă nouă” se deschide fără întrebare.
  await page.getByRole('button', { name: 'Regulă nouă' }).click();
  await expect(form.getByLabel('Cod *')).toHaveValue('');
  await form.getByLabel('Denumire *').fill('Începută');
  const row = page.locator('table.pick-list tbody tr').filter({ hasText: code });
  await row.click();
  await expect(dialog(page)).toBeVisible();
  await dialog(page).getByRole('button', { name: 'Rămân' }).click();
  await expect(form.getByLabel('Denumire *')).toHaveValue('Începută');
  await row.click();
  await dialog(page).getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(form.getByLabel('Denumire *')).toHaveValue(`Regula ${code}`);
});

test('Factura în ciornă: ștergerea acceptată cu „Renunț” duce la listă, fără a doua întrebare', async ({ page }) => {
  await page.route(/\/api\/sales\/invoices\/9001$/, (route) =>
    route.fulfill({
      json: {
        header: {
          id: 9001,
          number: null,
          docDate: '2026-12-01',
          partnerId: 7,
          partnerName: 'Client 7',
          status: 1,
          isReversal: false,
          invoiceKind: 1,
          currencyCode: 'RON',
          netAmount: '100.00',
          vatAmount: '21.00',
          totalAmount: '121.00',
          totalAmountRon: '121.00',
          amountDue: '121.00',
          advanceSettledAmount: '0.00',
          creditedAmount: '0.00',
          eInvoiceStatus: 0,
          transactionCode: 'FV-MAN',
          rowVersion: 'A',
        },
        lines: [
          {
            id: 11,
            lineNo: 1,
            qty: '2',
            qtyBase: '2',
            unitPrice: '50.00',
            uomCode: 'BUC',
            sourceKind: 5,
            itemVariantId: 3,
            vatPercent: '21',
            netAmount: '100',
          },
        ],
        vat: [],
        dueDates: [],
      },
    }),
  );
  await page.route(/\/api\/sales\/invoices\/9001\/pricing$/, (route) =>
    route.fulfill({
      json: {
        state: { priceApprovalLevel: null, rowVersion: 'A' },
        exceptions: [{ lineNo: 1, kind: 1, value: '1', limit: '2', requiredLevel: 1 }],
        discounts: [],
        lines: [],
        canViewCost: false,
      },
    }),
  );
  await page.route(/\/api\/sales\/invoices\/9001\/delete$/, async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 400));
    await route.fulfill({ json: {} });
  });
  await page.goto('/vanzari/facturi/9001');
  await page.getByLabel('Observații').fill('Client vechi');
  await page.getByRole('button', { name: 'Șterge ciorna' }).click();
  await dialog(page).getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi$/);
  await expect(dialog(page)).toBeHidden();
  await expect(page.getByRole('heading', { name: 'Facturi', exact: true })).toBeVisible();
});

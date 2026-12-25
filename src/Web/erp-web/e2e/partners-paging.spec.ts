import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { apiHeaders, company } from './purchasing-fixture';

// Regulile listelor paginate pe server (R227), pe lista de parteneri: cu un rând peste mărimea paginii, ultima pagină are un singur partener.
const TOTAL = 51;

test('Parteneri: filtrul ales începe de la prima pagină, iar de pe ultima pagină rămasă goală se revine la cea dinainte', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const headers = await apiHeaders(page);
  const prefix = `Paginare ${Date.now().toString(36).toUpperCase()}`;
  const name = (index: number) => `${prefix} ${String(index).padStart(2, '0')}`;
  for (let index = 1; index <= TOTAL; index++) {
    const created = await page.request.post('/api/core/partners', {
      headers,
      data: {
        id: null,
        code: null,
        name: name(index),
        partnerType: 4,
        fiscalCode: null,
        // Ultimul e singurul furnizor: unui client fișa îi cere „Segment” la salvare, iar partenerii creați prin API nu îl au.
        isCustomer: index < TOTAL,
        isSupplier: index === TOTAL,
        partnerGroupId: null,
        vatPayer: false,
        vatOnCollection: false,
        anafInactive: false,
        tradeRegisterNo: null,
        address: 'Str. Paginii 1',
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
  }

  await page.goto('/nomenclatoare/parteneri');
  await page.getByRole('textbox', { name: 'Caută după denumire, cod sau CUI…' }).fill(prefix);
  await expect(page.getByText('1–50 din 51')).toBeVisible();
  const next = page.getByRole('button', { name: 'Pagina următoare' });
  const last = page.getByRole('button', { name: name(TOTAL) });
  await next.click();
  await expect(page.getByText('51–51 din 51')).toBeVisible();
  await expect(last).toBeVisible();

  // Alt filtru și înapoi: lista se deschide la prima pagină, nu la a doua, rămasă de atunci.
  await page.getByRole('button', { name: 'Furnizori', exact: true }).click();
  await expect(page.getByText('1–1 din 1')).toBeVisible();
  await page.getByRole('button', { name: 'Toți', exact: true }).click();
  await expect(page.getByText('1–50 din 51')).toBeVisible();
  await expect(page.getByRole('button', { name: name(1) })).toBeVisible();

  // Singurul partener de pe ultima pagină se dezactivează din fișa lui: lista revine la pagina dinainte, iar fișa rămâne deschisă.
  await next.click();
  await last.click();
  // Comutatorul Syncfusion nu își expune starea ca o bifă: se citește textul de lângă el.
  const active = page.locator('.switch-row').filter({ has: page.getByRole('switch', { name: 'Activ' }) });
  await expect(active).toHaveText('Da');
  const toggleAndSave = async () => {
    await active.locator('.e-switch-wrapper').click();
    await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  };
  await toggleAndSave();
  await expect(page.getByText('1–50 din 50')).toBeVisible();
  await expect(page.getByRole('button', { name: name(TOTAL - 1) })).toBeVisible();
  await expect(page.getByText('Niciun partener nu corespunde filtrelor.')).toBeHidden();
  await expect(active).toHaveText('Nu');
  // Eticheta din antet vine din fișa recitită: a doua salvare pleacă de la versiunea ei, nu de la cea dinainte.
  await expect(page.getByRole('heading', { level: 2, name: `${name(TOTAL)} Inactiv` })).toBeVisible();

  // Reactivat, partenerul e din nou singur pe ultima pagină, care se redeschide.
  await toggleAndSave();
  await expect(page.getByText('1–50 din 51')).toBeVisible();
  await next.click();
  await expect(page.getByText('51–51 din 51')).toBeVisible();
  await expect(last).toBeVisible();
});

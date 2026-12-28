import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// UI-07 (R249): fișa unui document de stoc, în browser, pe drepturi. Cine poate numai să valideze pleacă de la ciorna salvată, fără nicio
// salvare; gestiunea dezactivată între timp rămâne afișată. Documentul e un răspuns pregătit.

const draft = {
  id: 7,
  documentType: 'NI',
  number: null,
  documentDate: '2026-12-01',
  accountingDate: '2026-12-01',
  toWarehouseId: 999_999,
  toWarehouseCode: 'VECHE',
  reasonId: 999_999,
  reasonCode: 'PLUS',
  reasonName: 'Plus la recepție',
  isReversal: false,
  status: 1,
  approvalStatus: 0,
  lines: [
    { id: 1, lineNo: 1, itemVariantId: 1, variantCode: 'V1', itemName: 'Articolul 1', qty: '1500.000000', unitCost: '12.500000', confirmNewExpiry: false },
  ],
  rowVersion: 'AAAAAAAAB9E=',
};

// Modificarea de preț: aici „Validează” salvează întâi ciorna, dacă utilizatorul are dreptul să o editeze.
const priceChange = {
  id: 7,
  number: null,
  warehouseId: 999_999,
  warehouseCode: 'VECHE',
  documentDate: '2026-12-01',
  status: 1,
  notes: null,
  diffAmount: null,
  diffVatAmount: null,
  lineCount: 1,
  lines: [
    {
      itemVariantId: 1,
      variantCode: 'V1',
      variantName: 'Articolul 1',
      qty: null,
      oldPrice: null,
      newPrice: '1500.000000',
      diffAmount: null,
      diffVatAmount: null,
    },
  ],
  rowVersion: 'AAAAAAAAB9E=',
};

const screens = {
  documents: { link: 'Încărcări și descărcări', title: 'NI', saved: draft },
  'retail-price-changes': { link: 'Modificări de preț', title: 'MP', saved: priceChange },
} as const;

/** Deschide din meniu ciorna, fără unul din drepturi; întoarce scrierile plecate din fișă. */
async function openDraftWithout(page: Page, right: string, path: keyof typeof screens = 'documents'): Promise<{ call: string; body: unknown }[]> {
  const { link, title, saved } = screens[path];
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  const sent: { call: string; body: unknown }[] = [];
  const current = () => (sent.length === 0 ? saved : { ...saved, status: 2, number: `${title}-7` });
  await page.route('**/api/core/me', async (route) => {
    const response = await route.fetch();
    const me = (await response.json()) as { permissions: string[] };
    expect(me.permissions).toContain(right);
    await route.fulfill({ response, json: { ...me, permissions: me.permissions.filter((p) => p !== right) } });
  });
  await page.route(new RegExp(`/api/inventory/${path}(\\?|$)`), (route) => route.fulfill({ json: [current()] }));
  await page.route(new RegExp(`/api/inventory/${path}/7(/|$)`), async (route) => {
    const request = route.request();
    if (request.method() !== 'GET') sent.push({ call: `${request.method()} ${new URL(request.url()).pathname}`, body: request.postDataJSON() });
    await route.fulfill({ json: current() });
  });
  await page.goto('/');
  const menu = page.getByRole('navigation', { name: 'Meniul principal' });
  if (!(await menu.getByRole('link', { name: link }).isVisible())) await menu.getByRole('button', { name: 'Stocuri' }).click();
  await menu.getByRole('link', { name: link }).click();
  await page
    .locator('#main')
    .getByText(new RegExp(`^${title} \\(ciornă\\)`))
    .first()
    .click();
  await expect(page.getByRole('heading', { name: new RegExp(`^${title} `) })).toBeVisible();
  return sent;
}

test('Numai cu dreptul de validare: fișa e de citit, iar „Validează” pleacă singură, cu versiunea salvată', async ({ page }) => {
  const sent = await openDraftWithout(page, 'Inv.LoadUnload.Edit');
  const main = page.locator('#main');

  await expect(main.getByRole('button', { name: '+ Încărcare' })).toHaveCount(0);
  await expect(main.getByRole('button', { name: 'Salvează' })).toHaveCount(0);
  await expect(main.getByRole('button', { name: 'Anulează ciorna' })).toHaveCount(0);
  const warehouse = main.locator('fieldset').getByLabel('Gestiune');
  await expect(warehouse).toBeDisabled();
  await expect(warehouse.locator('option:checked')).toHaveText('VECHE');
  await expect(main.locator('fieldset').getByLabel('Motivul').locator('option:checked')).toHaveText('Plus la recepție');

  await main.getByRole('button', { name: 'Validează' }).click();
  await expect(main.getByRole('heading', { name: /NI NI-7/ })).toBeVisible();
  expect(sent).toEqual([{ call: 'POST /api/inventory/documents/7/validate', body: { rowVersion: draft.rowVersion } }]);
  await expect(main.getByRole('button', { name: 'Validează' })).toHaveCount(0);
});

test('Modificarea de preț, numai cu dreptul de validare: nu salvează întâi, iar magazinul dezactivat rămâne cel al documentului', async ({ page }) => {
  const sent = await openDraftWithout(page, 'Inv.RetailPrice.Edit', 'retail-price-changes');
  const main = page.locator('#main');

  await expect(main.getByRole('button', { name: 'Salvează' })).toHaveCount(0);
  const store = main.locator('fieldset').getByLabel('Gestiune');
  await expect(store).toBeDisabled();
  await expect(store.locator('option:checked')).toHaveText('VECHE');

  await main.getByRole('button', { name: 'Validează' }).click();
  await expect(main.getByRole('heading', { name: /MP MP-7/ })).toBeVisible();
  expect(sent).toEqual([{ call: 'POST /api/inventory/retail-price-changes/7/validate', body: { rowVersion: priceChange.rowVersion } }]);
});

test('Numai cu dreptul de editare: ciorna se modifică, dar nu se validează', async ({ page }) => {
  const sent = await openDraftWithout(page, 'Inv.LoadUnload.Validate');
  const main = page.locator('#main');

  await expect(main.getByRole('button', { name: '+ Încărcare' })).toBeVisible();
  await expect(main.getByRole('button', { name: 'Salvează' })).toBeVisible();
  await expect(main.locator('fieldset').getByLabel('Gestiune')).toBeEnabled();
  await expect(main.getByRole('button', { name: 'Validează' })).toHaveCount(0);
  expect(sent).toEqual([]);
});

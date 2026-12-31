import { expect, test, type Locator, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { apiHeaders, company, purchasingData } from './purchasing-fixture';
import { ensureSalesSettings, newCustomer, pickPartner, toast } from './sales-fixture';

// Introducerea pe grilă (Nucleu 3.3.1, regula 15; R246), în browser și pe date reale: modelul ales după cod, variantele create la prima cantitate,
// liniile salvate în comanda la furnizor, în NIR-ul manual, în comanda clientului, în aviz, în proformă și în factura cu livrare, varianta inactivă
// reactivată din grilă.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
});

interface Variant {
  readonly id: number;
  readonly code: string;
  readonly name: string;
  readonly isActive: boolean;
  readonly rowVersion: string;
}

async function send<T>(page: Page, method: 'POST' | 'PUT' | 'GET', path: string, data?: object): Promise<T> {
  const response = await page.request.fetch(path, { method, headers: await apiHeaders(page), ...(data === undefined ? {} : { data }) });
  expect(response.ok(), `${method} ${path}: ${await response.text()}`).toBeTruthy();
  return (await response.json()) as T;
}
type Saved = { id: number };

const variantsOf = async (page: Page, itemId: number) => (await send<{ variants: Variant[] }>(page, 'GET', `/api/core/items/${itemId}/variants`)).variants;

interface SavedLine {
  readonly variantCode: string;
  readonly uomId: number;
  readonly qty?: string;
  readonly countedQty?: string;
}
/** Liniile documentului deschis, citite de pe server: varianta, cantitatea și UM-ul. */
async function savedLines(page: Page, api: string) {
  const { lines } = await send<{ lines: SavedLine[] }>(page, 'GET', `${api}/${page.url().split('/').at(-1) ?? ''}`);
  return lines.map((l) => [l.variantCode, Number(l.qty ?? l.countedQty), l.uomId]);
}

/** Setul de băuturi din datele demonstrative (buc, bax de 6…) și baxul lui: un articol cu mai multe UM-uri. */
async function drinksSet(page: Page) {
  const { uomSets } = await send<{ uomSets: { id: number; code: string; lines: { uomId: number; factorToBase: string }[] }[] }>(
    page,
    'GET',
    '/api/core/items/lookups',
  );
  const drinks = uomSets.find((s) => s.code === 'BAUT05');
  const box = drinks?.lines.find((l) => Number(l.factorToBase) === 6)?.uomId ?? 0;
  expect(box, 'baxul de 6 din setul BAUT05').toBeGreaterThan(0);
  return { setId: drinks?.id, box };
}

/** Tranzacția unui document, după cod. */
async function transactionId(page: Page, documentType: string, code: string) {
  const transactions = await send<{ id: number; code: string }[]>(page, 'GET', `/api/core/document-generation/transactions?DocumentType=${documentType}`);
  const found = transactions.find((x) => x.code === code);
  expect(found, `tranzacția ${code}`).toBeDefined();
  return found?.id ?? 0;
}

/** Un model cu mărimile S și M și culorile Alb și Roșu; variantele se creează la prima utilizare. */
async function model(page: Page, uomSetId = 1): Promise<{ readonly id: number; readonly code: string; readonly uomId: number }> {
  const stamp = Date.now().toString(36).toUpperCase();
  const axis = async (prefix: string, name: string, values: readonly (readonly [string, string])[]) => {
    const list = await send<Saved>(page, 'POST', '/api/core/value-lists', {
      id: null,
      code: `${prefix}${stamp}`,
      name: `${name} ${stamp}`,
      producerPartnerId: null,
      isActive: true,
      rowVersion: null,
    });
    const ids: number[] = [];
    for (const [i, [code, label]] of values.entries()) {
      const saved = await send<Saved>(page, 'POST', `/api/core/value-lists/${list.id}/values`, {
        id: null,
        valueListId: list.id,
        groupId: null,
        code,
        name: label,
        colorHex: null,
        sortOrder: i + 1,
        isActive: true,
        rowVersion: null,
      });
      ids.push(saved.id);
    }
    const attribute = await send<Saved>(page, 'POST', '/api/core/item-attributes', {
      id: null,
      code: `${prefix}A${stamp}`,
      name,
      dataType: 3,
      valueListId: list.id,
      measureSystemListId: null,
      uomId: null,
      sortOrder: 10,
      isActive: true,
      rowVersion: null,
    });
    return { attribute: attribute.id, ids };
  };
  const size = await axis('MR', 'Mărime', [
    ['S', 'S'],
    ['M', 'M'],
  ]);
  const color = await axis('CL', 'Culoare', [
    ['ALB', 'Alb'],
    ['ROS', 'Roșu'],
  ]);
  const family = await send<Saved>(page, 'PUT', '/api/core/item-families', {
    id: null,
    code: `FAM${stamp}`,
    name: `Tricouri ${stamp}`,
    cnCode: null,
    isActive: true,
    rowVersion: null,
    axis1AttributeId: size.attribute,
    axis2AttributeId: color.attribute,
    axis3AttributeId: null,
    variantCreationMode: 1,
    collapseSingleGroup: false,
    nameTemplate: null,
    skuTemplate: null,
    attributes: [],
    stockLevels: [],
    defaults: [],
  });
  const item = await send<Saved>(page, 'POST', '/api/core/items', {
    id: null,
    code: null,
    name: `Tricou E2E ${stamp}`,
    itemType: 1,
    uomSetId,
    defaultVatRateId: 1,
    itemGroupId: null,
    pricePrecision: null,
    quantityPrecision: null,
    isStockable: true,
    cnCode: null,
    depositItemId: null,
    netWeightKg: null,
    grossWeightKg: null,
    volumeM3: null,
    isActive: true,
    rowVersion: null,
  });
  const detail = await send<{ code: string; rowVersion: string; baseUomId: number }>(page, 'GET', `/api/core/items/${item.id}`);
  await send(page, 'PUT', `/api/core/items/${item.id}/family`, { itemId: item.id, familyId: family.id, rowVersion: detail.rowVersion, resetCnCode: false });
  await send(page, 'PUT', `/api/core/items/${item.id}/model`, {
    itemId: item.id,
    attributes: [],
    allowed: [...size.ids.map((valueId) => ({ slot: 1, valueId })), ...color.ids.map((valueId) => ({ slot: 2, valueId }))],
    applyDefaults: false,
  });
  return { id: item.id, code: detail.code, uomId: detail.baseUomId };
}

/** Alege un articol după cod, din lista cu căutare. */
async function pick(page: Page, scope: Locator, code: string) {
  await page.waitForLoadState('networkidle');
  await scope.locator('.variant-picker .e-ddl').click();
  const popup = page.locator('.e-ddl.e-popup.e-popup-open');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(code, { delay: 30 });
  await expect(popup.locator('li.e-item-focus')).toHaveCount(1);
  await expect(popup.locator('li.e-item-focus')).toContainText(code);
  await page.keyboard.press('Enter');
  await expect(popup).toBeHidden();
}

/** Deschide grila documentului și alege modelul. */
async function openGrid(page: Page, code: string) {
  await page.getByRole('button', { name: 'Adaugă pe grilă' }).click();
  const entry = page.getByRole('region', { name: 'Adăugarea liniilor pe grila de variante' });
  await pick(page, entry, code);
  const grid = entry.getByRole('group', { name: 'Grila de variante' });
  await expect(grid).toBeVisible();
  return { entry, grid };
}

test('Comanda la furnizor: variantele se creează la prima cantitate, iar fiecare celulă ajunge o linie salvată', async ({ page }) => {
  const { supplier } = await purchasingData(page);
  const { name: supplierName } = await send<{ name: string }>(page, 'GET', `/api/core/partners/${supplier.id}`);
  const shirt = await model(page);
  await page.goto('/achizitii/comenzi/nou');
  await pickPartner(page, page.locator('.order-header'), supplier.fiscalCode, supplierName);
  const { entry, grid } = await openGrid(page, shirt.code);
  await expect(entry).toContainText('Cantitățile sunt în UM de bază');
  await grid.getByLabel('M / Roșu').fill('3');
  await grid.getByLabel('S / Alb').fill('2');
  await grid.getByRole('button', { name: 'Adaugă liniile (2)' }).click();
  await expect(toast(page, 'Linii adăugate din grilă: 2.')).toBeVisible();

  // Două linii, fără rândul gol de pornire, cu SKU-urile făcute din șablonul familiei; panoul așteaptă modelul următor.
  const rows = page.locator('table.order-lines tbody tr');
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0).locator('.variant-picker input')).toHaveValue(new RegExp(`^${shirt.code}-S-ALB · `));
  await expect(rows.nth(1).locator('.variant-picker input')).toHaveValue(new RegExp(`^${shirt.code}-M-ROS · `));
  await expect(grid).toBeHidden();
  await entry.getByRole('button', { name: 'Închide' }).click();
  const variants = (await variantsOf(page, shirt.id)).filter((v) => v.isActive);
  expect(variants.map((v) => v.code).sort()).toEqual([`${shirt.code}-M-ROS`, `${shirt.code}-S-ALB`]);

  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/achizitii\/comenzi\/\d+$/);
  expect(await savedLines(page, '/api/purchasing/orders')).toEqual([
    [`${shirt.code}-S-ALB`, 2, shirt.uomId],
    [`${shirt.code}-M-ROS`, 3, shirt.uomId],
  ]);
});

test('NIR-ul manual: liniile din grilă se salvează cu UM-ul de bază', async ({ page }) => {
  const { supplier, warehouse } = await purchasingData(page);
  const { name: supplierName } = await send<{ name: string }>(page, 'GET', `/api/core/partners/${supplier.id}`);
  const shirt = await model(page);
  await page.goto(`/achizitii/receptii/nou?tx=${await transactionId(page, 'Purchasing.GoodsReceipt', 'NIR-MAN')}`);
  await pickPartner(page, page.locator('section.card').first(), supplier.fiscalCode, supplierName);
  await page.getByRole('combobox', { name: 'Gestiune' }).selectOption(String(warehouse));
  await page.getByLabel(/Numărul avizului/).fill(`E2E ${Date.now()}`);
  const { grid } = await openGrid(page, shirt.code);
  await grid.getByLabel('S / Roșu').fill('4');
  await grid.getByLabel('M / Alb').fill('1');
  await grid.getByRole('button', { name: 'Adaugă liniile (2)' }).click();
  await expect(toast(page, 'Linii adăugate din grilă: 2.')).toBeVisible();
  for (const price of await page.getByLabel('Preț', { exact: true }).all()) {
    await price.fill('10');
  }
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/achizitii\/receptii\/\d+$/);
  expect(await savedLines(page, '/api/purchasing/receipts')).toEqual([
    [`${shirt.code}-S-ROS`, 4, shirt.uomId],
    [`${shirt.code}-M-ALB`, 1, shirt.uomId],
  ]);
});

test('Comanda clientului: varianta inactivă e ascunsă și se reactivează din grilă; cantitățile neadăugate opresc salvarea', async ({ page }) => {
  await ensureSalesSettings(page);
  const { warehouse } = await purchasingData(page);
  const customer = await newCustomer(page);
  const shirt = await model(page);
  await send<number>(page, 'POST', `/api/core/items/${shirt.id}/variants/generate`);
  const off = (await variantsOf(page, shirt.id)).find((v) => v.code === `${shirt.code}-S-ALB`);
  expect(off).toBeDefined();
  await send(page, 'PUT', `/api/core/items/${shirt.id}/variants/${off?.id ?? 0}`, { ...off, itemId: shirt.id, isActive: false });

  await page.goto('/vanzari/comenzi/nou');
  await pickPartner(page, page.locator('section.card').first(), customer.code, customer.name);
  await page.getByRole('combobox', { name: 'Gestiune' }).selectOption(String(warehouse));
  const { grid } = await openGrid(page, shirt.code);
  await expect(grid.getByLabel('S / Alb')).toHaveCount(0);
  await grid.getByLabel('M / Roșu').fill('2');
  await grid.getByLabel('Arată variantele inactive').check();
  await grid.getByRole('button', { name: 'Reactivează S / Alb' }).click();
  await expect(toast(page, 'Varianta a fost reactivată.')).toBeVisible();
  // Butonul apăsat a dispărut: focusul rămâne în grilă, nu se pierde la începutul paginii.
  await expect(grid.locator(':focus')).toHaveCount(1);
  await expect(grid.getByLabel('M / Roșu')).toHaveValue('2');
  await grid.getByLabel('S / Alb', { exact: true }).fill('1');

  const save = page.getByRole('button', { name: 'Salvează', exact: true });
  await save.click();
  await expect(toast(page, /Cantitățile din grilă nu sunt încă pe document/)).toBeVisible();
  await expect(page).toHaveURL(/\/vanzari\/comenzi\/nou$/);

  await grid.getByRole('button', { name: 'Adaugă liniile (2)' }).click();
  await expect(page.locator('table.order-lines tbody tr')).toHaveCount(2);
  for (const price of await page.getByLabel('Preț unitar', { exact: true }).all()) {
    await price.fill('25');
  }
  await save.click();
  await expect(page).toHaveURL(/\/vanzari\/comenzi\/\d+$/);
  expect(await savedLines(page, '/api/sales/orders')).toEqual([
    [`${shirt.code}-S-ALB`, 1, shirt.uomId],
    [`${shirt.code}-M-ROS`, 2, shirt.uomId],
  ]);
});

test('Avizul de vânzare: UM-ul e la vedere, cel de bază rămâne și la altă variantă a modelului, deși clientul comandă la bax', async ({ page }) => {
  await ensureSalesSettings(page);
  const { warehouse } = await purchasingData(page);
  const customer = await newCustomer(page);
  const { setId, box } = await drinksSet(page);
  const shirt = await model(page, setId);
  await send<number>(page, 'POST', `/api/core/items/${shirt.id}/variants/generate`);
  const [white, red] = ['ALB', 'ROS'].map((color) => `${shirt.code}-M-${color}`) as [string, string];
  for (const variant of (await variantsOf(page, shirt.id)).filter((v) => [white, red].includes(v.code))) {
    await send(page, 'POST', '/api/sales/customer-items', {
      id: null,
      allCompanies: true,
      partnerId: customer.id,
      itemVariantId: variant.id,
      customerCode: `C-${variant.code}`,
      customerName: null,
      orderUomId: box,
      orderMultiple: null,
      isListed: true,
      listedFrom: null,
      listedTo: null,
      isActive: true,
      rowVersion: null,
    });
  }

  await page.goto(`/vanzari/avize/nou?tx=${await transactionId(page, 'Sales.DeliveryNote', 'AV-MAN')}`);
  await pickPartner(page, page.locator('section.card').first(), customer.code, customer.name);
  await page.getByRole('combobox', { name: 'Gestiune' }).selectOption(String(warehouse));
  const { entry, grid } = await openGrid(page, shirt.code);
  await grid.getByLabel('S / Alb').fill('24');
  // Numai din tastatură: butonul apăsat dispare odată cu grila, iar focusul rămâne în panou, pentru modelul următor.
  await grid.getByRole('button', { name: 'Adaugă liniile (1)' }).press('Enter');
  await expect(toast(page, 'Linii adăugate din grilă: 1.')).toBeVisible();
  await expect(entry).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(entry.locator(':focus')).toHaveCount(1);

  const rows = page.locator('table.simple').first().locator('tbody tr');
  await expect(rows).toHaveCount(1);
  const uom = (row: number) => rows.nth(row).getByRole('combobox', { name: 'UM', exact: true });
  await expect(uom(0)).toHaveValue(String(shirt.uomId));
  await pick(page, rows.nth(0), white);
  await expect(rows.nth(0).locator('.variant-picker input')).toHaveValue(new RegExp(`^${white} · `));
  await expect(uom(0)).toHaveValue(String(shirt.uomId));
  await expect(rows.nth(0).getByLabel('Cantitate')).toHaveValue('24');

  // Linia scrisă de mână: propune UM de bază; baxul se alege la vedere.
  await page.getByRole('button', { name: 'Adaugă articol', exact: true }).click();
  await pick(page, rows.nth(1), red);
  await expect(uom(1)).toHaveValue(String(shirt.uomId));
  await uom(1).selectOption(String(box));
  await rows.nth(1).getByLabel('Cantitate').fill('2');
  for (const price of await page.getByLabel('Preț unitar', { exact: true }).all()) {
    await price.fill('5');
  }
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/vanzari\/avize\/\d+$/);
  expect(await savedLines(page, '/api/sales/delivery-notes')).toEqual([
    [white, 24, shirt.uomId],
    [red, 2, box],
  ]);
});

test('Proforma scrisă: UM-ul ales pe linie se salvează și rămâne la modificare, din setul articolului', async ({ page }) => {
  await ensureSalesSettings(page);
  const customer = await newCustomer(page);
  const { setId, box } = await drinksSet(page);
  const shirt = await model(page, setId);
  await send<number>(page, 'POST', `/api/core/items/${shirt.id}/variants/generate`);
  const red = `${shirt.code}-M-ROS`;

  await page.goto('/vanzari/proforme/nou');
  await pickPartner(page, page.locator('section.card').first(), customer.code, customer.name);
  const rows = page.locator('table.simple').first().locator('tbody tr');
  const uom = (row: number) => rows.nth(row).getByRole('combobox', { name: 'UM', exact: true });
  await pick(page, rows.nth(0), red);
  await expect(uom(0)).toHaveValue(String(shirt.uomId));
  await uom(0).selectOption(String(box));
  await rows.nth(0).getByLabel('Cantitate').fill('2');
  const { entry, grid } = await openGrid(page, shirt.code);
  await grid.getByLabel('S / Alb').fill('24');
  await grid.getByRole('button', { name: 'Adaugă liniile (1)' }).click();
  await expect(toast(page, 'Linii adăugate din grilă: 1.')).toBeVisible();
  await entry.getByRole('button', { name: 'Închide' }).click();
  await expect(rows).toHaveCount(2);

  // Prețul care nu se poate citi oprește salvarea pe ecran, cu linia marcată.
  const save = page.getByRole('button', { name: 'Salvează', exact: true });
  await rows.nth(0).getByLabel('Preț unitar').fill('60');
  await rows.nth(1).getByLabel('Preț unitar').fill('abc');
  await save.click();
  await expect(page.getByText('Fiecare linie are nevoie de articol, UM, cantitate pozitivă și preț.')).toBeVisible();
  await expect(rows.nth(1)).toHaveClass('invalid');
  await expect(rows.nth(0)).not.toHaveClass('invalid');
  await rows.nth(1).getByLabel('Preț unitar').fill('10');
  await save.click();
  await expect(page).toHaveURL(/\/vanzari\/proforme\/\d+$/);
  const saved = [
    [red, 2, box],
    [`${shirt.code}-S-ALB`, 24, shirt.uomId],
  ];
  expect(await savedLines(page, '/api/sales/proformas')).toEqual(saved);

  await page.getByRole('link', { name: 'Modifică', exact: true }).click();
  await expect(page).toHaveURL(/\/vanzari\/proforme\/\d+\/editeaza$/);
  await expect(uom(0)).toHaveValue(String(box));
  await expect(uom(1)).toHaveValue(String(shirt.uomId));
  // Lista are numai unitățile din setul articolului, nu tot nomenclatorul.
  const { units } = await send<{ units: { id: number; isActive: boolean }[] }>(page, 'GET', '/api/core/items/lookups');
  await expect.poll(() => uom(0).locator('option').count()).toBeLessThan(units.filter((u) => u.isActive).length);
  await rows.nth(1).getByLabel('Cantitate').fill('30');
  await save.click();
  await expect(page).toHaveURL(/\/vanzari\/proforme\/\d+$/);
  expect(await savedLines(page, '/api/sales/proformas')).toEqual([saved[0], [`${shirt.code}-S-ALB`, 30, shirt.uomId]]);
});

test('Factura cu livrare: liniile din grilă țin UM-ul de bază, iar pe linia scrisă de mână se alege baxul', async ({ page }) => {
  await ensureSalesSettings(page);
  const { warehouse } = await purchasingData(page);
  const customer = await newCustomer(page);
  const { setId, box } = await drinksSet(page);
  const shirt = await model(page, setId);
  await send<number>(page, 'POST', `/api/core/items/${shirt.id}/variants/generate`);

  await page.goto(`/vanzari/facturi/nou?tx=${await transactionId(page, 'Sales.Invoice', 'FV-LIV')}&livrare=1`);
  await pickPartner(page, page.locator('section.card').first(), customer.code, customer.name);
  await page.getByRole('combobox', { name: 'Gestiune' }).selectOption(String(warehouse));
  const { entry, grid } = await openGrid(page, shirt.code);
  await grid.getByLabel('S / Alb').fill('24');
  await grid.getByRole('button', { name: 'Adaugă liniile (1)' }).click();
  await expect(toast(page, 'Linii adăugate din grilă: 1.')).toBeVisible();
  await entry.getByRole('button', { name: 'Închide' }).click();
  const rows = page.locator('table.simple').first().locator('tbody tr');
  await expect(rows).toHaveCount(1);
  const uom = (row: number) => rows.nth(row).getByRole('combobox', { name: 'UM', exact: true });
  await expect(uom(0)).toHaveValue(String(shirt.uomId));
  await page.getByRole('button', { name: 'Adaugă articol', exact: true }).click();
  await pick(page, rows.nth(1), `${shirt.code}-M-ROS`);
  await expect(uom(1)).toHaveValue(String(shirt.uomId));
  await uom(1).selectOption(String(box));
  await rows.nth(1).getByLabel('Cantitate').fill('2');
  for (const price of await page.getByLabel('Preț unitar', { exact: true }).all()) {
    await price.fill('5');
  }
  await page.getByRole('button', { name: 'Salvează', exact: true }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  expect(await savedLines(page, '/api/sales/invoices')).toEqual([
    [`${shirt.code}-S-ALB`, 24, shirt.uomId],
    [`${shirt.code}-M-ROS`, 2, box],
  ]);
});

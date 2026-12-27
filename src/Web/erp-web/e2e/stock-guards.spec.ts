import { expect, test, type Page, type Route } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// UI-18 (R236-4): inventarul, în browser: focusul cititorului de coduri după blocarea zonei de lucru, dialogul nativ la alegerea altei
// linii și la altă adresă, valorile de peste o mie trimise neschimbate. Datele sunt răspunsuri pregătite.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
});

const count = (id: number, status: number) => ({
  id,
  uid: `00000000-0000-0000-0000-00000000000${String(id)}`,
  number: `INV-${String(id)}`,
  warehouseId: 1,
  warehouseCode: 'MAG',
  warehouseName: 'Magazin',
  countType: 2,
  scopeKind: 1,
  freezeMode: 1,
  isBlind: true,
  status,
  rowVersion: `v${String(id)}`,
  bookKeys: 5,
  countedKeys: 1,
  commission: [],
  scope: [],
  lists: [1, 2].map((listNo) => ({ id: listNo, listNo, name: `Raft ${String(listNo)}`, status: 1, bookKeys: 5, countedKeys: 1, scans: 1 })),
});

async function serveCounts(page: Page, status: number): Promise<void> {
  await page.route(/\/api\/inventory\/counts\?/, (route) => route.fulfill({ json: [count(1, status), count(2, status)] }));
  await page.route(/\/api\/inventory\/counts\/\d+$/, (route) => route.fulfill({ json: count(Number(route.request().url().split('/').at(-1)), status) }));
}

test('Lista de numărare: codurile citite unul după altul pleacă toate, iar altă listă întreabă de cantitatea scrisă', async ({ page }) => {
  await serveCounts(page, 2);
  await page.route('**/api/inventory/counts/*/lists/*/lines', (route) => route.fulfill({ json: [] }));
  const codes: string[] = [];
  const waiting: (() => void)[] = [];
  await page.route('**/api/inventory/terminal/counts/*/lists/*/lines', async (route: Route) => {
    codes.push(...(route.request().postDataJSON() as { lines: { code: string }[] }).lines.map((l) => l.code));
    await new Promise<void>((resolve) => waiting.push(resolve));
    await route.fulfill({ json: { lines: [{ qtyBase: '1.000000' }] } });
  });
  await page.goto('/stocuri/inventar/lista?count=1&list=1');
  const main = page.locator('#main');
  const code = main.getByLabel('Cod GS1, cod de bare sau CKU');
  await expect(code).toBeFocused();

  // Numai tastatura, ca un cititor de coduri: după fiecare răspuns focusul e din nou în câmpul de cod.
  for (const value of ['594001', '594002']) {
    await page.keyboard.type(value);
    await page.keyboard.press('Enter');
    await expect(main).toHaveAttribute('inert');
    await expect.poll(() => waiting.length).toBe(1);
    waiting.shift()?.();
    await expect(main).not.toHaveAttribute('inert');
    await expect(code).toBeFocused();
    await expect(code).toHaveValue('');
  }
  expect(codes).toEqual(['594001', '594002']);

  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  const quantity = main.getByLabel('Cantitate (implicit 1)');
  const list = main.getByLabel('Listă', { exact: true });
  await quantity.fill('4');
  await list.selectOption('2');
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(quantity).toHaveValue('4');
  await expect(list).toHaveValue('1');
  await list.selectOption('2');
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(list).toHaveValue('2');
  await expect(quantity).toHaveValue('');
});

test('Diferențe: altă linie întreabă de stabilirea începută, iar prețul de peste o mie pleacă la fel cum a venit', async ({ page }) => {
  await serveCounts(page, 3);
  const difference = (id: number) => ({
    id,
    itemVariantId: id,
    variantCode: `V${String(id)}`,
    variantName: `Articolul ${String(id)}`,
    bookQty: '10.000000',
    countedQty: '8.000000',
    diffQty: '-2.000000',
    unitCost: '5.00',
    diffValue: '-10.00',
    isForeignSerial: false,
    shrinkageQty: '0.000000',
    compensatedQty: '0.000000',
    lotCorrectionQty: '0.000000',
    chargeableQty: '0.000000',
    nonChargeableQty: '0.000000',
    replacementPrice: '1500.000000',
    unsettledQty: '2.000000',
    isDepreciationProposal: false,
    rowVersion: 'AAAA',
  });
  const summary = { unsettledLines: 2, plusValue: '0.00', minusValue: '20.00', shrinkageValue: '0.00', needsApproval: false, approvalThreshold: '0' };
  await page.route(/\/api\/inventory\/counts\/\d+\/differences(\?|$)/, (route) => route.fulfill({ json: [difference(1), difference(2)] }));
  await page.route('**/api/inventory/counts/*/settlement', (route) => route.fulfill({ json: { summary, shrinkage: [], pairs: [], imputations: [] } }));
  let sent: unknown;
  await page.route(/\/api\/inventory\/counts\/\d+\/differences\/\d+$/, (route) => {
    sent = route.request().postDataJSON();
    return route.fulfill({ json: { id: 1, rowVersion: 'AAAA' } });
  });
  await page.goto('/stocuri/inventar/diferente?count=1');
  const main = page.locator('#main');
  const row = (code: string) => main.locator('tr', { hasText: `Articolul ${code}` });
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  const chargeable = main.getByLabel('Imputabil', { exact: true });
  await row('1').click();
  await expect(main.getByLabel('Valoare de înlocuire (fără TVA)')).toHaveValue('1500');
  await chargeable.fill('2');

  await row('2').click();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(chargeable).toHaveValue('2');
  await main.getByRole('button', { name: 'Salvează', exact: true }).first().click();
  await expect(page.locator('.e-toast[role="alert"]', { hasText: 'Cauzele liniei au fost salvate.' })).toBeVisible();
  expect(sent).toMatchObject({ id: 1, chargeableQty: '2', replacementPrice: '1500' });

  // După salvare nu mai e nimic de pierdut: altă linie se deschide direct.
  await row('2').click();
  await expect(main.getByRole('heading', { name: 'V2' })).toBeVisible();
  await expect(unsaved).toBeHidden();
});

test('De primit: nota de primire începută se redeschide din expediția ei și după plecarea de pe ecran (R240)', async ({ page }) => {
  let draftReceiptId: number | null = null;
  let creations = 0;
  await page.route(/\/api\/inventory\/transit-shipments(\?|$)/, (route) =>
    route.fulfill({
      json: [
        {
          id: 1,
          npDocumentId: 11,
          npNumber: 'NP-1',
          fromWarehouseId: 1,
          fromWarehouseCode: 'CLUJ',
          toWarehouseId: 2,
          toWarehouseCode: 'PLOIESTI',
          shippedDate: '2026-12-01',
          status: 1,
          ageDays: 2,
          draftReceiptId,
        },
      ],
    }),
  );
  await page.route('**/api/inventory/transit-shipments/1/receipt', (route) => {
    creations += 1;
    draftReceiptId = 21;
    return route.fulfill({ json: { id: 21, rowVersion: 'AAAA' } });
  });
  await page.route(/\/api\/inventory\/documents\/21$/, (route) =>
    route.fulfill({
      json: {
        id: 21,
        documentType: 'NR',
        status: 1,
        number: null,
        documentDate: '2026-12-02',
        rowVersion: 'AAAA',
        transitShipmentId: 1,
        lines: [
          {
            id: 5,
            lineNumber: 1,
            itemVariantId: 1,
            variantCode: 'V1',
            itemName: 'Apă',
            qtyBase: '10.000000',
            receivedQtyBase: null,
            differenceResolution: null,
          },
        ],
      },
    }),
  );
  await page.goto('/stocuri/de-primit');
  const main = page.locator('#main');
  const quantity = main.getByLabel('Primit', { exact: true });
  await main.getByRole('button', { name: 'Primește' }).click();
  await expect(quantity).toHaveValue('10,000000');
  // Nota e creată: aceeași expediție nu se mai primește a doua oară, ci se continuă.
  await expect(main.getByRole('button', { name: 'Primește' })).toBeHidden();

  await page.reload();
  await expect(quantity).toBeHidden();
  await main.getByRole('button', { name: 'Continuă nota' }).click();
  await expect(quantity).toBeVisible();
  expect(creations).toBe(1);

  // Ciorna anulată se închide, iar expediția se poate primi din nou.
  await page.route('**/api/inventory/documents/21/cancel', (route) => {
    draftReceiptId = null;
    return route.fulfill({ json: { id: 21, rowVersion: 'BBBB' } });
  });
  await main.getByRole('button', { name: 'Anulează ciorna' }).click();
  await expect(main.getByRole('button', { name: 'Primește' })).toBeVisible();
  await expect(quantity).toBeHidden();
});

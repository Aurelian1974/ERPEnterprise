import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// UI-18 (R202): într-un ecran cu listă și fișă deschisă implicit, alegerea altui rând sau a modului „nou” întreabă înainte să
// piardă modificările nesalvate. Dialogul e <dialog> nativ, deci modalul și tastatura se văd numai în browser. Întrebarea unică
// la aceeași alegere cerută de două ori e probată în Vitest (useGuardedSelection.test.tsx).
test('Precizie: schimbarea fișei cu modificări nesalvate întreabă; „Rămân” păstrează, „Renunț” deschide alegerea', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/admin/config/precizie');

  const list = page.locator('section[aria-labelledby="precision-list-title"]');
  const form = page.locator('section[aria-labelledby="precision-form-title"]');
  const title = form.getByRole('heading', { level: 2 });
  const name = form.getByLabel('Denumire');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  const rows = list.locator('ul li button');

  // Fișa primei politici e deschisă implicit.
  await expect(rows.first()).toBeVisible();
  await expect(title).not.toHaveText('Politică nouă');
  const firstTitle = (await title.textContent()) ?? '';
  const savedName = await name.inputValue();

  await name.fill(`${savedName} modificat`);
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await expect(unsaved).toBeVisible();
  // Modal: restul paginii nu primește clicuri cât dialogul e deschis.
  await expect(page.locator('dialog:modal')).toHaveCount(1);
  // Escape = „Rămân”: fișa și textul rămân.
  await page.keyboard.press('Escape');
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText(firstTitle);
  await expect(name).toHaveValue(`${savedName} modificat`);

  await list.getByRole('button', { name: '+ Nouă' }).click();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(unsaved).toBeHidden();
  await expect(name).toHaveValue(`${savedName} modificat`);

  // „Renunț” deschide direct fișa nouă.
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText('Politică nouă');
  await expect(name).toHaveValue('');

  // Din fișa nouă, cu text, alegerea unui rând din tastatură întreabă; „Renunț” deschide rândul ales.
  await name.fill('De aruncat');
  await rows.first().focus();
  await page.keyboard.press('Enter');
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText(firstTitle);
  await expect(name).toHaveValue(savedName);

  // Fără modificări, alegerea nu întreabă.
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await expect(title).toHaveText('Politică nouă');
  await expect(unsaved).toBeHidden();
});

// UI-18 (R236): un formular care își ține valorile în `useState` (useDraftGuard). Nota manuală și șablonul recurent nu cer date
// pregătite; reîncărcarea paginii și întrebarea browserului se văd numai aici.
test('Contabilitate: nota manuală și șablonul recurent nu pierd ce s-a scris fără întrebare', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await page.goto('/finante/contabilitate/note');
  await page.getByRole('button', { name: '+ Notă manuală' }).click();
  const text = page.getByLabel('Explicație', { exact: true }).first();
  await text.fill('Corecție decembrie');

  // Altă pagină din aplicație: întrebarea noastră; „Rămân” păstrează textul.
  await page.evaluate('window.history.back()');
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(text).toHaveValue('Corecție decembrie');

  // Reîncărcarea: întreabă browserul; refuzul păstrează textul.
  const asked: string[] = [];
  page.once('dialog', (dialog) => {
    asked.push(dialog.type());
    void dialog.dismiss();
  });
  await page.evaluate('window.location.reload()');
  await expect.poll(() => asked).toEqual(['beforeunload']);
  await expect(text).toHaveValue('Corecție decembrie');

  // „Anulează” e renunțare voită: pleacă fără întrebare.
  await page.getByRole('button', { name: 'Anulează' }).click();
  await expect(page).toHaveURL(/\/finante\/contabilitate\/note$/);
  await expect(unsaved).toBeHidden();

  await page.locator('a[href="/finante/contabilitate/note-recurente"]').first().click();
  await page.getByRole('button', { name: 'Șablon nou' }).click();
  const name = page.getByLabel('Denumire', { exact: true });
  await name.fill('Chirie');
  await page.locator('a[href="/finante/contabilitate/note"]').first().click();
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(page).not.toHaveURL(/note-recurente/);
});

// UI-18 (R236): taburile cu formulare rămân montate și ascunse; că cel ascuns chiar nu se vede ține de stiluri, deci se probează aici.
// Conturile sunt cele livrate cu aplicația; testul nu salvează nimic.
test('Plan de conturi: alt tab păstrează ce s-a scris, alt cont întreabă', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/finante/contabilitate/plan-de-conturi');
  const search = page.getByRole('searchbox', { name: 'Caută după simbol sau denumire…' });
  const account = (code: string) => page.locator('tr.clickable').filter({ has: page.getByText(code, { exact: true }) });
  const heading = (code: string) => page.locator('aside').getByRole('heading', { level: 2, name: new RegExp(`^${code} `) });
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await search.fill('531');
  await account('5311').click();
  await expect(heading('5311')).toBeVisible();
  const currency = page.locator('aside').getByLabel('Monedă (doar pentru un cont într-o singură monedă)');
  await currency.fill('EUR');

  await page.getByRole('tab', { name: 'Dimensiuni' }).click();
  await expect(unsaved).toBeHidden();
  await expect(currency).toBeHidden();
  await page.getByRole('tab', { name: 'Date generale' }).click();
  await expect(currency).toHaveValue('EUR');

  await account('5314').click();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(heading('5311')).toBeVisible();
  await expect(currency).toHaveValue('EUR');

  await account('5314').click();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(heading('5314')).toBeVisible();
  await expect(currency).not.toHaveValue('EUR');
});

// UI-18 (R236): luna și anul care întreabă de modificări se scriu în continuare cifră cu cifră. Numai în browser: o valoare aplicată
// după un `await` ar fi înlocuită întâi cu cea veche, iar scrierea s-ar strica.
test('Declarații: luna și anul se scriu de la tastatură', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/finante/declaratii/decont-tva');
  const month = page.getByLabel('Luna');
  await month.focus();
  await page.keyboard.type('12', { delay: 60 });
  // Chromium nu trece singur de la numele lunii la an.
  await page.keyboard.press('ArrowRight');
  await page.keyboard.type('2025', { delay: 60 });
  await expect(month).toHaveValue('2025-12');
  await page.goto('/finante/declaratii/impozit-profit');
  const year = page.getByLabel('Anul', { exact: true });
  await year.focus();
  await page.keyboard.press('ControlOrMeta+a');
  await page.keyboard.type('2024', { delay: 60 });
  await expect(year).toHaveValue('2024');
});

// UI-18 (R236): câmpul Syncfusion al partenerului din Alocare revine la partenerul dinainte după „Rămân”. Partidele și partenerii
// sunt răspunsuri pregătite în test: se verifică numai lista reală din browser, nu datele.
test('Alocare: „Rămân” la alt partener readuce partenerul în câmp, cu lista închisă și bifele păstrate', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  const partner = (id: number) => ({ id, code: `P${String(id)}`, name: `Partener ${String(id)}`, fiscalCode: null, isActive: true });
  await page.route('**/api/core/partners?*', (route) => {
    const search = new URL(route.request().url()).searchParams.get('Search');
    // Partenerul 7 apare numai la căutarea lui: după „Rămân” trebuie să fie totuși în listă.
    const items = search?.includes('7') === true ? [partner(7)] : [partner(8), partner(9)];
    return route.fulfill({ json: { items, totalCount: items.length } });
  });
  await page.route(/\/api\/core\/partners\/\d+$/, (route) => route.fulfill({ json: partner(Number(route.request().url().split('/').at(-1))) }));
  await page.route('**/api/finance/partners/*/open-items*', (route) =>
    route.fulfill({
      json: [
        {
          openItemId: 1,
          role: 1,
          kind: 1,
          documentNo: 'FF-1',
          documentDate: '2026-12-01',
          dueDate: '2026-12-20',
          nextDueDate: '2026-12-20',
          currencyCode: 'RON',
          amount: '100.00',
          openAmount: '100.00',
          eInvoiceStatus: 0,
          isDisputed: false,
          rowVersion: 'AAAA',
        },
      ],
    }),
  );
  await page.goto('/finante/decontari/alocare');
  const field = page.locator('#f-partnerId');
  const popup = page.locator('#f-partnerId_popup');
  const pick = async (text: string) => {
    // Primele rezultate ajung după afișarea câmpului și refac lista: se așteaptă, altfel închid lista abia deschisă.
    await page.waitForLoadState('networkidle');
    await field.locator('xpath=ancestor::span[contains(@class,"e-ddl")]').click();
    await expect(popup.locator('input.e-input-filter')).toBeFocused();
    await page.keyboard.type(text, { delay: 30 });
    await popup.locator('li[role="option"]', { hasText: `Partener ${text}` }).click();
    // Lista se închide cu întârziere: un clic în acest timp nu o redeschide.
    await expect(popup).toBeHidden();
  };
  await pick('7');
  const mark = page.getByRole('checkbox', { name: 'Alege FF-1' });
  await mark.check();

  await pick('8');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(unsaved).toBeHidden();
  await expect(popup).toBeHidden();
  await expect(field).toHaveValue('Partener 7');
  await expect(mark).toBeChecked();

  await pick('8');
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(field).toHaveValue('Partener 8');
  await expect(mark).not.toBeChecked();
});

// Selectorul de dată Syncfusion își arată singur data scrisă: când filtrul e refuzat, trebuie să revină la cea a listei.
test('Obiecte în folosință: „Rămân” la altă dată readuce data listei și păstrează seria scrisă', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  const row = {
    id: 1,
    itemId: 1,
    itemCode: 'BOR',
    itemName: 'Bormașină',
    uomCode: 'BUC',
    individualNumber: 'OF-1',
    quantity: '1',
    unitValue: '500.00',
    value: '500.00',
    issuedOn: '2026-12-01',
    placedOn: '2026-12-01',
    employeeId: null,
    employeeName: null,
    locationId: null,
    locationName: null,
    costCenterId: null,
    costCenterName: null,
    issueId: 1,
    issueNumber: 'BDF-1',
    transactionCode: 'BDF',
    serialNumber: null,
  };
  const asked: (string | null)[] = [];
  await page.route('**/api/fixed-assets/in-use/records*', (route) => {
    asked.push(new URL(route.request().url()).searchParams.get('atDate'));
    return route.fulfill({ json: { rows: [row], total: 1, value: '500.00' } });
  });
  await page.goto('/mijloace-fixe/obiecte-folosinta');
  const date = page.getByRole('combobox', { name: 'La data' });
  await expect(date).toHaveValue(/^\d\d\.\d\d\.\d{4}$/);
  const listDate = await date.inputValue();
  await page
    .getByRole('row', { name: /Bormașină/ })
    .getByRole('button', { name: 'Modifică' })
    .click();
  const serial = page.getByRole('textbox', { name: 'Serie' });
  await serial.fill('SN-1');
  const before = asked.length;

  await date.fill('01.02.2026');
  await date.press('Tab');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(date).toHaveValue(listDate);
  await expect(serial).toHaveValue('SN-1');
  expect(asked).toHaveLength(before);

  await date.fill('01.02.2026');
  await date.press('Tab');
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect.poll(() => asked.at(-1)).toBe('2026-02-01');
  await expect(date).toHaveValue('01.02.2026');
});

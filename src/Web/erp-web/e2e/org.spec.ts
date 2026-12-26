import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signInFirstTime } from './helpers';
import { apiHeaders, company } from './purchasing-fixture';

/** Alege o valoare dintr-un DropDownList Syncfusion ca utilizatorul de la tastatura: deschide lista, scrie, Enter. */
async function choose(page: Page, fieldId: string, text: string, typed = text.slice(0, 4)) {
  // Reincarcarile in curs (de exemplu dupa schimbarea firmei) pot re-randa lista si inchide popup-ul.
  await page.waitForLoadState('networkidle');
  await page.locator(`#${fieldId}`).locator('xpath=ancestor::span[contains(@class,"e-ddl")]').click();
  await expect(page.locator(`#${fieldId}_popup`)).toBeVisible();
  const filter = page.locator(`#${fieldId}_popup input.e-input-filter`);
  if ((await filter.count()) === 0) {
    // Lista scurta, fara filtrare: un singur clic pe element trebuie sa schimbe valoarea (fara reincercari care ar ascunde erori).
    const option = page.locator(`#${fieldId}_popup li[role="option"]`, { hasText: text }).first();
    await expect(option).toBeVisible();
    await page.waitForTimeout(300);
    await option.click();
    await expect(page.locator(`#${fieldId}`)).toHaveValue(text);
    await expect(page.locator(`#${fieldId}_popup`)).toBeHidden();
    return;
  }
  await expect(filter).toBeFocused();
  await page.keyboard.type(typed, { delay: 30 });
  const focused = page.locator(`#${fieldId}_popup li.e-item-focus`);
  await expect(focused).toHaveCount(1);
  await expect(focused).toContainText(typed);
  if (((await focused.textContent()) ?? '').includes(text)) {
    await page.keyboard.press('Enter');
  } else {
    // Mai multe elemente incep la fel (de exemplu „Factură …”): clic pe cel cautat din lista filtrata.
    await page
      .locator(`#${fieldId}_popup li[role="option"]`)
      .filter({ hasText: new RegExp(`^${text}$`) })
      .click();
  }
  await expect(page.locator(`#${fieldId}`)).toHaveValue(text);
  // Lista inchisa complet inainte de urmatoarea: altfel inchiderea ei intarziata fura focusul listei deschise dupa ea.
  await expect(page.locator(`#${fieldId}_popup`)).toBeHidden();
}

/** Alege firma din antet pe un ecran fără modificări nesalvate: aplicația se reîncarcă pentru ea, fără întrebare. */
async function switchCompany(page: Page, name: string, typed?: string) {
  await page.waitForLoadState('networkidle');
  const reloaded = page.waitForEvent('load');
  await choose(page, 'company', name, typed);
  await reloaded;
  await expect(page.getByRole('dialog', { name: 'Schimbați firma curentă?' })).toBeHidden();
  await expect(page.locator('#company')).toHaveValue(name);
}

/** Alege localitatea din nomenclatorul SIRUTA (lista cu cautare pe server): eticheta incepe cu numele, urmat de comuna si codul postal. */
async function chooseCity(page: Page, name: string) {
  await page.waitForLoadState('networkidle');
  await page.locator('#f-city').locator('xpath=ancestor::span[contains(@class,"e-ddl")]').click();
  const popup = page.locator('#f-city_popup');
  await expect(popup).toBeVisible();
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(name, { delay: 30 });
  const option = popup.locator('li[role="option"]', { hasText: new RegExp(`^${name}( ·|$)`) }).first();
  await expect(option).toBeVisible();
  await option.click();
  await expect(popup).toBeHidden();
  await expect(page.locator('#f-city')).toHaveValue(new RegExp(`^${name}( ·|$)`));
}

/** Un IBAN romanesc valid (mod 97), diferit la fiecare rulare. */
function newIban(): string {
  const account = `AAAA${String(Date.now()).padStart(16, '0').slice(-16)}`;
  const numeric = `${account}RO00`.replace(/[A-Z]/g, (c) => String(c.charCodeAt(0) - 55));
  let remainder = 0;
  for (const digit of numeric) {
    remainder = (remainder * 10 + Number(digit)) % 97;
  }
  return `RO${String(98 - remainder).padStart(2, '0')}${account}`;
}

test('administratorul creează un grup, o firmă cu cont bancar și o serie de facturi', async ({ page }) => {
  // Fluxul cel mai lung al suitei (grup, firma, cont, serie, schimbarea firmei): ~30 s pe baza de dezvoltare.
  test.setTimeout(90_000);
  const suffix = Date.now().toString(36).toUpperCase().slice(-5);
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);

  const nav = page.getByRole('navigation', { name: 'Meniul principal' });
  // Grupul „Administrare” poate fi strâns în meniu.
  if (!(await nav.getByRole('link', { name: 'Firme și structură' }).isVisible())) await nav.getByRole('button', { name: 'Administrare' }).click();
  await nav.getByRole('link', { name: 'Firme și structură' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Firme și structură organizatorică' })).toBeVisible();

  // Grup nou
  await page.getByRole('button', { name: '+ Grup' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Grup nou' })).toBeVisible();
  await page.getByLabel('Cod', { exact: true }).fill(`G${suffix}`);
  await page.getByLabel('Denumire', { exact: true }).fill(`Grup E2E ${suffix}`);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page).toHaveURL(/nod=g-\d+/);
  await expect(page.locator('.e-toast .e-toast-content').last()).toContainText('Modificările au fost salvate.');
  await expect(page.locator('.tree-card')).toContainText(`Grup E2E ${suffix}`);

  // Firma noua, cu validarea CUI-ului pe server
  await page.getByRole('button', { name: '+ Firmă' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Firmă nouă' })).toBeVisible();
  await page.getByLabel('Cod', { exact: true }).fill(`F${suffix}`);
  await page.locator('#f-name').fill(`Firma E2E ${suffix} SRL`);
  await page.locator('#f-fiscalCode').fill('RO12345670');
  await page.locator('#f-tradeRegisterNo').fill('J40/1234/2015');
  await page.locator('#f-shareCapital').fill('200,00');
  await page.locator('#f-address').fill('Str. Exemplului nr. 10');
  await choose(page, 'f-countyCode', 'București');
  // A1: schimbarea tarii goleste judetul (altfel ramanea ascuns si salvarea pica pe server).
  await choose(page, 'f-countryCode', 'Germania', 'Germ');
  await expect(page.locator('#f-countyCode')).toHaveValue('');
  // A3: pentru Romania judetul se cere pe camp, inainte de trimitere.
  await choose(page, 'f-countryCode', 'România', 'Rom');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('#f-countyCode-error')).toHaveText('Alegeți județul.');
  await choose(page, 'f-countyCode', 'București');
  await chooseCity(page, 'Sectorul 1');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('#f-fiscalCode-error')).toContainText('CUI');
  await expect(page.locator('.e-toast.e-toast-danger').last()).toBeVisible();

  await page.locator('#f-fiscalCode').fill(`RO${newFiscalCode()}`);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page).toHaveURL(/nod=c-\d+/);
  await expect(page.getByRole('heading', { level: 2, name: new RegExp(`Firma E2E ${suffix} SRL`) })).toBeVisible();
  await expect(page.locator('.e-treeview li.e-list-item.e-active > .e-text-content .tree-name')).toHaveText(`Firma E2E ${suffix} SRL`);
  await expect(page.locator('#f-shareCapital')).toHaveValue('200,00');

  // UI-18: editarea din Date generale supravietuieste schimbarii tab-ului.
  await chooseCity(page, 'Sectorul 2');
  await page.getByRole('tab', { name: 'Conturi bancare' }).click();
  await page.getByRole('tab', { name: 'Date generale' }).click();
  await expect(page.locator('#f-city')).toHaveValue(/^Sectorul 2( ·|$)/);
  // Tastatura tab-urilor (WAI-ARIA): sageata dreapta trece la tab-ul urmator si il activeaza.
  await page.getByRole('tab', { name: 'Date generale' }).press('ArrowRight');
  await expect(page.getByRole('tab', { name: 'Structură juridică' })).toBeFocused();
  await expect(page.getByRole('tab', { name: 'Structură juridică' })).toHaveAttribute('aria-selected', 'true');
  // Plecarea cu modificari nesalvate cere confirmare; „Rămân” pastreaza fisa si editarea.
  await page.getByRole('button', { name: '+ Grup' }).click();
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(unsaved).toBeHidden();
  await expect(page).toHaveURL(/nod=c-\d+/);
  await page.getByRole('tab', { name: 'Date generale' }).click();
  await expect(page.locator('#f-city')).toHaveValue(/^Sectorul 2( ·|$)/);
  // „Anulează” readuce valorile salvate, deci fisa nu mai are modificari.
  await page.getByRole('button', { name: 'Anulează' }).click();
  await expect(page.locator('#f-city')).toHaveValue(/^Sectorul 1( ·|$)/);

  // Cont bancar implicit
  await page.getByRole('tab', { name: 'Conturi bancare' }).click();
  await page.getByRole('button', { name: '+ Cont bancar' }).click();
  const iban = newIban();
  await page.locator('#bank-iban').fill(iban);
  await page.locator('#bank-bankName').fill('Banca E2E');
  await page.getByRole('form', { name: 'Cont bancar' }).getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.e-grid')).toContainText(iban);

  // Seria de facturi a firmei, din Configurare › Serii
  await page.getByRole('tab', { name: 'Serii' }).click();
  await page.getByRole('link', { name: /Configurare › Serii/ }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Configurare' })).toBeVisible();
  await page.getByRole('button', { name: '+ Serie nouă' }).click();
  await choose(page, 'f-documentTypeCode', 'Factură fiscală', 'Factur');
  await page.locator('#f-prefix').fill(`E${suffix}`);
  await expect(page.locator('.example')).toContainText(`E${suffix}-${new Date().getFullYear()}-000001`);
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.e-grid')).toContainText(`E${suffix}`);

  // Schimbarea firmei curente din antet reincarca aplicatia pe acelasi ecran, de fiecare data; fara modificari nesalvate nu intreaba.
  await page.goto('/admin/config/serii');
  const before = await page.locator('#company').inputValue();
  await switchCompany(page, `Firma E2E ${suffix} SRL`, 'Firma');
  await expect(page.locator('#series-title')).toContainText(`Firma E2E ${suffix} SRL`);
  await switchCompany(page, before);
  await expect(page.locator('#series-title')).toContainText(before);

  // Pe ecranul Firme, firma aleasa din antet devine nodul selectat si fisa ei se afiseaza.
  await page.goto('/admin/firme?nod=g-1');
  await switchCompany(page, `Firma E2E ${suffix} SRL`, 'Firma');
  await expect(page).toHaveURL(/nod=c-\d+/);
  await expect(page.getByRole('heading', { level: 2, name: new RegExp(`Firma E2E ${suffix} SRL`) })).toBeVisible();
  await expect(page.locator('.e-treeview li.e-list-item.e-active > .e-text-content .tree-name')).toHaveText(`Firma E2E ${suffix} SRL`);
  await switchCompany(page, before);
  await expect(page.getByRole('heading', { level: 2, name: new RegExp(before) })).toBeVisible();
});

test('schimbarea firmei: cu modificări nesalvate întreabă; „Rămân” păstrează ecranul, „Schimb firma” pornește aplicația de la capăt', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  // Răspunsul /me de după autentificare memorează firma aleasă de server; abia după el se fixează firma testului.
  await expect(page.locator('#company')).not.toHaveValue('');
  await page.evaluate((id) => localStorage.setItem('erp.companyId', String(id)), company);
  await page.goto('/');
  const headers = await apiHeaders(page);
  const { companies } = (await (await page.request.get('/api/core/me', { headers })).json()) as { companies: { id: number; name: string }[] };
  const first = companies.find((c) => c.id === company)?.name ?? '';
  const second = companies.find((c) => c.id !== company)?.name ?? '';

  // O gestiune care există numai în prima firmă.
  const warehouses = '/api/inventory/warehouses';
  const { lookups } = (await (await page.request.get(warehouses, { headers })).json()) as { lookups: { locations: { id: number }[] } };
  const code = `SF-${Date.now().toString(36).toUpperCase()}`;
  const created = await page.request.post(warehouses, {
    headers,
    data: {
      id: null,
      code,
      name: 'Depozit E2E schimbarea firmei',
      locationId: lookups.locations[0]?.id ?? null,
      kind: 1,
      valuationBasis: 1,
      retailPriceListId: null,
      thirdPartyId: null,
      negativeStockPolicy: null,
      defaultCostCenterId: null,
      deliveryOrderMode: 0,
      returnWarehouseId: null,
      purpose: 1,
      rowVersion: null,
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();

  const ofFirst = page.getByRole('button', { name: code });
  await page.goto('/stocuri/gestiuni');
  await expect(ofFirst).toBeVisible();

  // „Rămân”: aceeași firmă, același ecran, cu ce era scris în el.
  const search = page.getByLabel('Cod, denumire, locație…');
  await search.fill(code);
  await page.getByRole('button', { name: '+ Gestiune nouă' }).click();
  const written = page.getByLabel('Denumire *');
  await written.fill('Scrisă și nesalvată');
  await choose(page, 'company', second);
  const dialog = page.getByRole('dialog', { name: 'Schimbați firma curentă?' });
  await dialog.getByRole('button', { name: 'Rămân' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.locator('#company')).toHaveValue(first);
  await expect(search).toHaveValue(code);
  await expect(written).toHaveValue('Scrisă și nesalvată');

  // Din clipa reîncărcării, toate cererile pleacă pentru firma aleasă, iar gestiunea celei vechi nu se mai vede.
  let reloading = false;
  const asked: (string | undefined)[] = [];
  page.on('request', (request) => {
    if (request.isNavigationRequest() && request.frame() === page.mainFrame()) {
      reloading = true;
    } else if (reloading && request.url().includes('/api/')) {
      asked.push(request.headers()['x-company-id']);
    }
  });
  await choose(page, 'company', second);
  await expect(dialog).toContainText(`Aplicația se reîncarcă pentru ${second}. Modificările nesalvate se pierd.`);
  const reloaded = page.waitForEvent('load');
  await dialog.getByRole('button', { name: 'Schimb firma' }).click();
  await reloaded;
  await expect(page.locator('#company')).toHaveValue(second);
  await expect(page.getByRole('heading', { level: 1, name: 'Gestiuni' })).toBeVisible();
  await expect(ofFirst).toBeHidden();
  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'Ajutor' }).click();
  await page.goBack();
  await expect(page.getByRole('heading', { level: 1, name: 'Gestiuni' })).toBeVisible();
  await expect(ofFirst).toBeHidden();
  expect(asked).toContain(String(companies.find((c) => c.id !== company)?.id));
  expect(asked).not.toContain(String(company));

  // Întoarcerea la prima firmă îi arată din nou gestiunea; fișa ei, deschisă, e refuzată de cealaltă firmă.
  await switchCompany(page, first);
  await ofFirst.click();
  await expect(page.getByRole('heading', { level: 2, name: code })).toBeVisible();
  await switchCompany(page, second);
  await expect(page.getByRole('alert').filter({ hasText: 'Gestiunea nu există în firma curentă.' })).toBeVisible();
});

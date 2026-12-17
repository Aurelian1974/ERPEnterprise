import { createHmac } from 'node:crypto';
import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { newFiscalCode, signIn, signInFirstTime } from './helpers';

// Mijloace fixe M7 (pasul M7.7c): inventarierea cap-coada din ecran. Datele de pornire prin API (o locatie noua, doua bunuri ale tertilor in ea,
// administratorul legat de un angajat, ca sa fie membru al comisiei), apoi din ecran: pornirea inventarului (m7-01), scanarea pe telefon cu
// „Incheie locatia” (m7-02), diferentele cu rezolvarea lipsei, validarea si inchiderea (m7-03); rapoartele si tabloul de bord (m7-04…m7-07)
// fotografiate pentru verificarea vizuala (test-results/fa-m7/*.png). Bunurile tertilor nu cer intrari, amortizare sau exercitii. Firma 1.
const company = 1;
const shots = 'test-results/fa-m7';

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  mkdirSync(shots, { recursive: true });
});

async function apiHeaders(page: Page): Promise<Record<string, string>> {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

async function post<T>(page: Page, headers: Record<string, string>, url: string, data: unknown): Promise<T> {
  const response = await page.request.post(url, { headers, data });
  expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
  return (await response.json()) as T;
}

/** Codul TOTP (RFC 6238: HMAC-SHA1, 30 s, 6 cifre) din cheia Base32 afisata la activarea 2FA. */
function totp(sharedKey: string): string {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const ch of sharedKey.replace(/[\s=]/g, '').toUpperCase()) bits += alphabet.indexOf(ch).toString(2).padStart(5, '0');
  const key = Buffer.from((bits.match(/.{8}/g) ?? []).map((b) => parseInt(b, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const hmac = createHmac('sha1', key).update(counter).digest();
  const offset = (hmac[hmac.length - 1] ?? 0) & 0x0f;
  return String((hmac.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

/** Prima autentificare a unui utilizator nou: parola noua, apoi activarea 2FA obligatoriu cu codul TOTP. */
async function firstSignInWithTwoFactor(page: Page, userName: string, temporary: string) {
  const password = `Nou#${Date.now().toString(36)}Ab9`;
  await page.goto('/');
  await expect(page).toHaveURL(/\/account\/login/);
  await signIn(page, userName, temporary);
  await expect(page).toHaveURL(/\/account\/password$/);
  await page.locator('#NewPassword').fill(password);
  await page.locator('#ConfirmPassword').fill(password);
  await page.locator('form button[type="submit"].primary').click();
  await expect(page).toHaveURL(/\/account\/login\?Message=changed/);
  await signIn(page, userName, password);
  await expect(page).toHaveURL(/\/account\/2fa/);
  const sharedKey = (await page.locator('.key').first().innerText()).trim();
  await page.locator('#Password').fill(password);
  await page.locator('#Code').fill(totp(sharedKey));
  await page.locator('form button[type="submit"].primary').click();
  await page.locator('a.btn.primary').click();
  await expect(page).toHaveURL(/\/$/);
}

/** Seria implicita a inventarierilor pe anul curent (baza E2E nu o are), creata daca lipseste. */
async function countSeries(page: Page, headers: Record<string, string>, year: number) {
  const listed = (await (await page.request.get(`/api/core/companies/${String(company)}/number-series?year=${String(year)}`, { headers })).json()) as {
    documentTypeCode: string;
    branchId: number | null;
    isDefault: boolean;
    closedAt: string | null;
  }[];
  if (listed.some((x) => x.documentTypeCode === 'FixedAssets.AssetCount' && x.branchId === null && x.isDefault && x.closedAt === null)) return;
  await post(page, headers, `/api/core/companies/${String(company)}/number-series`, {
    id: null,
    companyId: company,
    branchId: null,
    documentTypeCode: 'FixedAssets.AssetCount',
    prefix: 'E2EINV',
    year,
    nextNumber: 1,
    padding: 6,
    isFiscal: false,
    isDefault: true,
    autoRollover: true,
    rowVersion: null,
  });
}

/**
 * Scanarea cere ca utilizatorul sa fie angajatul unui membru al comisiei; administratorul E2E e cont de sistem (nu se leaga de angajat), asa ca testul
 * creeaza un angajat si un utilizator al lui (rolul MEMBRU_COMISIE pe firma E2E), cu parola temporara (schimbata la prima autentificare) si 2FA-ul obligatoriu activat din test (TOTP).
 */
async function inventoryUser(page: Page, headers: Record<string, string>, suffix: string): Promise<{ employeeId: number; userName: string; password: string }> {
  const employee = await post<{ id: number }>(page, headers, '/api/core/employees', {
    id: null,
    companyId: company,
    branchId: null,
    employeeNo: `E2E-M7-${suffix}`,
    firstName: 'Ana',
    lastName: 'Inventar',
    department: null,
    jobTitle: 'Președinte comisie',
    workEmail: null,
    phone: null,
    hireDate: null,
    leaveDate: null,
    isActive: true,
    rowVersion: null,
  });
  const lookups = (await (await page.request.get('/api/core/users/lookups', { headers })).json()) as { roles: { id: number; code: string }[] };
  const role = lookups.roles.find((r) => r.code === 'MEMBRU_COMISIE');
  expect(role, 'rolul MEMBRU_COMISIE există').toBeDefined();
  const userName = `e2e.inv.${suffix.toLowerCase()}`;
  const saved = await post<{ temporaryPassword: string | null }>(page, headers, '/api/core/users', {
    id: null,
    userName,
    kind: 1,
    employeeId: employee.id,
    firstName: 'Ana',
    lastName: 'Inventar',
    email: null,
    phone: null,
    externalAccessType: null,
    externalPartnerId: null,
    sponsorUserId: null,
    accessReason: null,
    validFrom: null,
    validUntil: null,
    language: 'ro',
    lastCompanyId: company,
    isActive: true,
    rowVersion: null,
    roles: [{ roleId: role?.id, companyId: company }],
  });
  expect(saved.temporaryPassword, 'parola temporară a utilizatorului nou').toBeTruthy();
  return { employeeId: employee.id, userName, password: saved.temporaryPassword ?? '' };
}

test('inventarul pornește, se scanează pe telefon, lipsa se rezolvă, se validează și se închide; ecranele M7 pentru verificarea vizuală', async ({
  page,
  browser,
}) => {
  const headers = await apiHeaders(page);
  const suffix = Date.now().toString(36).toUpperCase().slice(-6);
  const member = await inventoryUser(page, headers, suffix);
  const locationCode = `INV${suffix}`;
  const location = await post<{ id: number }>(page, headers, `/api/core/companies/${String(company)}/locations`, {
    id: null,
    companyId: company,
    branchId: null,
    code: locationCode,
    name: `Depozit inventar E2E ${suffix}`,
    locationType: 1,
    address: 'Str. Fabricii 1',
    city: 'Cluj-Napoca',
    countyCode: 'CJ',
    countryCode: 'RO',
    postalCode: null,
    isActive: true,
    rowVersion: null,
  });
  const owner = await post<{ id: number }>(page, headers, '/api/core/partners', {
    id: null,
    code: `BI${suffix}`,
    name: `Închirieri Inventar E2E ${suffix} SRL`,
    partnerType: 1,
    fiscalCode: newFiscalCode(),
    isCustomer: false,
    isSupplier: true,
    partnerGroupId: null,
    vatPayer: true,
    vatOnCollection: false,
    anafInactive: false,
    tradeRegisterNo: null,
    address: 'Str. Morii 3',
    city: 'Cluj-Napoca',
    countyCode: 'CJ',
    countryCode: 'RO',
    postalCode: null,
    phone: null,
    email: null,
    intraGroupCompanyId: null,
    isActive: true,
    rowVersion: null,
  });
  const today = new Date().toISOString().slice(0, 10);
  await countSeries(page, headers, Number(today.slice(0, 4)));
  const goods = async (number: string, name: string) =>
    post<{ id: number }>(page, headers, '/api/fixed-assets/third-party-assets', {
      id: null,
      kind: 1,
      inventoryNumber: number,
      name,
      ownerPartnerId: owner.id,
      contractNumber: `CT-${suffix}`,
      contractStart: null,
      contractEnd: null,
      declaredValue: '12000',
      locationId: location.id,
      employeeId: null,
      receivedOn: today,
      notes: null,
      rowVersion: null,
    });
  const found = `TF${suffix}`;
  const missing = `TL${suffix}`;
  await goods(found, `Stivuitor închiriat ${suffix}`);
  await goods(missing, `Transpalet închiriat ${suffix}`);

  const lookups = (await (await page.request.get('/api/fixed-assets/document-lookups', { headers })).json()) as {
    transactions: { id: number; code: string }[];
  };
  const transaction = lookups.transactions.find((x) => x.code === 'INV-ANUAL');
  expect(transaction, JSON.stringify(lookups.transactions.map((x) => x.code))).toBeDefined();
  const count = await post<{ id: number }>(page, headers, '/api/fixed-assets/asset-counts', {
    id: null,
    transactionTypeId: transaction?.id,
    countDate: today,
    dueDate: null,
    includeAssets: false,
    includeInUse: false,
    includeThirdParty: true,
    decisionReference: `Decizia E2E ${suffix}`,
    notes: null,
    locationIds: [location.id],
    groupIds: [],
    committees: [
      { committeeNo: 1, name: 'Comisia centrală', isCentral: true, members: [{ employeeId: member.employeeId, isChair: true }], locationIds: [location.id] },
    ],
    rowVersion: null,
  });

  // m7-01: pornirea din fișa inventarului (instantaneul evidenței: cele două bunuri ale terților).
  await page.goto(`/mijloace-fixe/inventarieri?id=${String(count.id)}`);
  await expect(page.getByRole('button', { name: 'Pornește inventarul' })).toBeVisible();
  await page.screenshot({ path: `${shots}/m7-01-inventariere-ciorna.png`, fullPage: true });
  await page.getByRole('button', { name: 'Pornește inventarul' }).click();
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Inventarul a pornit' })).toBeVisible();
  await expect(page.getByText(found).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m7-01-inventariere.png`, fullPage: true });

  // m7-02: scanarea pe telefon: locația din eticheta ei, un bun găsit, apoi „Încheie locația” cu celălalt lipsă.
  // Contextul nou nu primește singur opțiunile din playwright.config (adresa, certificatul de dezvoltare).
  const phone = await browser.newContext({ ...test.info().project.use, viewport: { width: 412, height: 915 } });
  const scanner = await phone.newPage();
  await firstSignInWithTwoFactor(scanner, member.userName, member.password);
  await scanner.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  // Lista locației vine cu întârziere, ca pe o rețea slabă: bunul e scanat înaintea ei și ecranul spune totuși rezultatul (UI-11).
  await scanner.route('**/scan-list?**', async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 1500));
    await route.continue();
  });
  await scanner.goto('/mijloace-fixe/scanare');
  await scanner.getByLabel('Codul locației (scanați eticheta locației)').fill(locationCode);
  await scanner.keyboard.press('Enter');
  await scanner.getByLabel('Cod scanat sau tastat').fill(found);
  await scanner.getByRole('button', { name: 'Scanează' }).click();
  await expect(scanner.locator('.e-toast .e-toast-content').filter({ hasText: `${found}: scanat;` })).toBeVisible();
  await expect(scanner.locator('.e-toast .e-toast-content').filter({ hasText: `${found}: găsit.` })).toBeVisible();
  await expect(scanner.getByText('1 / 2 găsite')).toBeVisible();
  await scanner.screenshot({ path: `${shots}/m7-02-scanare.png`, fullPage: true });
  scanner.once('dialog', (dialog) => void dialog.accept());
  await scanner.getByRole('button', { name: 'Încheie locația' }).click();
  await expect(scanner.locator('.e-toast .e-toast-content').filter({ hasText: 'Locația este încheiată: 1 găsite din 2, 1 lipsă.' })).toBeVisible();
  await scanner.screenshot({ path: `${shots}/m7-02-locatie-incheiata.png`, fullPage: true });
  await phone.close();

  // m7-03: lipsa bunului terților se rezolvă „Fără acțiune”, inventarul se validează și se închide.
  await page.goto(`/mijloace-fixe/inventarieri?id=${String(count.id)}`);
  const differences = page.getByRole('region', { name: 'Diferențe la inventar' });
  await expect(differences).toBeVisible();
  const row = differences.getByRole('row').filter({ hasText: missing });
  await row.getByRole('combobox').first().selectOption('8');
  await row.getByLabel('Motiv sau observații').fill('Bunul a fost ridicat de proprietar înainte de inventar.');
  await expect(differences.getByRole('button', { name: 'Salvează rezolvările' })).toBeEnabled();
  await differences.getByRole('button', { name: 'Salvează rezolvările' }).click();
  await expect(page.locator('.e-toast').last()).toBeVisible();
  await page.screenshot({ path: `${shots}/m7-03-diferente.png`, fullPage: true });
  await differences.getByRole('button', { name: 'Validează inventarul' }).click();
  await expect(differences.getByRole('button', { name: 'Închide inventarul' })).toBeEnabled();
  await differences.getByRole('button', { name: 'Închide inventarul' }).click();
  await expect(differences.getByRole('button', { name: 'Închide inventarul' })).toHaveCount(0);
  const closed = (await (await page.request.get(`/api/fixed-assets/asset-counts/${String(count.id)}`, { headers })).json()) as { status: number };
  expect(closed.status, 'inventarul este închis').toBe(4);
  await page.screenshot({ path: `${shots}/m7-03-inchis.png`, fullPage: true });

  // m7-04…m7-07: rapoartele și tabloul de bord, pentru verificarea vizuală.
  for (const [path, shot] of [
    ['/mijloace-fixe/rapoarte', 'm7-05-rapoarte'],
    ['/mijloace-fixe/tablou-de-bord', 'm7-07-tablou-de-bord'],
    ['/mijloace-fixe/inventarieri', 'm7-01-lista'],
  ] as const) {
    await page.goto(path);
    await expect(page.locator('h1').first()).toBeVisible();
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }
});

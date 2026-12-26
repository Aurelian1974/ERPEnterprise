import { expect, test, type Page, type Route } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// UI-18 (R236): cât rulează o salvare, zona de lucru (`<main>`) e blocată (`WorkArea`, `useExclusive`). Se vede numai în browser: jsdom nu
// aplică `inert`, nu descarcă fișiere și nu desenează conturul de focus. Datele sunt răspunsuri pregătite, iar cererea de salvare e
// ținută pe loc, ca să se vadă ce primește ecranul între timp.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
});

/** Ține pe loc răspunsurile unei cereri; `release` așteaptă sosirea cererii, apoi o lasă pe cea mai veche să primească răspunsul. */
async function hold(page: Page, url: string | RegExp, respond: (route: Route) => Promise<void>, method?: string) {
  const waiting: (() => void)[] = [];
  await page.route(url, async (route) => {
    if (method !== undefined && route.request().method() !== method) return route.fallback();
    await new Promise<void>((resolve) => waiting.push(resolve));
    return respond(route);
  });
  return {
    release: async () => {
      await expect.poll(() => waiting.length).toBeGreaterThan(0);
      waiting.shift()?.();
    },
  };
}
const refuse = (route: Route) => route.fulfill({ status: 409, contentType: 'application/problem+json', json: { status: 409, detail: 'Refuzat de server.' } });

test('Note recurente: cât durează salvarea nu se scrie în formular și nu se deschide alt rând; după răspuns, focusul e la loc', async ({ page }) => {
  const line = (accountId: number, side: number) => ({ accountId, side, amountRon: '100.00', balanceAccountId: null, costCenterId: null, description: null });
  const template = (id: number, name: string) => ({
    id,
    name,
    journalId: 1,
    journalCode: 'DV',
    periodicity: 1,
    nextDate: '2027-01-31',
    endDate: null,
    description: null,
    isActive: true,
    rowVersion: 'AAAA',
    lines: [line(1, 1), line(2, 2)],
  });
  const account = (id: number, code: string) => ({ id, code, name: `Cont ${code}`, isActive: true, isPostable: true });
  await page.route('**/api/finance/gl-accounts', (route) => route.fulfill({ json: [account(1, '612'), account(2, '401')] }));
  await page.route('**/api/finance/journals', (route) => route.fulfill({ json: [{ id: 1, code: 'DV', name: 'Diverse' }] }));
  await page.route('**/api/finance/recurring-entries', (route) => route.fulfill({ json: [template(1, 'Chirie'), template(2, 'Leasing')] }));
  // Serverul simulat: prima salvare e refuzată, a doua reușește; fiecare răspunde numai când o cere testul.
  let saves = 0;
  const answers = await hold(page, /\/api\/finance\/recurring-entries\/\d+$/, (route) => {
    saves += 1;
    return saves === 1 ? refuse(route) : route.fulfill({ json: { id: 1, rowVersion: 'BBBB' } });
  });

  await page.goto('/finante/contabilitate/note-recurente');
  const main = page.locator('#main');
  const other = main.locator('tr', { hasText: 'Leasing' });
  await main.locator('tr', { hasText: 'Chirie' }).click();
  const name = page.getByLabel('Denumire', { exact: true });
  const save = main.getByRole('button', { name: 'Salvează', exact: true });
  await name.fill('Chirie sediu');

  const at = async (target: typeof name) => {
    const box = await target.boundingBox();
    if (box === null) throw new Error('Elementul nu e pe ecran.');
    return [box.x + box.width / 2, box.y + box.height / 2] as const;
  };
  const tryToChange = async () => {
    await expect(main).toHaveAttribute('inert');
    // Mausul și tastatura adevărate: `click` și `fill` ar aștepta sau ar ocoli blocarea.
    await page.mouse.click(...(await at(name)));
    await page.keyboard.type('XYZ');
    await page.mouse.click(...(await at(other)));
    await expect(name).toHaveValue('Chirie sediu');
    await expect(page.getByRole('dialog', { name: 'Aveți modificări nesalvate' })).toBeHidden();
  };

  await save.click();
  await tryToChange();
  await answers.release();
  await expect(main.getByText('Refuzat de server.')).toBeVisible();
  await expect(main).not.toHaveAttribute('inert');
  await expect(save).toBeFocused();
  await expect(name).toHaveValue('Chirie sediu');

  await save.click();
  await tryToChange();
  // Meniul rămâne activ în timpul salvării.
  await expect(page.locator('a[href="/finante/contabilitate/note"]').first()).toBeEnabled();
  await answers.release();
  await expect(name).toBeHidden();
  await expect(main).not.toHaveAttribute('inert');
  expect(saves).toBe(2);
  await other.click();
  await expect(name).toHaveValue('Leasing');
});

// La formularele React Hook Form, „Salvează” e dezactivat cât durează trimiterea: focusul trebuie să revină totuși la el.
test('Conturi de trezorerie: după o salvare refuzată, focusul revine la „Salvează”, iar formularul se poate corecta', async ({ page }) => {
  const answers = await hold(page, '**/api/finance/treasury-accounts', refuse, 'POST');
  await page.goto('/finante/trezorerie/conturi');
  const main = page.locator('#main');
  await main.getByRole('button', { name: '+ Cont nou' }).click();
  const name = page.getByLabel('Denumire *', { exact: true });
  await page.getByLabel('Cod *', { exact: true }).fill('CASA-E2E');
  await name.fill('Casa de probă');
  const save = main.getByRole('button', { name: 'Salvează', exact: true });
  await save.click();
  await expect(main).toHaveAttribute('inert');
  await page.keyboard.type('XYZ');
  await answers.release();
  await expect(main).not.toHaveAttribute('inert');
  await expect(main.getByText('Refuzat de server.')).toBeVisible();
  await expect(save).toBeFocused();
  await expect(name).toHaveValue('Casa de probă');
  await name.fill('Casa centrală');
  await expect(name).toHaveValue('Casa centrală');
});

// Salvarea pornită la ieșirea din câmp: numai browserul arată ce se întâmplă cu focusul care tocmai se muta într-o zonă devenită blocată.
test('Trezorerie: folderul salvat la Tab lasă focusul pe câmpul următor, iar meniul utilizatorului merge în timpul salvării', async ({ page }) => {
  const account = (id: number, code: string) => ({
    id,
    code,
    name: `Cont ${code}`,
    kind: 1,
    currencyCode: 'RON',
    isActive: true,
    bankFormatProfileId: null,
    importFolder: null,
  });
  await page.route('**/api/finance/bank-accounts', (route) => route.fulfill({ json: [account(1, 'BCR'), account(2, 'BRD')] }));
  const answers = await hold(page, '**/api/finance/treasury-accounts/*/bank-format', (route) => route.fulfill({ json: { id: 1 } }));
  await page.goto('/admin/config/finante-trezorerie');
  await page.getByRole('tab', { name: 'Profile bancare' }).click();
  const main = page.locator('#main');
  const folder = main.getByLabel('Folder de import');
  const nextProfile = main.getByLabel('Profil', { exact: true }).nth(1);

  await folder.first().fill('banca-bcr');
  await page.keyboard.press('Tab');
  await expect(main).toHaveAttribute('inert');
  await expect(nextProfile).not.toBeFocused();
  await answers.release();
  await expect(main).not.toHaveAttribute('inert');
  await expect(nextProfile).toBeFocused();

  // Cu mausul: elementul pe care s-a apăsat primește focusul după salvare.
  await folder.first().fill('banca-bcr-2');
  await folder.nth(1).click();
  await expect(main).toHaveAttribute('inert');
  await answers.release();
  await expect(main).not.toHaveAttribute('inert');
  await expect(folder.nth(1)).toBeFocused();

  await folder.first().fill('banca-bcr-3');
  await page.keyboard.press('Tab');
  await expect(main).toHaveAttribute('inert');
  await page.getByRole('button', { name: 'Meniul utilizatorului' }).click();
  await page.getByRole('menuitem', { name: 'Autentificare în doi pași' }).click();
  await expect(page).toHaveURL(/\/cont\/2fa$/);
});

test('Închiderea lunii: raportul care sosește în timpul rulării verificărilor se descarcă', async ({ page }) => {
  const year = new Date().getFullYear();
  const period = {
    id: 1,
    periodNo: 1,
    startDate: `${String(year)}-01-01`,
    endDate: `${String(year)}-01-31`,
    status: 1,
    isImported: false,
    softClosedAt: null,
    softClosedByName: null,
    closedAt: null,
    closedByName: null,
    rowVersion: 'AAAA',
  };
  const fiscalYear = { id: 1, year, startDate: `${String(year)}-01-01`, endDate: `${String(year)}-12-31`, status: 1, vatPeriodicity: 1, rowVersion: 'AAAA' };
  await page.route('**/api/finance/periods', (route) => route.fulfill({ json: [{ ...fiscalYear, periods: [period] }] }));
  await page.route('**/api/finance/periods/1/close-run', (route) =>
    route.fulfill({ json: { id: 1, periodId: 1, canClose: false, startedAt: `${String(year)}-02-01T08:00:00Z`, startedByName: null, steps: [] } }),
  );
  const checks = await hold(page, '**/api/finance/periods/1/close-run', (route) => route.fulfill({ json: { id: 2 } }), 'POST');
  const report = await hold(page, '**/api/finance/periods/1/close-report*', (route) =>
    route.fulfill({ contentType: 'application/pdf', body: '%PDF-1.4 probă' }),
  );
  await page.goto('/finante/inchideri/luna');
  const main = page.locator('#main');

  // Raportul se pregătește fără să blocheze ecranul; între timp se pornesc verificările, care îl blochează.
  const asked = page.waitForRequest('**/close-report*');
  await main.getByRole('button', { name: 'Raportul de închidere (PDF)' }).click();
  await asked;
  await expect(main).not.toHaveAttribute('inert');
  await main.getByRole('button', { name: 'Rulează lista' }).click();
  await expect(main).toHaveAttribute('inert');

  const file = page.waitForEvent('download', { timeout: 10_000 });
  await report.release();
  expect((await file).suggestedFilename()).toBe(`Inchiderea_${String(year)}-01.pdf`);
  await expect(main).toHaveAttribute('inert');
  await checks.release();
  await expect(main).not.toHaveAttribute('inert');
});

test('Setările băncii: o notificare afișată se poate închide în timpul salvării', async ({ page }) => {
  const save = await hold(page, '**/api/finance/settings', refuse, 'PUT');
  await page.goto('/admin/config/finante-trezorerie');
  await page.getByRole('tab', { name: 'Bancă' }).click();
  const main = page.locator('#main');
  const button = main.getByRole('button', { name: 'Salvează', exact: true });
  const notice = page.locator('.e-toast[role="alert"]', { hasText: 'Refuzat de server.' });

  // Prima salvare e refuzată: notificarea stă 6 secunde, dacă nu o închide utilizatorul.
  await button.click();
  await expect(main).toHaveAttribute('inert');
  await save.release();
  await expect(notice).toBeVisible();
  await expect(main).not.toHaveAttribute('inert');

  await button.click();
  await expect(main).toHaveAttribute('inert');
  await notice.locator('.e-toast-close-icon').click();
  await expect(notice).toBeHidden({ timeout: 2_000 });
  await expect(main).toHaveAttribute('inert');
  await save.release();
  await expect(main).not.toHaveAttribute('inert');
});

test('Document de casă: după F9, ecranul refăcut la versiunea nouă nu primește contur în jurul zonei de lucru, iar tastele lucrează', async ({ page }) => {
  let version = 'AAAA';
  const day = '2026-12-01';
  const draft = () => ({
    id: 1,
    treasuryAccountId: 1,
    treasuryAccountCode: 'CASA',
    treasuryAccountName: 'Casa',
    kind: 4,
    number: null,
    documentDate: day,
    status: 1,
    partnerId: null,
    employeeId: null,
    personName: null,
    hasPersonId: false,
    currencyCode: 'RON',
    exchangeRate: '1.000000',
    rateDate: day,
    totalAmount: '100.00',
    totalAmountRon: '100.00',
    description: 'Sold',
    reversalOfId: null,
    reversedById: null,
    createdAt: `${day}T08:00:00Z`,
    lines: [],
    rowVersion: version,
  });
  await page.route('**/api/finance/cash-desk*', (route) =>
    route.fulfill({
      json: {
        lookups: {
          accounts: [{ id: 1, code: 'CASA', name: 'Casa', currencyCode: 'RON', canValidate: true }],
          operationTypes: [],
          counterAccounts: [],
          employees: [],
          dimensions: [],
        },
        day: {
          treasuryAccountId: 1,
          code: 'CASA',
          name: 'Casa',
          currencyCode: 'RON',
          day,
          openingBalance: '0.00',
          totalIn: '0.00',
          totalOut: '0.00',
          closingBalance: '0.00',
          isClosed: false,
          firstOpenDay: null,
          lastClosedDay: null,
          maxClosingBalance: null,
        },
        documents: [],
      },
    }),
  );
  await page.route('**/api/finance/cash-documents/1', (route) => {
    if (route.request().method() === 'PUT') version = 'BBBB';
    return route.fulfill({ json: route.request().method() === 'PUT' ? { id: 1, rowVersion: version } : draft() });
  });
  let validations = 0;
  const validation = await hold(page, '**/api/finance/cash-documents/1/validate', (route) => {
    validations += 1;
    return refuse(route);
  });

  await page.goto('/finante/trezorerie/casa/document?id=1');
  const main = page.locator('#main');
  const description = main.getByLabel('Explicație');
  await description.fill('Sold la deschidere');
  await page.keyboard.press('F9');
  await expect(main).toHaveAttribute('inert');
  await validation.release();
  await expect(main).not.toHaveAttribute('inert');

  // Formularul a fost refăcut de la versiunea nouă: câmpul din care s-a apăsat F9 nu mai există, deci focusul e pe zona de lucru.
  await expect(main).toBeFocused();
  await expect(main).toHaveCSS('outline-style', 'none');
  // Tasta ecranului merge din nou.
  await page.keyboard.press('F9');
  await expect(main).toHaveAttribute('inert');
  await validation.release();
  await expect(main).not.toHaveAttribute('inert');
  expect(validations).toBe(2);
});

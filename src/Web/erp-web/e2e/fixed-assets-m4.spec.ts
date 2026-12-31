import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime, todayRo } from './helpers';

// Mijloace fixe M4 (pasul M4.9, fluxurile criteriilor 02.15-M4-A1…A10): o fisa noua (intrarea si PIF-ul prin API) pusa in conservare din ecranul m4-06,
// apoi raportul „Bunuri in conservare” si tab-ul „Istoric” al fisei cu documentul; ecranele m4-01…m4-08 si rapoartele M4 fotografiate pentru
// verificarea vizuala (test-results/fa-m4/*.png). Firma 1 a bazei E2E.
const company = 1;
const shots = 'test-results/fa-m4';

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

function monthStart(offset: number): string {
  const now = new Date(todayRo());
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1)).toISOString().slice(0, 10);
}

/** O fisa noua in grupa IT, intrata si pusa in functiune pe 15 ale lunii trecute; intoarce id-ul si numarul de inventar. */
async function commissionedAsset(page: Page, name: string): Promise<{ id: number; inventoryNumber: string }> {
  const headers = await apiHeaders(page);
  const l = (await (await page.request.get('/api/fixed-assets/document-lookups', { headers })).json()) as {
    transactions: { id: number; code: string }[];
    locations: { id: number }[];
    employees: { id: number }[];
  };
  const groups = (await (await page.request.get('/api/fixed-assets/groups', { headers })).json()) as { id: number; code: string }[];
  const intakeTx = l.transactions.find((x) => x.code === 'MFI-PRD');
  const pifTx = l.transactions.find((x) => x.code === 'PIF-MFI');
  const group = groups.find((g) => g.code === 'IT');
  expect(intakeTx && pifTx && group, JSON.stringify(l.transactions.map((x) => x.code))).toBeTruthy();
  const suffix = Date.now().toString(36).slice(-5);

  const years = (await (await page.request.get('/api/finance/periods', { headers })).json()) as { year: number }[];
  for (const year of new Set([monthStart(-1), monthStart(0)].map((m) => Number(m.slice(0, 4))))) {
    if (!years.some((y) => y.year === year)) {
      const created = await page.request.post('/api/finance/fiscal-years', { headers, data: { year, startDate: null, endDate: null, vatPeriodicity: 1 } });
      expect(created.ok(), await created.text()).toBeTruthy();
    }
  }

  let employee = l.employees[0]?.id;
  if (employee === undefined) {
    const created = await page.request.post('/api/core/employees', {
      headers,
      data: {
        id: null,
        companyId: company,
        branchId: null,
        employeeNo: `E2E-M4-${suffix}`,
        firstName: 'Ana',
        lastName: 'Gestionar',
        department: null,
        jobTitle: 'Administrator patrimoniu',
        workEmail: null,
        phone: null,
        hireDate: null,
        leaveDate: null,
        isActive: true,
        rowVersion: null,
      },
    });
    expect(created.ok(), await created.text()).toBeTruthy();
    employee = ((await created.json()) as { id: number }).id;
  }

  const day = `${monthStart(-1).slice(0, 8)}15`;
  const intake = await page.request.post('/api/fixed-assets/intakes', {
    headers,
    data: {
      id: null,
      transactionTypeId: intakeTx?.id,
      documentDate: day,
      accountingDate: null,
      partnerId: null,
      sourceDocumentRef: 'PV E2E M4',
      currencyCode: null,
      exchangeRate: null,
      commissionImmediately: false,
      notes: null,
      rowVersion: null,
      lines: [
        {
          name,
          assetGroupId: group?.id,
          classificationId: null,
          intakeValue: '9600',
          pieces: 1,
          locationId: l.locations[0]?.id,
          responsibleEmployeeId: employee,
          costCenterId: null,
          warrantyUntil: null,
        },
      ],
    },
  });
  expect(intake.ok(), await intake.text()).toBeTruthy();
  const draft = (await intake.json()) as { id: number; rowVersion: string };
  const validated = await page.request.post(`/api/fixed-assets/intakes/${String(draft.id)}/validate`, {
    headers,
    data: { id: draft.id, rowVersion: draft.rowVersion },
  });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  const detail = (await (await page.request.get(`/api/fixed-assets/intakes/${String(draft.id)}`, { headers })).json()) as {
    lines: { id: number; assetId: number }[];
  };
  const line = detail.lines[0];
  expect(line).toBeDefined();

  const pif = await page.request.post('/api/fixed-assets/commissionings', {
    headers,
    data: {
      transactionTypeId: pifTx?.id,
      commissioningDate: day,
      notes: 'Recepție E2E',
      findings: null,
      picks: [{ sourceDocumentType: 'FixedAssets.AssetIntake', sourceDocumentId: draft.id, sourceLineId: line?.id, qty: '1', amount: null, amountRon: null }],
      members: [{ employeeId: employee, isChairman: true, role: 'Președinte' }],
    },
  });
  expect(pif.ok(), await pif.text()).toBeTruthy();
  const saved = (await pif.json()) as { id: number; rowVersion: string };
  const done = await page.request.post(`/api/fixed-assets/commissionings/${String(saved.id)}/validate`, {
    headers,
    data: { id: saved.id, rowVersion: saved.rowVersion },
  });
  expect(done.ok(), await done.text()).toBeTruthy();
  const asset = (await (await page.request.get(`/api/fixed-assets/assets/${String(line?.assetId ?? 0)}`, { headers })).json()) as { inventoryNumber: string };
  return { id: line?.assetId ?? 0, inventoryNumber: asset.inventoryNumber };
}

test('Conservarea din m4-06 → raportul „Bunuri în conservare” și istoricul fișei; ecranele M4 fotografiate', async ({ page }) => {
  const asset = await commissionedAsset(page, `Imprimantă E2E ${Date.now().toString(36).slice(-5)}`);

  // m4-06: punerea în conservare, din ecran.
  await page.goto('/mijloace-fixe/conservare');
  await expect(page.getByRole('heading', { name: 'Conservare' })).toBeVisible();
  await page.getByRole('button', { name: '+ Punere în conservare' }).click();
  await page.getByLabel('Număr de inventar (sau scanare)').fill(asset.inventoryNumber);
  await page.getByRole('button', { name: 'Adaugă fișa' }).click();
  await expect(page.getByText(asset.inventoryNumber).first()).toBeVisible();
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.locator('.pill').filter({ hasText: 'Ciornă' }).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m4-06-ciorna.png`, fullPage: true });

  // UI-18 (R236): validarea pleacă de la ciorna salvată, deci cu un text nesalvat întreabă; „Rămân” nu validează și păstrează textul.
  const notes = page.getByLabel('Constatări și condiții');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  await notes.fill('Depozitată în magazie');
  await page.getByRole('button', { name: 'Validează' }).click();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(unsaved).toBeHidden();
  await expect(notes).toHaveValue('Depozitată în magazie');
  await expect(page.locator('h2 .pill').filter({ hasText: 'Ciornă' })).toBeVisible();
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(unsaved).toBeHidden();
  await expect(page.locator('h2 .pill').filter({ hasText: 'Validat' })).toBeVisible();
  await page.screenshot({ path: `${shots}/m4-06-validat.png`, fullPage: true });

  // Raportul „Bunuri în conservare”.
  await page.goto('/mijloace-fixe/rapoarte?raport=conservations');
  await expect(page.getByRole('tab', { name: 'Bunuri în conservare' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('cell', { name: new RegExp(asset.inventoryNumber) })).toBeVisible();
  await page.screenshot({ path: `${shots}/rapoarte-conservare.png`, fullPage: true });
  for (const [tab, shot] of [
    ['Bunuri pe responsabil', 'rapoarte-responsabil'],
    ['Mișcări în perioadă', 'rapoarte-miscari'],
    ['Modernizări și reevaluări', 'rapoarte-modernizari'],
    ['Deprecieri active', 'rapoarte-deprecieri'],
  ] as const) {
    await page.getByRole('tab', { name: tab }).click();
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }

  // Istoricul fișei: punerea în conservare apare cu tranzacția.
  await page.goto(`/mijloace-fixe/fise?id=${String(asset.id)}`);
  await page.getByRole('tab', { name: 'Istoric' }).click();
  await expect(page.getByRole('cell', { name: /CNS-PUN/ })).toBeVisible();
  await page.screenshot({ path: `${shots}/fisa-istoric.png`, fullPage: true });

  // Ecranele m4-01…m4-08, pentru verificarea vizuală; citirile lor răspund (R310: listele Deprecieri și Estimări dădeau mereu 500).
  const failed: string[] = [];
  page.on('response', (r) => {
    if (r.status() >= 500) {
      failed.push(`${r.status()} ${r.url()}`);
    }
  });
  for (const [path, heading, shot] of [
    ['/mijloace-fixe/bonuri-miscare', 'Bonuri de mișcare', 'm4-01-bonuri'],
    ['/mijloace-fixe/modernizari', 'Modernizări', 'm4-02-modernizari'],
    ['/mijloace-fixe/deprecieri', 'Deprecieri', 'm4-03-deprecieri'],
    ['/mijloace-fixe/reevaluari', 'Reevaluări', 'm4-04-reevaluari'],
    ['/mijloace-fixe/estimari', 'Estimări și reclasificări', 'm4-estimari'],
    ['/mijloace-fixe/restructurari', 'Compunere și descompunere', 'm4-07-restructurari'],
  ] as const) {
    await page.goto(path);
    await expect(page.getByRole('heading', { name: heading, exact: true })).toBeVisible();
    await page.waitForLoadState('networkidle');
    expect(failed, path).toEqual([]);
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }
  await page.goto('/mijloace-fixe/restructurari?nou=SPLIT');
  await expect(page.getByText('Fișele rezultate')).toBeVisible();
  await page.screenshot({ path: `${shots}/m4-08-descompunere.png`, fullPage: true });
});

test('Deprecieri și Estimări și reclasificări: lista arată documentele ecranului și le deschide', async ({ page }) => {
  // R310: amândouă cer lista fără fel, iar serverul răspundea mereu 500.
  const asset = await commissionedAsset(page, `Server E2E ${Date.now().toString(36).slice(-5)}`);
  const headers = await apiHeaders(page);
  const { transactions } = (await (await page.request.get('/api/fixed-assets/document-lookups', { headers })).json()) as {
    transactions: { id: number; code: string }[];
  };
  const draft = async (code: string, line: object): Promise<number> => {
    const created = await page.request.post('/api/fixed-assets/value-changes', {
      headers,
      data: {
        transactionTypeId: transactions.find((x) => x.code === code)?.id,
        documentDate: `${monthStart(-1).slice(0, 8)}20`,
        effectiveMonth: null,
        reasonId: null,
        constructionId: null,
        notes: null,
        lines: [{ assetId: asset.id, asComponent: false, ...line }],
        impairmentId: null,
      },
    });
    expect(created.ok(), await created.text()).toBeTruthy();
    return ((await created.json()) as { id: number }).id;
  };
  const impairment = await draft('MVM-DEP', { recoverableValue: '9000' });
  const estimate = await draft('MVM-DNU', { bookCode: 'BOOK', remainingLifeMonths: 24 });

  for (const [path, own, id, other] of [
    ['/mijloace-fixe/deprecieri', 'MVM-DEP', impairment, 'MVM-DNU'],
    ['/mijloace-fixe/estimari', 'MVM-DNU', estimate, 'MVM-DEP'],
  ] as const) {
    await page.goto(path);
    const list = page.locator('.partner-list');
    await list
      .getByRole('button', { name: new RegExp(`^${own} `) })
      .first()
      .click();
    await expect(page).toHaveURL(new RegExp(`[?&]id=${String(id)}$`));
    await expect(list.getByRole('button', { name: new RegExp(`^${other} `) })).toHaveCount(0);
  }
});

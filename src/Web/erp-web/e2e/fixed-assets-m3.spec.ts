import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime, todayRo } from './helpers';

// Mijloace fixe M3 (pasul M3.9, criteriile 02.15-M3-A4 si A8): fluxul lunar al amortizarii pe o fisa noua — intrarea si PIF-ul (prin API) cu doua luni in
// urma, ciorna lunii trecute generata si validata din ecranul Amortizarea lunii, nota 6811 = 28xx, pasul C3 DEPRECIATION indeplinit — si ecranele m3-01,
// m3-02, m3-03, m3-04, m3-05 si rapoartele M3 fotografiate pentru verificarea vizuala (test-results/fa-m3/*.png).
// Citirile (m3-04) se deschid fara fisa pe unitati: baza E2E nu are utilaje cu metoda pe unitati. Firma 1 a bazei E2E.
const company = 1;
const shots = 'test-results/fa-m3';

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

/** Prima zi a lunii de acum `offset` luni („2026-10-01”). */
function monthStart(offset: number): string {
  const now = new Date(todayRo());
  const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1));
  return d.toISOString().slice(0, 10);
}

/** O fisa noua in grupa IT, cu centru de cost, intrata si pusa in functiune pe 15 ale lunii de acum doua luni (prima cota: luna trecuta). */
async function commissionedAsset(page: Page, name: string): Promise<number> {
  const headers = await apiHeaders(page);
  const lookups = await page.request.get('/api/fixed-assets/document-lookups', { headers });
  expect(lookups.ok(), await lookups.text()).toBeTruthy();
  const l = (await lookups.json()) as {
    transactions: { id: number; code: string }[];
    locations: { id: number }[];
    employees: { id: number }[];
    dimensions: { id: number; dimensionType: string }[];
  };
  const groups = (await (await page.request.get('/api/fixed-assets/groups', { headers })).json()) as { id: number; code: string }[];
  const intakeTx = l.transactions.find((x) => x.code === 'MFI-PRD');
  const pifTx = l.transactions.find((x) => x.code === 'PIF-MFI');
  const group = groups.find((g) => g.code === 'IT');
  expect(intakeTx && pifTx && group, JSON.stringify(l.transactions.map((x) => x.code))).toBeTruthy();
  const suffix = Date.now().toString(36).slice(-5);

  // Baza E2E nu are exercitiile financiare; perioadele lunilor folosite trebuie sa existe pentru C3.
  const years = (await (await page.request.get('/api/finance/periods', { headers })).json()) as { year: number }[];
  for (const year of new Set([monthStart(-2), monthStart(-1)].map((m) => Number(m.slice(0, 4))))) {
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
        employeeNo: `E2E-M3-${suffix}`,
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
  // Validarea amortizarii cere centrul de cost pe fisa.
  let costCenter = l.dimensions.find((d) => d.dimensionType === 'COST_CENTER')?.id;
  if (costCenter === undefined) {
    const created = await page.request.post('/api/core/dimensions', {
      headers,
      data: {
        id: null,
        companyId: company,
        dimensionType: 'COST_CENTER',
        code: `E2E-CC-${suffix}`,
        name: 'Service E2E',
        parentId: null,
        responsibleUserId: null,
        validFrom: null,
        validTo: null,
        isActive: true,
        rowVersion: null,
      },
    });
    expect(created.ok(), await created.text()).toBeTruthy();
    costCenter = ((await created.json()) as { id: number }).id;
  }

  const day = `${monthStart(-2).slice(0, 8)}15`;
  const intake = await page.request.post('/api/fixed-assets/intakes', {
    headers,
    data: {
      id: null,
      transactionTypeId: intakeTx?.id,
      documentDate: day,
      accountingDate: null,
      partnerId: null,
      sourceDocumentRef: 'PV E2E M3',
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
          intakeValue: '7200',
          pieces: 1,
          locationId: l.locations[0]?.id,
          responsibleEmployeeId: employee,
          costCenterId: costCenter,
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
  return line?.assetId ?? 0;
}

test('Fluxul lunar: PIF → ciornă → validare → nota 6811 → pasul C3 îndeplinit; ecranele M3 fotografiate', async ({ page }) => {
  const name = `Server E2E ${Date.now().toString(36).slice(-5)}`;
  const assetId = await commissionedAsset(page, name);
  const month = monthStart(-1);

  // m3-01: simularea sau ciorna lunii trecute, apoi validarea si nota.
  await page.goto(`/mijloace-fixe/amortizare?luna=${month.slice(0, 7)}`);
  await expect(page.getByRole('heading', { name: 'Amortizarea lunii' })).toBeVisible();
  await page.waitForLoadState('networkidle');
  await page.screenshot({ path: `${shots}/m3-01-inainte.png`, fullPage: true });
  const generate = page.getByRole('button', { name: 'Generează ciorna' });
  if (await generate.isVisible()) {
    await generate.click();
    await expect(page.locator('.pill').filter({ hasText: 'Ciornă' })).toBeVisible();
  }
  const validate = page.getByRole('button', { name: 'Validează și contează' });
  if (await validate.isVisible()) {
    await expect(validate).toBeEnabled();
    await validate.click();
  }
  await expect(page.locator('.pill').filter({ hasText: 'Validat' })).toBeVisible();
  await expect(page.getByRole('cell', { name: '6811' }).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m3-01-validat.png`, fullPage: true });

  // C3: verificarea DEPRECIATION a lunii e indeplinita dupa validare.
  const headers = await apiHeaders(page);
  const years = (await (await page.request.get('/api/finance/periods', { headers })).json()) as { periods: { id: number; startDate: string }[] }[];
  const periods = years.flatMap((y) => y.periods);
  const period = periods.find((p) => p.startDate.startsWith(month.slice(0, 7)));
  expect(period, JSON.stringify(periods.map((p) => p.startDate))).toBeDefined();
  const run = await page.request.post(`/api/finance/periods/${String(period?.id)}/close-run`, { headers });
  expect(run.ok(), await run.text()).toBeTruthy();
  const steps = ((await run.json()) as { steps: { stepCode: string; outcome: number; summary: string }[] }).steps;
  const step = steps.find((s) => s.stepCode === 'DEPRECIATION');
  expect(step?.outcome, step?.summary).toBe(1);
  await page.goto('/finante/inchideri/luna');
  await page.waitForLoadState('networkidle');
  await page.screenshot({ path: `${shots}/c3-inchiderea-lunii.png`, fullPage: true });

  // m3-02: planul fisei si fisa de amortizare tiparibila.
  await page.goto(`/mijloace-fixe/fise?id=${String(assetId)}`);
  await page.getByRole('tab', { name: 'Plan de amortizare' }).click();
  await expect(page.getByRole('button', { name: 'Fișă PDF BOOK' })).toBeVisible();
  await page.screenshot({ path: `${shots}/m3-02-plan.png`, fullPage: true });
  const download = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Fișă PDF BOOK' }).click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(/^fisa-amortizare-.*-BOOK\.pdf$/);
  await file.saveAs(`${shots}/fisa-amortizare.pdf`);

  // Rapoartele M3: amortizarea lunii fata de luna anterioara si fisele amortizate complet.
  await page.goto('/mijloace-fixe/rapoarte?raport=depreciation-month');
  await expect(page.getByRole('tab', { name: 'Amortizarea lunii' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('tfoot')).toContainText('Total');
  await page.screenshot({ path: `${shots}/rapoarte-amortizarea-lunii.png`, fullPage: true });
  await page.getByRole('tab', { name: 'Amortizate complet' }).click();
  await page.screenshot({ path: `${shots}/rapoarte-amortizate-complet.png`, fullPage: true });

  // m3-03, m3-04 si m3-05.
  for (const [path, heading, shot] of [
    ['/mijloace-fixe/citiri', 'Citiri utilaje', 'm3-04-citiri'],
    ['/mijloace-fixe/contabil-fiscal', 'Contabil vs fiscal', 'm3-03-contabil-fiscal'],
    ['/mijloace-fixe/proiectie', 'Proiecția amortizării', 'm3-05-proiectie'],
  ] as const) {
    await page.goto(path);
    await expect(page.getByRole('heading', { name: heading })).toBeVisible();
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }
  await expect(page.locator('.kpi-row .kpi').first()).toBeVisible();
});

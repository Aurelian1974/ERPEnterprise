import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// Mijloace fixe M5 (pasul M5.7b, fluxurile criteriilor 02.15-M5-A1…A8): o fisa noua (intrarea si PIF-ul prin API), lipsa IMF-LIP neimputabila creata
// prin API si validata din ecranul „Iesiri” (nota cu valoarea neta de pe server), apoi registrul iesirilor, imputarile si istoricul fisei; ecranele
// m5-01…m5-05 si rapoartele M5 fotografiate pentru verificarea vizuala (test-results/fa-m5/*.png). Firma 1 a bazei E2E.
const company = 1;
const shots = 'test-results/fa-m5';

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
  const now = new Date();
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1)).toISOString().slice(0, 10);
}

interface Lookups {
  transactions: { id: number; code: string }[];
  locations: { id: number }[];
  employees: { id: number }[];
}

/** O fisa noua in grupa IT, intrata si pusa in functiune pe 15 ale lunii trecute; intoarce id-ul, numarul de inventar si nomenclatoarele. */
async function commissionedAsset(
  page: Page,
  name: string,
): Promise<{ id: number; inventoryNumber: string; lookups: Lookups; headers: Record<string, string> }> {
  const headers = await apiHeaders(page);
  const l = (await (await page.request.get('/api/fixed-assets/document-lookups', { headers })).json()) as Lookups;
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
        employeeNo: `E2E-M5-${suffix}`,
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
      sourceDocumentRef: 'PV E2E M5',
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
  return { id: line?.assetId ?? 0, inventoryNumber: asset.inventoryNumber, lookups: l, headers };
}

test('Lipsa neimputabilă validată din „Ieșiri” → registrul ieșirilor și istoricul fișei; ecranele M5 fotografiate', async ({ page }) => {
  const asset = await commissionedAsset(page, `Laptop E2E ${Date.now().toString(36).slice(-5)}`);
  const shortageTx = asset.lookups.transactions.find((x) => x.code === 'IMF-LIP');
  expect(shortageTx, JSON.stringify(asset.lookups.transactions.map((x) => x.code))).toBeDefined();

  // Lipsa IMF-LIP (până la M7 se creează manual), neimputabilă, cu data de azi.
  const today = new Date().toISOString().slice(0, 10);
  const created = await page.request.post('/api/fixed-assets/disposals', {
    headers: asset.headers,
    data: {
      transactionTypeId: shortageTx?.id,
      documentDate: today,
      reasonId: null,
      partnerId: null,
      notes: 'Lipsă E2E la inventar',
      lines: [{ assetId: asset.id, incomeAmount: null, sourceLineId: null }],
      members: null,
      charges: [{ assetId: asset.id, treatment: 2 }],
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  const disposal = (await created.json()) as { id: number };

  // m5-04: lipsa în ecranul „Ieșiri”, validată din ecran; nota arată valoarea netă adunată pe server.
  await page.goto(`/mijloace-fixe/iesiri?id=${String(disposal.id)}`);
  await expect(page.getByRole('heading', { name: 'Ieșiri', exact: true })).toBeVisible();
  await expect(page.getByText(asset.inventoryNumber).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m5-04-lipsa-ciorna.png`, fullPage: true });
  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(page.locator('h2 .pill').filter({ hasText: 'Validat' })).toBeVisible();
  await expect(page.getByText(/\d,\d{2}/).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m5-04-lipsa-validata.png`, fullPage: true });

  // m5-05: registrul ieșirilor cu fișa și totalul pe IMF-LIP; celelalte rapoarte M5.
  await page.goto('/mijloace-fixe/rapoarte?raport=disposals');
  await expect(page.getByRole('tab', { name: 'Registrul ieșirilor' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('cell', { name: new RegExp(asset.inventoryNumber) })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'IMF-LIP', exact: true })).toBeVisible();
  await page.screenshot({ path: `${shots}/m5-05-registru-iesiri.png`, fullPage: true });
  for (const [tab, shot] of [
    ['Rezultatul din cedări', 'rapoarte-cedari'],
    ['Imputări', 'rapoarte-imputari'],
    ['Materiale recuperate', 'rapoarte-materiale'],
  ] as const) {
    await page.getByRole('tab', { name: tab }).click();
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${shot}.png`, fullPage: true });
  }

  // Istoricul fișei: ieșirea apare cu tranzacția.
  await page.goto(`/mijloace-fixe/fise?id=${String(asset.id)}`);
  await page.getByRole('tab', { name: 'Istoric' }).click();
  // Ieșirea are în istoric un rând pe fiecare mișcare (brutul și amortizarea).
  await expect(page.getByRole('cell', { name: /IMF-LIP/ }).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/fisa-istoric.png`, fullPage: true });

  // m5-01 (factura FV-MF goală) și m5-03 (casarea nouă), pentru verificarea vizuală.
  await page.goto('/vanzari/facturi/nou?mf=1');
  await page.waitForLoadState('networkidle');
  await page.screenshot({ path: `${shots}/m5-01-factura-fv-mf.png`, fullPage: true });
  await page.goto('/mijloace-fixe/iesiri');
  await expect(page.getByRole('heading', { name: 'Ieșiri', exact: true })).toBeVisible();
  await page.screenshot({ path: `${shots}/m5-iesiri-lista.png`, fullPage: true });
  await page.getByRole('button', { name: '+ Casare' }).click();
  await page.waitForLoadState('networkidle');
  await page.screenshot({ path: `${shots}/m5-03-casare-noua.png`, fullPage: true });
});

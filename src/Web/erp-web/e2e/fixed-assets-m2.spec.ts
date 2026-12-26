import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// Mijloace fixe M2 (pasul M2.7g): o fisa noua (intrare MFI-PRD validata prin API), ecranele partii deschise si fotografiate pentru verificarea vizuala
// (test-results/fa-m2/*.png), eticheta PDF tiparita din fisa si jurnalul ei. Firma 1 a bazei E2E.
const company = 1;
const shots = 'test-results/fa-m2';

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

/** O fisa noua in grupa IT, prin intrarea MFI-PRD validata (fara PIF), cu locul si responsabilul primelor din nomenclatoare. */
async function newAsset(page: Page, name: string): Promise<{ readonly assetId: number; readonly intakeId: number }> {
  const headers = await apiHeaders(page);
  const lookups = await page.request.get('/api/fixed-assets/document-lookups', { headers });
  expect(lookups.ok(), await lookups.text()).toBeTruthy();
  const l = (await lookups.json()) as { transactions: { id: number; code: string }[]; locations: { id: number }[]; employees: { id: number }[] };
  const groups = (await (await page.request.get('/api/fixed-assets/groups', { headers })).json()) as { id: number; code: string }[];
  const transaction = l.transactions.find((x) => x.code === 'MFI-PRD');
  const group = groups.find((g) => g.code === 'IT');
  expect(transaction, JSON.stringify(l.transactions.map((x) => x.code))).toBeDefined();
  expect(group, JSON.stringify(groups.map((g) => g.code))).toBeDefined();
  expect(l.locations.length, 'locatii').toBeGreaterThan(0);
  // Grupele livrate cer responsabilul; baza E2E nu are angajati, deci testul isi creeaza unul.
  let employee = l.employees[0]?.id;
  if (employee === undefined) {
    const created = await page.request.post('/api/core/employees', {
      headers,
      data: {
        id: null,
        companyId: company,
        branchId: null,
        employeeNo: `E2E-MF-${Date.now().toString(36).slice(-5)}`,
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
  const today = new Date().toISOString().slice(0, 10);
  const created = await page.request.post('/api/fixed-assets/intakes', {
    headers,
    data: {
      id: null,
      transactionTypeId: transaction?.id,
      documentDate: today,
      accountingDate: null,
      partnerId: null,
      sourceDocumentRef: 'PV E2E',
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
          intakeValue: '6500',
          pieces: 1,
          locationId: l.locations[0]?.id,
          responsibleEmployeeId: employee,
          warrantyUntil: today,
        },
      ],
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  const draft = (await created.json()) as { id: number; rowVersion: string };
  const validated = await page.request.post(`/api/fixed-assets/intakes/${String(draft.id)}/validate`, {
    headers,
    data: { id: draft.id, rowVersion: draft.rowVersion },
  });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  const intake = (await (await page.request.get(`/api/fixed-assets/intakes/${String(draft.id)}`, { headers })).json()) as { lines: { assetId: number }[] };
  return { assetId: intake.lines[0]?.assetId ?? 0, intakeId: draft.id };
}

test('Ecranele M2 se deschid; fișa nouă apare în rapoarte și își tipărește eticheta cu jurnalul ei', async ({ page }) => {
  const name = `Laptop E2E ${Date.now().toString(36).slice(-5)}`;
  const { assetId, intakeId } = await newAsset(page, name);

  await page.goto(`/mijloace-fixe/fise?id=${String(assetId)}`);
  await expect(page.getByRole('heading', { name: 'Fișe mijloace fixe' })).toBeVisible();
  await expect(page.locator('.detail-card').getByText(name).first()).toBeVisible();
  await page.screenshot({ path: `${shots}/m2-01-02-fise.png`, fullPage: true });
  // UI-18 (R236): trecerea prin alt tab nu pierde ce s-a scris în fișă.
  const serial = page.locator('.detail-card').getByLabel(/^Serie de fabricație/);
  const savedSerial = await serial.inputValue();
  await serial.fill('SN-NESALVAT');
  await page.getByRole('tab', { name: 'Istoric' }).click();
  await expect(serial).toBeHidden();
  await page.getByRole('tab', { name: 'General' }).click();
  await expect(serial).toHaveValue('SN-NESALVAT');
  await serial.fill(savedSerial);
  for (const [tab, file] of [
    ['Regimuri', 'regimuri'],
    ['Date tehnice', 'date-tehnice'],
    ['Loc și responsabili', 'loc'],
    ['Istoric', 'istoric'],
  ] as const) {
    await page.getByRole('tab', { name: tab }).click();
    await page.screenshot({ path: `${shots}/m2-02-${file}.png`, fullPage: true });
  }

  await page.getByRole('tab', { name: 'Etichete' }).click();
  const download = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Etichetă PDF' }).click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(/^eticheta-MF-.*\.pdf$/);
  await file.saveAs(`${shots}/eticheta.pdf`);
  await expect(page.locator('.e-toast .e-toast-content').filter({ hasText: 'Eticheta a fost tipărită.' })).toBeVisible();
  await expect(
    page
      .getByRole('cell', { name: 'ET-40x20-QR' })
      .or(page.getByRole('cell', { name: 'ET-50x25' }))
      .first(),
  ).toBeVisible();
  await page.screenshot({ path: `${shots}/m2-02-etichete.png`, fullPage: true });

  await page.goto('/mijloace-fixe/rapoarte');
  await expect(page.getByRole('heading', { name: 'Rapoarte' })).toBeVisible();
  await expect(page.getByRole('link', { name: new RegExp(name) })).toBeVisible();
  await page.screenshot({ path: `${shots}/rapoarte-fara-pif.png`, fullPage: true });
  await page.getByRole('tab', { name: 'Garanții care expiră' }).click();
  await expect(page.getByRole('link', { name: new RegExp(name) })).toBeVisible();
  await page.screenshot({ path: `${shots}/rapoarte-garantii.png`, fullPage: true });
  await page.getByRole('tab', { name: 'Intrări în perioadă' }).click();
  await expect(page.locator('tfoot')).toContainText('Total');
  await page.screenshot({ path: `${shots}/rapoarte-intrari.png`, fullPage: true });

  for (const [path, heading, file] of [
    [`/mijloace-fixe/intrari?id=${String(intakeId)}`, 'Intrări', 'm2-04-intrari'],
    ['/mijloace-fixe/de-preluat', 'Imobilizări de preluat', 'm2-03-de-preluat'],
    ['/mijloace-fixe/investitii', 'Investiții în curs', 'm2-05-investitii'],
    ['/mijloace-fixe/pif', 'Puneri în funcțiune', 'm2-06-pif'],
    ['/mijloace-fixe/preluare-initiala', 'Preluare inițială', 'm2-07-preluare-initiala'],
  ] as const) {
    await page.goto(path);
    await expect(page.locator('.crumb').first()).toContainText(heading);
    await page.waitForLoadState('networkidle');
    await page.screenshot({ path: `${shots}/${file}.png`, fullPage: true });
  }
});

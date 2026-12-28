import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime, todayRo } from './helpers';
import { apiHeaders, company, costInvoice, payingAccounts, purchasingData, supplierDebts } from './purchasing-fixture';
import { ensureSalesSettings, newCustomer } from './sales-fixture';

// R192, R257, R258: contoarele, căutarea și totalurile listelor vin de pe server, din toate documentele. Baza E2E e comună, deci testele compară cu ce
// spune serverul înainte și după documentul creat de ele, nu cu numere fixe.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
});

/** Trimite cererea cu sesiunea paginii si intoarce raspunsul; un refuz pica testul cu textul lui. */
async function post<T>(page: Page, url: string, data: unknown): Promise<T> {
  const response = await page.request.post(url, { headers: await apiHeaders(page), data });
  expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
  const text = await response.text();
  return (text === '' ? undefined : JSON.parse(text)) as T;
}

/** Cate documente are o vedere, spuse de server. */
async function count(page: Page, url: string, view: number): Promise<number> {
  const response = await page.request.get(url, { headers: await apiHeaders(page) });
  expect(response.ok(), await response.text()).toBeTruthy();
  return ((await response.json()) as { view: number; count: number }[]).filter((c) => c.view === view).reduce((sum, c) => sum + c.count, 0);
}

const card = (page: Page, label: string) => page.locator('.kpi').filter({ has: page.locator('.kpi-label', { hasText: label }) });
const cardValue = (page: Page, label: string) => card(page, label).locator('.kpi-value');

test('Comenzi la furnizori: cartonașele, căutarea după furnizor și „Recepții de azi” arată ce numără serverul (R258)', async ({ page }) => {
  const counters = '/api/purchasing/orders/counters';
  const data = await purchasingData(page);
  // Regulile de aprobare implicite apar la prima citire a setărilor: baza demonstrativă nu trece prin evenimentul de firmă.
  const settings = await page.request.get('/api/purchasing/settings', { headers: await apiHeaders(page) });
  expect(settings.ok(), await settings.text()).toBeTruthy();
  const [open, toApprove] = [await count(page, counters, 9), await count(page, counters, 1)];
  const { id } = await post<{ id: number }>(page, '/api/purchasing/orders', {
    id: null,
    partnerId: data.supplier.id,
    docDate: todayRo(),
    currencyCode: 'RON',
    deliveryWarehouseId: data.warehouse,
    requestedDate: todayRo(),
    buyerUserId: null,
    paymentTermDays: null,
    advancePct: null,
    incoterm: null,
    incotermPlace: null,
    transportModeCode: null,
    supplierEmail: null,
    language: null,
    noteToSupplier: null,
    internalNote: null,
    transactionTypeId: null,
    lines: [
      {
        itemVariantId: data.variant,
        uomId: null,
        qty: '4',
        unitPrice: '25',
        discountPct: null,
        priceReason: null,
        vatRateId: null,
        costCenterId: null,
        projectId: null,
        schedules: null,
      },
    ],
    rowVersion: null,
  });
  const submitted = await post<{ status: number }>(page, `/api/purchasing/orders/${id}/submit`, {});
  expect(submitted.status, 'de aprobat').toBe(2);
  const detail = await page.request.get(`/api/purchasing/orders/${id}`, { headers: await apiHeaders(page) });
  const order = ((await detail.json()) as { header: { number: string; partnerName: string } }).header;

  // Autorul nu-și poate aproba comanda: ea e la „De aprobat”, cu valoarea ei, și în numărul celor deschise.
  await page.goto('/achizitii/comenzi');
  await expect(cardValue(page, 'De aprobat')).toHaveText(String(toApprove + 1));
  await expect(card(page, 'De aprobat')).toContainText('RON');
  await expect(page.getByText(open === 0 ? /^1 comandă deschisă/ : new RegExp(`^${open + 1} comenzi deschise`))).toBeVisible();

  // Căutarea se face pe server, în vederea aleasă, după începutul numelui furnizorului.
  await card(page, 'De aprobat').click();
  await expect(card(page, 'De aprobat')).toHaveAttribute('aria-pressed', 'true');
  const search = page.getByRole('searchbox', { name: 'Număr sau furnizor…' });
  await search.fill(order.partnerName.slice(0, -4).toLowerCase());
  await expect(page.locator('table.simple tbody tr')).toHaveCount(1);
  await expect(page.locator('table.simple tbody')).toContainText(order.number);
  await search.fill('nu-exista-aceasta-comanda');
  await expect(page.getByText('Nicio comandă în această vedere.')).toBeVisible();

  // Retrasă, iese din amândouă numerele.
  await post(page, `/api/purchasing/orders/${id}/withdraw`, { reason: 'Test E2E' });
  await page.reload();
  await expect(cardValue(page, 'De aprobat')).toHaveText(String(toApprove));
  await expect(
    page.getByText(open === 0 ? 'Nicio comandă deschisă.' : new RegExp(`^${open === 1 ? '1 comandă deschisă' : `${open} comenzi deschise`}`)),
  ).toBeVisible();

  await page.goto('/achizitii/receptii');
  await expect(cardValue(page, 'Așteptate azi și întârziate')).toHaveText(String(await count(page, counters, 8)));
});

test('Ordine de plată: vederile se filtrează pe server, iar fișa deschisă rămâne când vederea o cuprinde (R258)', async ({ page }) => {
  test.setTimeout(180_000);
  const data = await purchasingData(page);
  const { treasuryId } = await payingAccounts(page, data);
  const due = new Date(Date.parse(`${todayRo()}T00:00:00Z`) + 7 * 86_400_000).toISOString().slice(0, 10);
  await costInvoice(page, data, 100, due);
  // Factura ajunge in Decontari prin outbox (Erp.Worker), deci nu e acolo imediat dupa validare.
  await expect.poll(async () => (await supplierDebts(page, data, due)).length, { timeout: 90_000, intervals: [500, 1_000, 2_000] }).toBe(1);
  const [debt] = await supplierDebts(page, data, due);
  await post(page, '/api/finance/payment-orders/from-invoices', { treasuryAccountId: treasuryId, openItemIds: [debt?.openItemId], scheduleIds: [] });

  await page.goto('/finante/banca/ordine-de-plata');
  const list = page.getByRole('region', { name: 'Ordine de plată' });
  await list.getByLabel('Cont', { exact: true }).selectOption(String(treasuryId));
  const rows = list.locator('tbody tr');
  await expect(rows).toHaveCount(1);
  await expect(rows).toContainText('Ciornă');
  await rows.click();
  await expect(rows).toHaveAttribute('aria-selected', 'true');

  const answered = page.waitForResponse((r) => r.url().includes('/api/finance/payment-orders?') && r.url().includes('View=2') && r.ok());
  await list.getByRole('button', { name: 'Ciorne' }).click();
  await answered;
  await expect(rows).toHaveCount(1);
  await expect(rows).toHaveAttribute('aria-selected', 'true');
  await list.getByRole('button', { name: 'Neconfirmate' }).click();
  await expect(list.getByText('Niciun ordin de plată pentru filtrul ales.')).toBeVisible();
  await expect(list.getByText('Neconfirmate pe cont: 0,00')).toBeVisible();
});

test('Vânzări: cartonașele comenzilor și ale ofertelor arată ce numără serverul, iar un clic alege vederea (R258)', async ({ page }) => {
  await ensureSalesSettings(page);
  const data = await purchasingData(page);
  const customer = await newCustomer(page);
  const drafts = await count(page, '/api/sales/orders/counters', 4);
  await post(page, '/api/sales/orders', {
    id: null,
    transactionTypeId: null,
    docDate: todayRo(),
    partnerId: customer.id,
    deliveryPointId: null,
    salesAgentId: null,
    salesChannelId: null,
    customerOrderRef: null,
    customerOrderDate: null,
    currencyCode: 'RON',
    priceListId: null,
    paymentTermDays: null,
    paymentMethodId: null,
    shippingMethodId: null,
    incoterm: null,
    incotermPlace: null,
    warehouseId: data.warehouse,
    requestedDate: null,
    allowPartialDelivery: null,
    reservationPriority: null,
    advancePct: null,
    noteToCustomer: null,
    noteToWarehouse: null,
    internalNote: null,
    lines: [
      {
        lineNo: 1,
        kind: 1,
        itemVariantId: data.variant,
        uomId: null,
        qty: '2',
        description: null,
        unitPrice: '50',
        manualDiscountPct: '0',
        warehouseId: null,
        minShelfLifeDays: null,
        quoteLineId: null,
        schedules: null,
      },
    ],
    rowVersion: null,
  });

  await page.goto('/vanzari/comenzi');
  await expect(cardValue(page, 'Ciorne și importuri')).toHaveText(String(drafts + 1));
  await expect(card(page, 'Ciorne și importuri')).toContainText('RON');
  await card(page, 'Ciorne și importuri').click();
  await expect(page.locator('table.simple tbody tr').filter({ hasText: customer.name })).toBeVisible();

  await page.goto('/vanzari/oferte');
  for (const [label, view] of [
    ['De aprobat', 1],
    ['Expiră curând', 2],
    ['Fără răspuns', 3],
  ] as const) {
    await expect(cardValue(page, label)).toHaveText(String(await count(page, '/api/sales/quotes/counters', view)));
  }
});

test('Multivalută: Diferențe de curs și Reevaluare se deschid, iar cardurile scriu cifrele din răspunsul serverului', async ({ page }) => {
  // Totalurile pe mai multe rânduri decât arată ecranul sunt probate în integrarea SQL și în Vitest (R257): aici, că ecranul și serverul se înțeleg.
  const answered = page.waitForResponse((r) => r.url().includes('/api/finance/fx/differences') && r.ok());
  await page.goto('/finante/valuta/diferente');
  const differences = (await (await answered).json()) as { gainRon: string; lossRon: string; total: number };
  const money = (text: string) => Number(text).toLocaleString('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: 'always' });
  await expect(page.getByRole('heading', { level: 1, name: 'Diferențe de curs' })).toBeVisible();
  await expect(cardValue(page, 'Câștiguri realizate')).toHaveText(`${money(differences.gainRon)} RON`);
  await expect(cardValue(page, 'Pierderi realizate')).toHaveText(`${money(differences.lossRon)} RON`);
  await expect(card(page, 'Net').locator('.muted.small').last()).toHaveText(differences.total.toLocaleString('ro-RO'));
  await expect(page.getByRole('alert')).toHaveCount(0);
  await page.goto('/finante/valuta/reevaluare');
  await expect(page.getByRole('heading', { level: 1, name: 'Reevaluare valutară' })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveCount(0);
});

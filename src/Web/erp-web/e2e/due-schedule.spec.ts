import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime, todayRo } from './helpers';
import { apiHeaders, company, costInvoice, payingAccounts, purchasingData, supplierDebts, type PurchasingData } from './purchasing-fixture';
import { ensureSalesSettings, newCustomer } from './sales-fixture';

/** Factura ajunge in Decontari prin outbox (Erp.Worker), deci nu e acolo imediat dupa validare. */
const POSTED = { timeout: 90_000, intervals: [500, 1_000, 2_000] };

/** O zi de peste atatea zile, in primul interval al Scadentarului. */
const inDays = (days: number) => new Date(Date.parse(`${todayRo()}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10);

/** Autentificarea administratorului si firma testelor. */
async function openApp(page: Page) {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
}

/** Trimite cererea cu sesiunea paginii si intoarce raspunsul; un refuz pica testul cu textul lui. */
async function post<T>(page: Page, url: string, data: unknown): Promise<T> {
  const response = await page.request.post(url, { headers: await apiHeaders(page), data });
  expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
  return (await response.json()) as T;
}

/** Factura furnizorului intra in litigiu. */
async function dispute(page: Page, data: PurchasingData, openItemId: number) {
  const items = await page.request.get(`/api/finance/partners/${data.supplier.id}/open-items`, {
    headers: await apiHeaders(page),
    params: { onlyOpen: true, role: 2 },
  });
  const version = ((await items.json()) as { openItemId: number; rowVersion: string }[]).find((i) => i.openItemId === openItemId)?.rowVersion;
  await post(page, `/api/finance/open-items/${openItemId}/dispute`, { openItemId, isDisputed: true, note: 'Marfă neconformă', rowVersion: version });
}

/** O factura de 100 de lei plus TVA a furnizorului, ajunsa in Decontari si pusa in litigiu; `debt` o reciteste (nimic dupa ce s-a stins). */
async function disputedInvoice(page: Page, data: PurchasingData, due: string) {
  const { supplierDocNo } = await costInvoice(page, data, 100, due);
  const debt = async () => (await supplierDebts(page, data, due))[0];
  await expect.poll(async () => (await debt()) !== undefined, POSTED).toBe(true);
  const item = await debt();
  const openItemId = item?.openItemId ?? 0;
  await dispute(page, data, openItemId);
  return { supplierDocNo, debt, openItemId, rest: Math.abs(Number(item?.openAmount)).toFixed(2) };
}

/** Raspunsul la urmatoarea confirmare a browserului; intrebarile puse raman in lista. */
function confirmations(page: Page) {
  const asked: string[] = [];
  const answer = (accept: boolean) =>
    page.once('dialog', (dialog) => {
      asked.push(dialog.message());
      void (accept ? dialog.accept() : dialog.dismiss());
    });
  return { asked, answer };
}

test('Scadențar: factura pusă pe un ordin de plată în ciornă se vede marcată și nu mai poate fi plătită a doua oară (R245)', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page);

  const headers = await apiHeaders(page);
  const data = await purchasingData(page);
  const { treasuryId } = await payingAccounts(page, data);
  const due = inDays(7);
  await costInvoice(page, data, 100, due);

  // Furnizorul e creat de test, deci are numai factura asta; in Scadentar ea are numarul intern, nu pe al furnizorului.
  const read = async () => (await supplierDebts(page, data, due))[0];
  await expect.poll(async () => (await read())?.isOnDraftOrder, POSTED).toBe(false);
  const item = await read();

  await page.goto('/finante/decontari/scadentar');
  await page.getByRole('button', { name: 'Calendar', exact: true }).click();
  const [, month, day] = due.split('-');
  await page
    .locator('.due-calendar')
    .getByRole('button', { name: `${day}.${month}` })
    .click();
  const row = page
    .locator('aside')
    .getByRole('row')
    .filter({ hasText: item?.documentNo ?? 'fara numar' });
  const tick = row.getByRole('checkbox');
  const createOrders = page.getByRole('button', { name: 'Creează OP-uri (1 facturi)' });
  const pay = (treasuryAccountId: number) =>
    page.request.post('/api/finance/payment-orders/from-invoices', {
      headers,
      data: { treasuryAccountId, openItemIds: [item?.openItemId], scheduleIds: [] },
    });

  // Un coleg o pune primul pe un ordin, cat e bifata aici: refuzul se vede, desi factura iese dintre cele alese.
  await tick.check();
  await page.locator('aside').getByLabel('Cont').selectOption(String(treasuryId));
  const first = await pay(treasuryId);
  expect(first.ok(), await first.text()).toBeTruthy();
  const [orderId] = (await first.json()) as number[];
  await createOrders.click();
  await expect(page.locator('aside').getByRole('alert')).toContainText('este deja pe un ordin de plată în ciornă');
  await expect(row).toContainText('pe ordin de plată în ciornă');
  await expect(tick).toBeDisabled();
  await expect(tick).not.toBeChecked();
  await expect(createOrders).toHaveCount(0);

  // Dupa stergerea ciornei, factura se poate plati din ecran.
  const order = (await (await page.request.get(`/api/finance/payment-orders/${orderId}`, { headers })).json()) as { rowVersion: string };
  const removed = await page.request.post(`/api/finance/payment-orders/${orderId}/delete`, { headers, data: { rowVersion: order.rowVersion } });
  expect(removed.ok(), await removed.text()).toBeTruthy();
  await page.reload();
  await page.getByRole('button', { name: 'Calendar', exact: true }).click();
  await page
    .locator('.due-calendar')
    .getByRole('button', { name: `${day}.${month}` })
    .click();
  await tick.check();
  await page.locator('aside').getByLabel('Cont').selectOption(String(treasuryId));
  await createOrders.click();

  // Ordinul e in ciorna: factura ramane scadenta, dar marcata, iar bifa nu se mai poate pune.
  await expect(page.getByText('1 ordine de plată ciornă create.')).toBeVisible();
  await expect(row).toContainText('pe ordin de plată în ciornă');
  await expect(tick).toBeDisabled();
  await expect(tick).not.toBeChecked();
  expect((await pay(treasuryId)).ok()).toBeFalsy();
});

test('Extras de cont: „OP nou” plătește factura aleasă, iar pe cea aflată pe un ordin în ciornă o refuză cu motiv (R245)', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page);

  const headers = await apiHeaders(page);
  const data = await purchasingData(page);
  const { treasuryId, ourIban, supplierIban } = await payingAccounts(page, data);
  const [onDraftDue, freeDue] = [inDays(5), inDays(6)];
  const written = await costInvoice(page, data, 100, onDraftDue);
  const chosen = await costInvoice(page, data, 100, freeDue);
  const debt = async (due: string) => (await supplierDebts(page, data, due))[0];
  await expect.poll(async () => (await debt(onDraftDue)) !== undefined && (await debt(freeDue)) !== undefined, POSTED).toBe(true);
  const [onDraft, free] = [await debt(onDraftDue), await debt(freeDue)];
  const drafted = await page.request.post('/api/finance/payment-orders/from-invoices', {
    headers,
    data: { treasuryAccountId: treasuryId, openItemIds: [onDraft?.openItemId], scheduleIds: [] },
  });
  expect(drafted.ok(), await drafted.text()).toBeTruthy();

  // Plata facuta direct din internet banking, gasita pe extras: 50 de lei catre furnizor.
  const imported = await page.request.post('/api/finance/bank-statements/import', {
    headers,
    data: { treasuryAccountId: treasuryId, fileName: 'extras-e2e.xml', contentBase64: Buffer.from(statement(ourIban, supplierIban)).toString('base64') },
  });
  expect(imported.ok(), await imported.text()).toBeTruthy();

  await page.goto(`/finante/banca/extras-de-cont?cont=${treasuryId}`);
  const panel = page.locator('.bank-line');
  await panel.getByRole('button', { name: 'OP nou' }).click();
  const invoice = panel.getByRole('combobox', { name: 'Factura plătită' });
  // Lista si recunoasterea numarului scris merg dupa numarul furnizorului, cel din extras: el ajunge pe partida prin evenimentul facturii.
  await expect(invoice.locator(`option[value="OI:${free?.openItemId ?? 0}"]`)).toContainText(chosen.supplierDocNo);
  const number = panel.getByLabel('Numărul facturii, dacă nu e încă înregistrată');
  await number.fill(written.supplierDocNo);
  await panel.getByRole('button', { name: 'Creează OP-ul' }).click();
  await expect(panel.getByRole('alert')).toContainText('ciornă');
  await expect(number).toHaveValue(written.supplierDocNo);

  await invoice.selectOption(`OI:${free?.openItemId ?? 0}`);
  await panel.getByRole('button', { name: 'Creează OP-ul' }).click();
  await expect(page.getByText('OP-ul a fost creat, validat și confirmat pe linie.').first()).toBeVisible();
  await expect(panel.getByRole('button', { name: 'Creează OP-ul' })).toHaveCount(0);
  const orders = await page.request.get('/api/finance/payment-orders', { headers, params: { treasuryAccountId: treasuryId } });
  expect(await orders.text()).toContain(`Plata fact. ${chosen.supplierDocNo}`);

  // Plata a stins factura aleasa, nu pe cea mai veche.
  await expect.poll(async () => Number((await debt(freeDue))?.openAmount), POSTED).toBe(Number(free?.openAmount) - 50);
  expect(Number((await debt(onDraftDue))?.openAmount)).toBe(Number(onDraft?.openAmount));
});

test('Ordine de plată: factura în litigiu se plătește numai după confirmare, iar confirmarea refuzată lasă ordinul în ciornă (R245)', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page);

  const headers = await apiHeaders(page);
  const data = await purchasingData(page);
  const { treasuryId } = await payingAccounts(page, data);
  const due = inDays(8);
  const { supplierDocNo } = await costInvoice(page, data, 100, due);
  const debt = async () => (await supplierDebts(page, data, due))[0];
  await expect.poll(async () => (await debt()) !== undefined, POSTED).toBe(true);
  const item = await debt();
  const drafted = await page.request.post('/api/finance/payment-orders/from-invoices', {
    headers,
    data: { treasuryAccountId: treasuryId, openItemIds: [item?.openItemId], scheduleIds: [] },
  });
  expect(drafted.ok(), await drafted.text()).toBeTruthy();

  // Factura intra in litigiu dupa ce ordinul a fost pregatit.
  await dispute(page, data, item?.openItemId ?? 0);

  await page.goto('/finante/banca/ordine-de-plata');
  await page.getByRole('combobox', { name: 'Cont', exact: true }).selectOption(String(treasuryId));
  const sheet = page.locator('.bank-line');
  // Linia ordinului numeste factura cu numarul scris de furnizor, nu cu referinta ei interna.
  await expect(sheet.getByRole('cell', { name: supplierDocNo, exact: true })).toBeVisible();
  const validate = sheet.getByRole('button', { name: 'Validează', exact: true });

  const { asked, answer } = confirmations(page);
  answer(false);
  await validate.click();
  await expect(page.getByText('este în litigiu').first()).toBeVisible();
  await expect(sheet.getByRole('heading', { level: 2 })).toContainText('Ciornă');
  expect(Number((await debt())?.openAmount)).toBe(Number(item?.openAmount));

  answer(true);
  await validate.click();
  await expect(page.getByText('OP-ul a fost validat.').first()).toBeVisible();
  await expect(sheet.getByRole('heading', { level: 2 })).toContainText('Neconfirmat');
  await expect(validate).toHaveCount(0);
  expect(asked).toHaveLength(2);
  expect(asked[1]).toContain('Confirmarea intră în jurnalul de audit.');
  await expect.poll(async () => (await debt()) === undefined, POSTED).toBe(true);
});

test('Document de casă: factura în litigiu se plătește numai după confirmare, iar confirmarea refuzată lasă dispoziția în ciornă (R245)', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page);
  const data = await purchasingData(page);
  const invoice = await disputedInvoice(page, data, inDays(9));

  // O casa noua, cu casierul testului si 500 de lei in ea.
  const headers = await apiHeaders(page);
  const me = (await (await page.request.get('/api/core/me', { headers })).json()) as { userId: number };
  const desk = await post<{ id: number }>(page, '/api/finance/treasury-accounts', {
    id: null,
    kind: 2,
    code: `E2EC-${Date.now().toString(36).toUpperCase()}`,
    name: 'Casa E2E',
    branchId: null,
    currencyCode: 'RON',
    companyBankAccountId: null,
    glAccountCode: null,
    responsibleUserId: null,
    receiptSeriesId: null,
    cashInSeriesId: null,
    cashOutSeriesId: null,
    maxClosingBalance: null,
    closeMode: 1,
    openingDate: null,
    isActive: true,
    cashiers: [{ userId: me.userId, canValidate: true, validFrom: null, validTo: null }],
    rowVersion: null,
  });
  const cashDocument = (body: object) =>
    post<{ id: number; rowVersion: string }>(page, '/api/finance/cash-documents', {
      id: null,
      treasuryAccountId: desk.id,
      documentDate: todayRo(),
      partnerId: null,
      employeeId: null,
      personName: null,
      personIdDocument: null,
      description: null,
      openingAmount: null,
      lines: [],
      rowVersion: null,
      ...body,
    });
  const opening = await cashDocument({ kind: 4, openingAmount: '500.00' });
  await post(page, `/api/finance/cash-documents/${opening.id}/validate`, { id: opening.id, rowVersion: opening.rowVersion, confirmWarnings: false });
  const types = (await (await page.request.get('/api/finance/operation-types', { headers })).json()) as { id: number; code: string }[];
  const payment = await cashDocument({
    kind: 3,
    partnerId: data.supplier.id,
    lines: [
      {
        operationTypeId: types.find((o) => o.code === 'PLATA-FURNIZOR')?.id,
        amount: invoice.rest,
        counterTreasuryAccountId: null,
        settlementRef: `OI:${invoice.openItemId}`,
        costCenterId: null,
        projectId: null,
        note: null,
        glAccountCode: null,
      },
    ],
  });

  await page.goto(`/finante/trezorerie/casa/document?id=${payment.id}`);
  const settled = page.getByRole('combobox', { name: 'Factură indicată' });
  await expect(settled.locator('option:checked')).toContainText(invoice.supplierDocNo);
  const validate = page.getByRole('button', { name: /^Validează/ });
  const { asked, answer } = confirmations(page);
  answer(false);
  await validate.click();
  await expect(page.getByRole('alert').filter({ hasText: 'este în litigiu' }).first()).toBeVisible();
  await expect(page.getByRole('heading', { level: 2, name: /Ciornă/ })).toBeVisible();
  expect(Math.abs(Number((await invoice.debt())?.openAmount)).toFixed(2)).toBe(invoice.rest);

  answer(true);
  await validate.click();
  await expect(page.getByText(/^Documentul E2EDP.* a fost validat\./).first()).toBeVisible();
  await expect(validate).toHaveCount(0);
  expect(asked).toHaveLength(2);
  expect(asked[1]).toContain('Confirmarea intră în jurnalul de audit.');
  await expect.poll(async () => (await invoice.debt()) === undefined, POSTED).toBe(true);
});

test('Efecte comerciale: girul care plătește o factură în litigiu cere confirmare, iar confirmarea refuzată lasă efectul în portofoliu (R245)', async ({
  page,
}) => {
  test.setTimeout(180_000);
  await openApp(page);
  await ensureSalesSettings(page);
  const customer = await newCustomer(page);
  const data = await purchasingData(page);
  const invoice = await disputedInvoice(page, data, inDays(10));
  const number = Date.now().toString().slice(-8);
  const paper = await post<{ id: number }>(page, '/api/finance/commercial-papers', {
    partnerId: customer.id,
    direction: 1,
    kind: 1,
    series: 'E2E',
    number,
    issuerBank: null,
    issuerAccount: null,
    amount: invoice.rest,
    currencyCode: 'RON',
    issueDate: todayRo(),
    maturityDate: inDays(30),
    note: null,
    invoiceIds: [],
  });
  const status = async () => {
    const read = await page.request.get(`/api/finance/commercial-papers/${paper.id}`, { headers: await apiHeaders(page) });
    return ((await read.json()) as { status: number }).status;
  };

  await page.goto('/finante/decontari/efecte');
  await page
    .getByRole('row')
    .filter({ hasText: `E2E ${number}` })
    .click();
  const sheet = page.locator('aside.cash-side');
  await expect(sheet.getByRole('heading', { level: 2 })).toContainText(number);
  // Primele rezultate ajung dupa afisarea campului si refac lista: se asteapta, altfel inchid lista abia deschisa.
  const firstResults = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/core/partners');
  await sheet.getByRole('button', { name: 'Girează' }).click();
  await (await firstResults).finished();
  await page.locator('#f-supplierId').locator('xpath=ancestor::span[contains(@class,"e-ddl")]').click();
  const popup = page.locator('#f-supplierId_popup');
  await expect(popup.locator('input.e-input-filter')).toBeFocused();
  await page.keyboard.type(data.supplier.fiscalCode, { delay: 30 });
  await popup.locator('li[role="option"]', { hasText: data.supplier.fiscalCode }).click();
  await expect(popup).toBeHidden();
  const chosen = sheet.getByRole('checkbox', { name: new RegExp(`^${invoice.supplierDocNo} `) });
  await chosen.check();

  const endorse = sheet.getByRole('button', { name: 'Confirmă girul' });
  const { asked, answer } = confirmations(page);
  answer(false);
  await endorse.click();
  await expect(sheet.getByRole('alert')).toContainText('este în litigiu');
  await expect(chosen).toBeChecked();
  // 1 = in portofoliu, 5 = girat.
  expect(await status()).toBe(1);
  expect(Math.abs(Number((await invoice.debt())?.openAmount)).toFixed(2)).toBe(invoice.rest);

  answer(true);
  await endorse.click();
  await expect(page.getByText('Starea efectului a fost schimbată.').first()).toBeVisible();
  expect(asked).toHaveLength(2);
  expect(asked[1]).toContain('Confirmarea intră în jurnalul de audit.');
  expect(await status()).toBe(5);
  await expect.poll(async () => (await invoice.debt()) === undefined, POSTED).toBe(true);
});

/** Un extras camt.053 cu o singura plata de 50 de lei, facuta azi. */
function statement(ourIban: string, supplierIban: string): string {
  const day = todayRo();
  const balance = (code: string, amount: string) =>
    `<Bal><Tp><CdOrPrtry><Cd>${code}</Cd></CdOrPrtry></Tp><Amt Ccy="RON">${amount}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>${day}</Dt></Dt></Bal>`;
  const reference = `E2E${Date.now().toString(36).toUpperCase()}`;
  return `<?xml version="1.0" encoding="UTF-8"?>
<Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02"><BkToCstmrStmt>
<GrpHdr><MsgId>MSG-1</MsgId><CreDtTm>${day}T23:00:00</CreDtTm></GrpHdr>
<Stmt><Id>STMT-1</Id><ElctrncSeqNb>1</ElctrncSeqNb><CreDtTm>${day}T23:00:00</CreDtTm>
<FrToDt><FrDtTm>${day}T00:00:00</FrDtTm><ToDtTm>${day}T23:59:59</ToDtTm></FrToDt>
<Acct><Id><IBAN>${ourIban}</IBAN></Id><Ccy>RON</Ccy></Acct>
${balance('OPBD', '1000.00')}${balance('CLBD', '950.00')}
<Ntry><NtryRef>${reference}</NtryRef><Amt Ccy="RON">50.00</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts>
<BookgDt><Dt>${day}</Dt></BookgDt><ValDt><Dt>${day}</Dt></ValDt><AcctSvcrRef>${reference}</AcctSvcrRef>
<BkTxCd><Domn><Cd>PMNT</Cd><Fmly><Cd>ICDT</Cd><SubFmlyCd>ESCT</SubFmlyCd></Fmly></Domn></BkTxCd>
<NtryDtls><TxDtls><Refs><EndToEndId>NOTPROVIDED</EndToEndId></Refs>
<RltdPties><Cdtr><Nm>Furnizor E2E</Nm></Cdtr><CdtrAcct><Id><IBAN>${supplierIban}</IBAN></Id></CdtrAcct></RltdPties>
<RmtInf><Ustrd>Plata din internet banking</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>
</Stmt></BkToCstmrStmt></Document>`;
}

import { expect, type Page } from '@playwright/test';
import { newFiscalCode, newIban, todayRo } from './helpers';

/** Firma pe care lucreaza testele Achizitiilor (prima firma a bazei de dezvoltare). */
export const company = 1;

/** Datele unui test de Achizitii, create prin API cu sesiunea paginii: nu depind de datele demonstrative ale bazei de dezvoltare. */
export interface PurchasingData {
  readonly supplier: { readonly id: number; readonly fiscalCode: string };
  readonly warehouse: number;
  readonly variant: number;
  readonly itemCode: string;
}

/** Antetele cererilor API: tokenul antiforgery si firma. */
export async function apiHeaders(page: Page): Promise<Record<string, string>> {
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

/** Gestiunea depozit „E2E-ACH” a firmei (activa, evaluata la cost, in prima locatie activa), creata la prima rulare. */
async function warehouse(page: Page, headers: Record<string, string>): Promise<number> {
  const code = 'E2E-ACH';
  const found = await page.request.get(`/api/inventory/warehouses?Search=${code}`, { headers });
  expect(found.ok(), await found.text()).toBeTruthy();
  const page1 = (await found.json()) as { warehouses: { id: number; code: string }[]; lookups: { locations: { id: number }[] } };
  const existing = page1.warehouses.find((w) => w.code === code);
  if (existing !== undefined) {
    return existing.id;
  }
  const location = page1.lookups.locations[0]?.id ?? null;
  const created = await page.request.post('/api/inventory/warehouses', {
    headers,
    data: {
      id: null,
      code,
      name: 'Depozit E2E Achiziții',
      locationId: location,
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
  return ((await created.json()) as { id: number }).id;
}

/**
 * Seriile implicite pe anul curent, create daca lipsesc: documentele de Achizitii (comanda, NIR, factura de furnizor, retur, costuri adaugate, DVI), ordinul de
 * plata si dispozitia de plata.
 */
async function series(page: Page, headers: Record<string, string>) {
  const year = Number(todayRo().slice(0, 4));
  const listed = await page.request.get(`/api/core/companies/${company}/number-series?year=${year}`, { headers });
  expect(listed.ok(), await listed.text()).toBeTruthy();
  const existing = (await listed.json()) as { documentTypeCode: string; branchId: number | null; isDefault: boolean; closedAt: string | null }[];
  const needed = [
    ['Purchasing.PurchaseOrder', 'E2ECF', false],
    ['Purchasing.GoodsReceipt', 'E2ENIR', false],
    ['Purchasing.SupplierInvoice', 'E2EFF', false],
    ['Purchasing.SupplierCreditNote', 'E2EFS', false],
    ['Purchasing.SupplierReturn', 'E2ERT', true],
    ['Inventory.LandedCost', 'E2ECA', false],
    ['Purchasing.ImportCustomsDeclaration', 'E2EDVI', false],
    ['Finance.PaymentOrder', 'E2EOP', false],
    ['Finance.Payment', 'E2EDP', false],
  ] as const;
  for (const [documentTypeCode, prefix, isFiscal] of needed) {
    if (existing.some((s) => s.documentTypeCode === documentTypeCode && s.branchId === null && s.isDefault && s.closedAt === null)) {
      continue;
    }
    const created = await page.request.post(`/api/core/companies/${company}/number-series`, {
      headers,
      data: {
        id: null,
        companyId: company,
        branchId: null,
        documentTypeCode,
        prefix,
        year,
        nextNumber: 1,
        padding: 6,
        isFiscal,
        isDefault: true,
        autoRollover: true,
        rowVersion: null,
      },
    });
    expect(created.ok(), await created.text()).toBeTruthy();
  }
}

/** Un articol nou (setul de UM 1, cota 1), stocabil sau serviciu; intoarce varianta, codul si UM-ul lui de baza. */
export async function newItem(
  page: Page,
  name: string,
  stockable = true,
): Promise<{ readonly variant: number; readonly itemCode: string; readonly baseUomId: number }> {
  const headers = await apiHeaders(page);
  const item = await page.request.post('/api/core/items', {
    headers,
    data: {
      id: null,
      code: null,
      name,
      itemType: stockable ? 1 : 6,
      uomSetId: 1,
      defaultVatRateId: 1,
      itemGroupId: null,
      pricePrecision: null,
      quantityPrecision: null,
      isStockable: stockable,
      cnCode: null,
      depositItemId: null,
      netWeightKg: null,
      grossWeightKg: null,
      volumeM3: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(item.ok(), await item.text()).toBeTruthy();
  const itemId = ((await item.json()) as { id: number }).id;
  const detail = await page.request.get(`/api/core/items/${itemId}`, { headers });
  expect(detail.ok(), await detail.text()).toBeTruthy();
  const { code: itemCode, baseUomId } = (await detail.json()) as { code: string; baseUomId: number };
  const variants = await page.request.get(`/api/core/items/${itemId}/variants`, { headers });
  expect(variants.ok(), await variants.text()).toBeTruthy();
  return { variant: ((await variants.json()) as { variants: { id: number }[] }).variants[0]?.id ?? 0, itemCode, baseUomId };
}

/** Un furnizor nou (persoana juridica platitoare de TVA) si un articol stocabil nou (setul de UM 1, cota 1), plus gestiunea si seriile E2E. */
export async function purchasingData(page: Page): Promise<PurchasingData> {
  const headers = await apiHeaders(page);
  await series(page, headers);
  const stamp = Date.now().toString(36).toUpperCase();
  const fiscalCode = newFiscalCode();
  const partner = await page.request.post('/api/core/partners', {
    headers,
    data: {
      id: null,
      code: null,
      name: `Furnizor E2E ${stamp} SRL`,
      partnerType: 1,
      fiscalCode,
      isCustomer: false,
      isSupplier: true,
      partnerGroupId: null,
      vatPayer: true,
      vatOnCollection: false,
      anafInactive: false,
      tradeRegisterNo: null,
      address: 'Str. Fabricii 2',
      city: 'Cluj-Napoca',
      countyCode: 'CJ',
      countryCode: 'RO',
      postalCode: null,
      phone: null,
      email: null,
      intraGroupCompanyId: null,
      isActive: true,
      rowVersion: null,
    },
  });
  expect(partner.ok(), await partner.text()).toBeTruthy();
  const supplierId = ((await partner.json()) as { id: number }).id;

  const item = await newItem(page, `Lanternă E2E ${stamp}`);
  return { supplier: { id: supplierId, fiscalCode }, warehouse: await warehouse(page, headers), ...item };
}

/** Un NIR manual in ciorna, prin API; intoarce Id-ul. */
export async function draftReceipt(page: Page, data: PurchasingData, qty: number, price: number) {
  const headers = await apiHeaders(page);
  const today = todayRo();
  const created = await page.request.post('/api/purchasing/receipts', {
    headers,
    data: {
      id: null,
      transactionTypeId: null,
      partnerId: data.supplier.id,
      depotId: null,
      warehouseId: data.warehouse,
      receiptDate: today,
      currencyCode: 'RON',
      docKind: 1,
      supplierDocNo: `E2E ${Date.now()}`,
      supplierDocDate: today,
      notes: null,
      rowVersion: null,
      lines: [
        {
          id: null,
          itemVariantId: data.variant,
          uomId: null,
          countedQty: String(qty),
          refusedQty: null,
          unitPrice: String(price),
          discountPct: null,
          vatRateId: null,
          costCenterId: null,
          projectId: null,
          closeSourceRemainder: false,
          overToleranceReason: null,
          notes: null,
          tracking: null,
        },
      ],
    },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  return ((await created.json()) as { id: number }).id;
}

/** Un NIR manual validat, prin API; intoarce Id-ul si liniile (UM-ul, valoarea si TVA-ul in lei). */
export async function validatedReceipt(page: Page, data: PurchasingData, qty: number, price: number) {
  const headers = await apiHeaders(page);
  const id = await draftReceipt(page, data, qty, price);
  const validated = await page.request.post(`/api/purchasing/receipts/${id}/validate`, { headers });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  const detail = await page.request.get(`/api/purchasing/receipts/${id}`, { headers });
  const lines = ((await detail.json()) as { lines: { uomId: number; netAmountRon: string; vatAmountRon: string }[] }).lines;
  return { id, lines };
}

/** O factura din NIR (FF-NIR) cu aceeasi cantitate (in UM de baza) pe fiecare linie a lui, validata, prin API; intoarce Id-ul. */
export async function invoiceFromReceipt(page: Page, receiptId: number, qty: number): Promise<number> {
  const headers = await apiHeaders(page);
  const today = todayRo();
  const listed = await page.request.get('/api/core/document-generation/transactions?DocumentType=Purchasing.SupplierInvoice', { headers });
  expect(listed.ok(), await listed.text()).toBeTruthy();
  const transactions = (await listed.json()) as { id: number; code: string }[];
  const transaction = transactions.find((x) => x.code === 'FF-NIR');
  expect(transaction, 'tranzacția FF-NIR').toBeDefined();
  const receipt = await page.request.get(`/api/purchasing/receipts/${receiptId}`, { headers });
  expect(receipt.ok(), await receipt.text()).toBeTruthy();
  const lines = ((await receipt.json()) as { lines: { id: number }[] }).lines;
  const generated = await page.request.post('/api/purchasing/invoices/generate', {
    headers,
    data: {
      transactionTypeId: transaction?.id,
      picks: lines.map((l) => ({
        sourceDocumentType: 'Purchasing.GoodsReceipt',
        sourceDocumentId: receiptId,
        sourceLineId: l.id,
        qty: String(qty),
        amount: null,
        amountRon: null,
      })),
      header: {
        supplierDocNo: `FF ${Date.now().toString(36).toUpperCase()}`,
        documentDate: today,
        receivedDate: null,
        accountingDate: null,
        eInvoiceStatus: 4,
        eInvoiceIndexNo: null,
        supplierTotalAmount: null,
        dueDate: null,
        costCenterId: null,
        projectId: null,
        notes: null,
      },
    },
  });
  expect(generated.ok(), await generated.text()).toBeTruthy();
  const id = ((await generated.json()) as { id: number }).id;
  const validated = await page.request.post(`/api/purchasing/invoices/${id}/validate`, { headers, data: {} });
  expect(validated.ok(), await validated.text()).toBeTruthy();
  return id;
}

/**
 * Factura sosita inaintea marfii (validata, cu articolul testului) si NIR-ul facut din ea (NIR-FF), validat, prin API; intoarce Id-urile lor si numarul NIR-ului. NIR-ul
 * propune chiar cantitatea facturii.
 */
export async function invoiceBeforeReceipt(
  page: Page,
  data: PurchasingData,
  qty: number,
  price: number,
): Promise<{ invoiceId: number; receiptId: number; receiptNumber: string }> {
  const headers = await apiHeaders(page);
  const today = todayRo();
  const get = async <T>(url: string): Promise<T> => {
    const response = await page.request.get(url, { headers });
    expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
    return (await response.json()) as T;
  };
  const send = async <T>(url: string, body: unknown): Promise<T> => {
    const response = await page.request.post(url, { headers, data: body });
    expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
    return (await response.json()) as T;
  };
  const { id: invoiceId } = await send<{ id: number }>('/api/purchasing/invoices', {
    id: null,
    transactionTypeId: null,
    partnerId: data.supplier.id,
    currencyCode: 'RON',
    header: {
      supplierDocNo: `FI ${Date.now().toString(36).toUpperCase()}`,
      documentDate: today,
      receivedDate: null,
      accountingDate: null,
      eInvoiceStatus: 4,
      eInvoiceIndexNo: null,
      supplierTotalAmount: null,
      dueDate: null,
      costCenterId: null,
      projectId: null,
      notes: null,
    },
    lines: [
      {
        id: null,
        itemVariantId: data.variant,
        uomId: null,
        qty: String(qty),
        unitPrice: String(price),
        discountPct: null,
        vatRateId: null,
        vatOperationType: null,
        deductiblePct: null,
        costCenterId: null,
        projectId: null,
        notes: null,
        splits: null,
        nonStockAssetKind: null,
      },
    ],
    vat: null,
    rowVersion: null,
  });
  await send(`/api/purchasing/invoices/${invoiceId}/validate`, {});
  const { lines } = await get<{ lines: { id: number; qtyBase: string }[] }>(`/api/purchasing/invoices/${invoiceId}`);
  const transactions = await get<{ id: number; code: string }[]>('/api/core/document-generation/transactions?DocumentType=Purchasing.GoodsReceipt');
  const transaction = transactions.find((x) => x.code === 'NIR-FF');
  expect(transaction, 'tranzacția NIR-FF').toBeDefined();
  const receipts = await send<{ id: number }[]>('/api/purchasing/receipts/generate', {
    transactionTypeId: transaction?.id,
    picks: lines.map((l) => ({
      sourceDocumentType: 'Purchasing.SupplierInvoice',
      sourceDocumentId: invoiceId,
      sourceLineId: l.id,
      qty: l.qtyBase,
      amount: null,
      amountRon: null,
    })),
    receiptDate: null,
    warehouseId: data.warehouse,
  });
  const receiptId = receipts[0]?.id ?? 0;
  const { number: receiptNumber } = await send<{ number: string }>(`/api/purchasing/receipts/${receiptId}/validate`, {});
  return { invoiceId, receiptId, receiptNumber };
}

/** O factura in ciorna cu o singura linie, pe un articol de serviciu nou, prin API; `kind` 1 = linia e de mijloc fix (imobilizare de preluat). */
async function serviceInvoiceDraft(page: Page, data: PurchasingData, name: string, qty: number, price: number, kind: number | null, dueDate: string | null) {
  const headers = await apiHeaders(page);
  const stamp = Date.now().toString(36).toUpperCase();
  const today = todayRo();
  const send = async (url: string, body: unknown) => {
    const response = await page.request.post(url, { headers, data: body });
    expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
    return (await response.json()) as { id: number };
  };
  const item = await send('/api/core/items', {
    id: null,
    code: null,
    name: `${name} E2E ${stamp}`,
    itemType: 6,
    uomSetId: 1,
    defaultVatRateId: 1,
    itemGroupId: null,
    pricePrecision: null,
    quantityPrecision: null,
    isStockable: false,
    cnCode: null,
    depositItemId: null,
    netWeightKg: null,
    grossWeightKg: null,
    volumeM3: null,
    isActive: true,
    rowVersion: null,
  });
  const variants = await page.request.get(`/api/core/items/${item.id}/variants`, { headers });
  const variant = ((await variants.json()) as { variants: { id: number; code: string }[] }).variants[0];
  const supplierDocNo = `TR ${stamp}`;
  const { id } = await send('/api/purchasing/invoices', {
    id: null,
    transactionTypeId: null,
    partnerId: data.supplier.id,
    currencyCode: 'RON',
    header: {
      supplierDocNo,
      documentDate: today,
      receivedDate: null,
      accountingDate: null,
      eInvoiceStatus: 4,
      eInvoiceIndexNo: null,
      supplierTotalAmount: null,
      dueDate,
      costCenterId: null,
      projectId: null,
      notes: null,
    },
    lines: [
      {
        id: null,
        itemVariantId: variant?.id ?? 0,
        uomId: null,
        qty: String(qty),
        unitPrice: String(price),
        discountPct: null,
        vatRateId: null,
        vatOperationType: null,
        deductiblePct: null,
        costCenterId: null,
        projectId: null,
        notes: null,
        splits: null,
        nonStockAssetKind: kind,
      },
    ],
    vat: null,
    rowVersion: null,
  });
  return { id, supplierDocNo, itemCode: variant?.code ?? '', headers, send };
}

/**
 * O factura validata de transport, cu o singura linie de cost de achizitie (articol de serviciu), prin API; intoarce documentul furnizorului.
 * Fara scadenta ceruta, serverul o ia din conditiile furnizorului.
 */
export async function costInvoice(
  page: Page,
  data: PurchasingData,
  amount: number,
  dueDate: string | null = null,
): Promise<{ id: number; supplierDocNo: string }> {
  const { id, supplierDocNo, headers, send } = await serviceInvoiceDraft(page, data, 'Transport', 1, amount, null, dueDate);
  const detail = await page.request.get(`/api/purchasing/invoices/${id}`, { headers });
  const lineId = ((await detail.json()) as { lines: { id: number }[] }).lines[0]?.id ?? 0;
  await send(`/api/purchasing/invoices/${id}/lines/${lineId}/kind`, { invoiceId: id, lineId, lineKind: 3 });
  await send(`/api/purchasing/invoices/${id}/validate`, {});
  return { id, supplierDocNo };
}

/** O factura validata cu o linie de mijloc fix, fara NIR (coada „Imobilizari de preluat”), prin API; intoarce Id-ul si codul articolului. */
export async function assetInvoice(page: Page, data: PurchasingData, qty: number, price: number): Promise<{ id: number; itemCode: string }> {
  const { id, itemCode, send } = await serviceInvoiceDraft(page, data, 'Compresor', qty, price, 1, null);
  await send(`/api/purchasing/invoices/${id}/validate`, {});
  return { id, itemCode };
}

/**
 * Declaratia vamala in ciorna a unei facturi de import validate, prin API: un furnizor din China si un articol cu cod NC8 (o linie de 1.000 lei, factura in lei, deci
 * cursul vamal e 1). Taxa vamala e 0, codul neavand rata in tabelul de taxe. Intoarce Id-ul declaratiei.
 */
export async function draftCustomsDeclaration(page: Page): Promise<number> {
  const headers = await apiHeaders(page);
  await series(page, headers);
  const stamp = Date.now().toString(36).toUpperCase();
  const today = todayRo();
  const send = async (url: string, body: unknown) => {
    const response = await page.request.post(url, { headers, data: body });
    expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
    return (await response.json()) as { id: number };
  };
  const supplier = await send('/api/core/partners', {
    id: null,
    code: null,
    name: `Ningbo E2E ${stamp} Co.`,
    partnerType: 3,
    fiscalCode: `CN${stamp}`,
    isCustomer: false,
    isSupplier: true,
    partnerGroupId: null,
    vatPayer: true,
    vatOnCollection: false,
    anafInactive: false,
    tradeRegisterNo: null,
    address: 'Port Rd 1',
    city: 'Ningbo',
    countyCode: null,
    countryCode: 'CN',
    postalCode: null,
    phone: null,
    email: null,
    intraGroupCompanyId: null,
    isActive: true,
    rowVersion: null,
  });
  const item = await send('/api/core/items', {
    id: null,
    code: null,
    name: `Bandă adezivă E2E ${stamp}`,
    itemType: 1,
    uomSetId: 1,
    defaultVatRateId: 1,
    itemGroupId: null,
    pricePrecision: null,
    quantityPrecision: null,
    isStockable: true,
    cnCode: '39191080',
    depositItemId: null,
    netWeightKg: '1',
    grossWeightKg: '1',
    volumeM3: null,
    isActive: true,
    rowVersion: null,
  });
  const variants = await page.request.get(`/api/core/items/${item.id}/variants`, { headers });
  const variant = ((await variants.json()) as { variants: { id: number }[] }).variants[0]?.id ?? 0;
  const invoice = await send('/api/purchasing/invoices', {
    id: null,
    transactionTypeId: null,
    partnerId: supplier.id,
    currencyCode: 'RON',
    header: {
      supplierDocNo: `NB ${stamp}`,
      documentDate: today,
      receivedDate: null,
      accountingDate: null,
      eInvoiceStatus: 4,
      eInvoiceIndexNo: null,
      supplierTotalAmount: null,
      dueDate: null,
      costCenterId: null,
      projectId: null,
      notes: null,
    },
    lines: [
      {
        id: null,
        itemVariantId: variant,
        uomId: null,
        qty: '10',
        unitPrice: '100',
        discountPct: null,
        vatRateId: null,
        vatOperationType: null,
        deductiblePct: null,
        costCenterId: null,
        projectId: null,
        notes: null,
        splits: null,
        nonStockAssetKind: null,
      },
    ],
    vat: null,
    rowVersion: null,
  });
  await send(`/api/purchasing/invoices/${invoice.id}/validate`, {});
  const declaration = await send('/api/purchasing/customs-declarations/generate', {
    invoiceId: invoice.id,
    mrn: `26RO${stamp}`.padEnd(18, '0'),
    declarationDate: today,
    customsExchangeRate: '1',
    vatPaymentMode: 1,
    brokerPartnerId: null,
    customsOfficeCode: null,
    preferenceCode: null,
    proofOfOriginType: null,
    proofOfOriginNo: null,
  });
  return declaration.id;
}

/** Contul bancar al furnizorului si un cont de trezorerie al nostru, din care se plateste. */
export async function payingAccounts(page: Page, data: PurchasingData): Promise<{ treasuryId: number; ourIban: string; supplierIban: string }> {
  const headers = await apiHeaders(page);
  const send = async (url: string, body: unknown) => {
    const response = await page.request.post(url, { headers, data: body });
    expect(response.ok(), `${url}: ${await response.text()}`).toBeTruthy();
    return (await response.json()) as { id: number };
  };
  const supplierIban = newIban('BTRL');
  const ourIban = newIban('RNCB');
  const account = { bankName: 'Banca E2E', currency: 'RON', isDefault: true, isActive: true, rowVersion: null, id: null };
  await send(`/api/core/partners/${data.supplier.id}/bank-accounts`, { ...account, partnerId: data.supplier.id, iban: supplierIban });
  const ours = await send(`/api/core/companies/${company}/bank-accounts`, { ...account, companyId: company, iban: ourIban, isDefault: false });
  const treasury = await send('/api/finance/treasury-accounts', {
    id: null,
    kind: 1,
    code: `E2E-${Date.now().toString(36).toUpperCase()}`,
    name: 'Cont E2E',
    branchId: null,
    currencyCode: 'RON',
    companyBankAccountId: ours.id,
    glAccountCode: null,
    responsibleUserId: null,
    receiptSeriesId: null,
    cashInSeriesId: null,
    cashOutSeriesId: null,
    maxClosingBalance: null,
    closeMode: 1,
    openingDate: null,
    isActive: true,
    cashiers: null,
    rowVersion: null,
  });
  return { treasuryId: treasury.id, ourIban, supplierIban };
}

/** O partida deschisa a furnizorului, cum o vede Decontari. */
export interface SupplierDebt {
  readonly openItemId: number;
  readonly partnerId: number;
  readonly documentNo: string;
  readonly openAmount: string;
  readonly isOnDraftOrder: boolean;
}

/** Datoriile furnizorului creat de test, scadente in ziua data; facturile ajung in Decontari prin outbox (Erp.Worker), deci nu imediat dupa validare. */
export async function supplierDebts(page: Page, data: PurchasingData, due: string): Promise<SupplierDebt[]> {
  const response = await page.request.get('/api/finance/due-schedule/items', {
    headers: await apiHeaders(page),
    params: { role: 2, day: due, overdue: false },
  });
  expect(response.ok(), await response.text()).toBeTruthy();
  return ((await response.json()) as SupplierDebt[]).filter((i) => i.partnerId === data.supplier.id);
}

import { decimalOf } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { isEmailAddress } from '../components/forms';
import { t } from '../i18n';
import type { components } from '../api/schema';
import { typedNumber } from '../format/typedNumber';

export type PurchaseSettings = components['schemas']['PurchaseSettingsDto'];
export type SavePurchaseSettings = components['schemas']['SavePurchaseSettings'];

/** Adresa furnizorului pe comandă și pe cererea de ofertă are cel mult 200 de caractere (EmailRules din Achiziții), nu 254 ca în restul sistemului. */
export const SUPPLIER_EMAIL_MAX = 200;
/** Adresa scrisă pentru un furnizor e greșită; câmpul gol nu e: înseamnă adresa din condițiile lui sau din fișă. */
export const wrongSupplierEmail = (text: string) => text.trim() !== '' && !isEmailAddress(text.trim(), SUPPLIER_EMAIL_MAX);

export const purchasingKeys = {
  settings: ['purchasing', 'settings'] as const,
  itemSettings: (itemId: number) => ['purchasing', 'item-settings', itemId] as const,
};

/** Configurare › Achizitii (02.04, A1 3.7; a1-06). */
export function usePurchaseSettings() {
  return useQuery({
    queryKey: purchasingKeys.settings,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/settings', { signal })),
  });
}

export async function savePurchaseSettings(body: SavePurchaseSettings) {
  return unwrap(await api.PUT('/api/purchasing/settings', { body }));
}

export type ItemPurchaseSettings = components['schemas']['ItemPurchaseSettingsDto'];

/** Marcajul de achizitie al articolului (A5 regula 3, A6 4.3): felul liniei propus pe factura pentru un serviciu nestocabil. */
export function useItemPurchaseSettings(itemId: number, enabled: boolean) {
  return useQuery({
    queryKey: purchasingKeys.itemSettings(itemId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/items/{itemId}/purchase-settings', { params: { path: { itemId } }, signal })),
    enabled,
  });
}

export async function saveItemPurchaseSettings(itemId: number, invoiceLineKind: number | null, rowVersion: string | null) {
  return unwrap(
    await api.PUT('/api/purchasing/items/{itemId}/purchase-settings', {
      params: { path: { itemId } },
      body: { itemId, invoiceLineKind, rowVersion },
    }),
  );
}

/** Formularul setarilor: valorile numerice se tin ca text (format romanesc) pana la trimitere. */
export interface SettingsDraft {
  readonly allowInvoiceWithReceipt: boolean;
  readonly receiptTolerancePct: string;
  readonly underDeliveryAutoClosePct: string;
  readonly requiresOrder: number;
  readonly requiresOrderAboveAmount: string;
  readonly blindReceipt: boolean;
  readonly receiptDateRule: number;
  readonly priceVarianceTolerancePct: string;
  readonly priceVarianceToleranceAmount: string;
  readonly qtyVarianceTolerancePct: string;
  readonly eInvoiceAutoMatch: boolean;
  readonly eInvoiceAutoLearn: boolean;
  readonly eInvoiceAutoDraft: boolean;
  readonly defaultReceiptWarehouseId: number | null;
  readonly orderPdfTemplateId: number | null;
  readonly orderConfirmationRequired: boolean;
  readonly orderConfirmationReminderDays: string;
  readonly overdueReminderDays: string;
  readonly orderReapprovalTolerancePct: string;
  readonly orderSendMode: number;
  readonly receiveServicesOnReceipt: boolean;
  /** Grupul „Necesar și oferte” (A2 3.6). */
  readonly needReviewDays: string;
  readonly rfqRequiredAboveRon: string;
  readonly minQuotesAboveRon: string;
  readonly minQuotesCount: string;
  readonly rfqResponseDays: string;
  readonly quoteComparisonBasis: number;
  readonly quoteWeightPrice: string;
  readonly quoteWeightLeadTime: string;
  readonly quoteWeightPaymentTerm: string;
  readonly quoteWeightRating: string;
  readonly approvalReminderHours: string;
  /** Articolul de serviciu „Transport” al comenzilor din ofertă (CF-OF); gol = transportul rămâne notat pe comandă. */
  readonly freightItem: { readonly id: number; readonly label: string } | undefined;
  /** Setările facturilor (A5 3.5), păstrate neschimbate de formularul A1–A4. */
  readonly invoiceSettings: InvoiceSettings;
  readonly rowVersion: string;
}

export type InvoiceSettings = Pick<
  PurchaseSettings,
  | 'invoiceApprovalWithoutOrderAboveRon'
  | 'paymentBlockOnDifferences'
  | 'domesticEInvoiceRequired'
  | 'vatRoundingToleranceRon'
  | 'goodsInTransitReclass'
  | 'inboxAssignment'
  | 'registrationDeadlineDays'
  | 'importCostRate'
  | 'intraEuCostRate'
  | 'waitForCostsOnImportReceipt'
  | 'viesCheckOnInvoice'
  | 'defaultCustomsBrokerId'
  | 'landedCostAutoValidateBelowRon'
>;

/** Câmpurile întregi ale grupului „Necesar și oferte”, cu limitele serverului (A2 3.6). */
export const NEED_INTEGER_LIMITS = {
  needReviewDays: [1, 365],
  minQuotesCount: [1, 20],
  rfqResponseDays: [1, 60],
  approvalReminderHours: [1, 720],
} as const;
export const QUOTE_WEIGHT_KEYS = ['quoteWeightPrice', 'quoteWeightLeadTime', 'quoteWeightPaymentTerm', 'quoteWeightRating'] as const;

/** Numar nenegativ din text romanesc („0,50”) sau invariant („0.50”); gol, invalid sau ambiguu → NaN. */
export function parseDecimal(text: string): number {
  const value = typedNumber(text);
  return value >= 0 ? value : Number.NaN;
}

/** Text scris într-un câmp opțional care nu e un număr nenegativ clar („2,”, „4x”, „-1”, „1.500”): se corectează, nu se ia drept câmp gol. */
export const invalidOptional = (text: string) => text.trim() !== '' && Number.isNaN(parseDecimal(text));

export const decimalText = (value: number | string) => String(value).replace('.', ',');

export function draftOfSettings(s: PurchaseSettings): SettingsDraft {
  return {
    allowInvoiceWithReceipt: s.allowInvoiceWithReceipt,
    receiptTolerancePct: decimalText(s.receiptTolerancePct),
    underDeliveryAutoClosePct: decimalText(s.underDeliveryAutoClosePct),
    requiresOrder: s.requiresOrder,
    requiresOrderAboveAmount: s.requiresOrderAboveAmount === null ? '' : decimalText(s.requiresOrderAboveAmount),
    blindReceipt: s.blindReceipt,
    receiptDateRule: s.receiptDateRule,
    priceVarianceTolerancePct: decimalText(s.priceVarianceTolerancePct),
    priceVarianceToleranceAmount: decimalText(s.priceVarianceToleranceAmount),
    qtyVarianceTolerancePct: decimalText(s.qtyVarianceTolerancePct),
    eInvoiceAutoMatch: s.eInvoiceAutoMatch,
    eInvoiceAutoLearn: s.eInvoiceAutoLearn,
    eInvoiceAutoDraft: s.eInvoiceAutoDraft,
    defaultReceiptWarehouseId: s.defaultReceiptWarehouseId,
    orderPdfTemplateId: s.orderPdfTemplateId,
    rowVersion: s.rowVersion,
    orderConfirmationRequired: s.orderConfirmationRequired,
    orderConfirmationReminderDays: String(s.orderConfirmationReminderDays),
    overdueReminderDays: String(s.overdueReminderDays),
    orderReapprovalTolerancePct: decimalText(s.orderReapprovalTolerancePct),
    orderSendMode: s.orderSendMode,
    receiveServicesOnReceipt: s.receiveServicesOnReceipt,
    needReviewDays: String(s.needReviewDays),
    rfqRequiredAboveRon: decimalText(s.rfqRequiredAboveRon),
    minQuotesAboveRon: decimalText(s.minQuotesAboveRon),
    minQuotesCount: String(s.minQuotesCount),
    rfqResponseDays: String(s.rfqResponseDays),
    quoteComparisonBasis: s.quoteComparisonBasis,
    quoteWeightPrice: String(s.quoteWeightPrice),
    quoteWeightLeadTime: String(s.quoteWeightLeadTime),
    quoteWeightPaymentTerm: String(s.quoteWeightPaymentTerm),
    quoteWeightRating: String(s.quoteWeightRating),
    approvalReminderHours: String(s.approvalReminderHours),
    freightItem:
      s.freightItemVariantId === null || s.freightItemVariantId === undefined || s.freightItemVariantId <= 0
        ? undefined
        : { id: s.freightItemVariantId, label: s.freightItemLabel ?? '' },
    invoiceSettings: {
      invoiceApprovalWithoutOrderAboveRon: s.invoiceApprovalWithoutOrderAboveRon,
      paymentBlockOnDifferences: s.paymentBlockOnDifferences,
      domesticEInvoiceRequired: s.domesticEInvoiceRequired,
      vatRoundingToleranceRon: s.vatRoundingToleranceRon,
      goodsInTransitReclass: s.goodsInTransitReclass,
      inboxAssignment: s.inboxAssignment,
      registrationDeadlineDays: s.registrationDeadlineDays,
      importCostRate: s.importCostRate,
      intraEuCostRate: s.intraEuCostRate,
      waitForCostsOnImportReceipt: s.waitForCostsOnImportReceipt,
      viesCheckOnInvoice: s.viesCheckOnInvoice,
      defaultCustomsBrokerId: s.defaultCustomsBrokerId ?? null,
      landedCostAutoValidateBelowRon: s.landedCostAutoValidateBelowRon,
    },
  };
}

export type SettingsErrors = Partial<Record<keyof SettingsDraft, 'invalid' | 'range' | 'weights'>>;

/** Erorile de camp ale formularului, inainte de trimitere: procentele 0–100, sumele ≥ 0; cheia = numele campului. */
export function settingsErrors(d: SettingsDraft): SettingsErrors {
  const errors: SettingsErrors = {};
  for (const key of ['receiptTolerancePct', 'underDeliveryAutoClosePct', 'priceVarianceTolerancePct', 'qtyVarianceTolerancePct'] as const) {
    const value = parseDecimal(d[key]);
    if (Number.isNaN(value)) errors[key] = 'invalid';
    else if (value > 100) errors[key] = 'range';
  }
  const reapproval = parseDecimal(d.orderReapprovalTolerancePct);
  if (Number.isNaN(reapproval)) errors.orderReapprovalTolerancePct = 'invalid';
  else if (reapproval > 100) errors.orderReapprovalTolerancePct = 'range';
  for (const key of ['orderConfirmationReminderDays', 'overdueReminderDays'] as const) {
    const days = parseDecimal(d[key]);
    if (Number.isNaN(days) || !Number.isInteger(days) || days > 255) errors[key] = 'invalid';
  }
  if (Number.isNaN(parseDecimal(d.priceVarianceToleranceAmount))) errors.priceVarianceToleranceAmount = 'invalid';
  if (d.requiresOrderAboveAmount.trim() !== '' && Number.isNaN(parseDecimal(d.requiresOrderAboveAmount))) errors.requiresOrderAboveAmount = 'invalid';
  for (const key of Object.keys(NEED_INTEGER_LIMITS) as (keyof typeof NEED_INTEGER_LIMITS)[]) {
    const [min, max] = NEED_INTEGER_LIMITS[key];
    const value = parseDecimal(d[key]);
    if (Number.isNaN(value) || !Number.isInteger(value) || value < min || value > max) errors[key] = 'invalid';
  }
  for (const key of ['rfqRequiredAboveRon', 'minQuotesAboveRon'] as const) if (Number.isNaN(parseDecimal(d[key]))) errors[key] = 'invalid';
  const weights = QUOTE_WEIGHT_KEYS.map((key) => parseDecimal(d[key]));
  QUOTE_WEIGHT_KEYS.forEach((key, i) => {
    if (!Number.isInteger(weights[i]) || (weights[i] ?? 0) > 100) errors[key] = 'invalid';
  });
  if (QUOTE_WEIGHT_KEYS.every((key) => errors[key] === undefined) && weights.reduce((a, b) => a + b, 0) !== 100) errors.quoteWeightPrice = 'weights';
  return errors;
}

export function toSaveSettings(d: SettingsDraft): SavePurchaseSettings {
  return {
    allowInvoiceWithReceipt: d.allowInvoiceWithReceipt,
    receiptTolerancePct: decimalOf(parseDecimal(d.receiptTolerancePct)),
    underDeliveryAutoClosePct: decimalOf(parseDecimal(d.underDeliveryAutoClosePct)),
    requiresOrder: d.requiresOrder,
    requiresOrderAboveAmount: d.requiresOrderAboveAmount.trim() === '' ? null : decimalOf(parseDecimal(d.requiresOrderAboveAmount)),
    blindReceipt: d.blindReceipt,
    receiptDateRule: d.receiptDateRule,
    priceVarianceTolerancePct: decimalOf(parseDecimal(d.priceVarianceTolerancePct)),
    priceVarianceToleranceAmount: decimalOf(parseDecimal(d.priceVarianceToleranceAmount)),
    qtyVarianceTolerancePct: decimalOf(parseDecimal(d.qtyVarianceTolerancePct)),
    eInvoiceAutoMatch: d.eInvoiceAutoMatch,
    eInvoiceAutoLearn: d.eInvoiceAutoLearn,
    eInvoiceAutoDraft: d.eInvoiceAutoDraft,
    defaultReceiptWarehouseId: d.defaultReceiptWarehouseId,
    orderPdfTemplateId: d.orderPdfTemplateId,
    rowVersion: d.rowVersion,
    orderConfirmationRequired: d.orderConfirmationRequired,
    orderConfirmationReminderDays: parseDecimal(d.orderConfirmationReminderDays),
    overdueReminderDays: parseDecimal(d.overdueReminderDays),
    orderReapprovalTolerancePct: decimalOf(parseDecimal(d.orderReapprovalTolerancePct)),
    orderSendMode: d.orderSendMode,
    receiveServicesOnReceipt: d.receiveServicesOnReceipt,
    ...d.invoiceSettings,
    needReviewDays: parseDecimal(d.needReviewDays),
    rfqRequiredAboveRon: decimalOf(parseDecimal(d.rfqRequiredAboveRon)),
    minQuotesAboveRon: decimalOf(parseDecimal(d.minQuotesAboveRon)),
    minQuotesCount: parseDecimal(d.minQuotesCount),
    rfqResponseDays: parseDecimal(d.rfqResponseDays),
    quoteComparisonBasis: d.quoteComparisonBasis,
    quoteWeightPrice: parseDecimal(d.quoteWeightPrice),
    quoteWeightLeadTime: parseDecimal(d.quoteWeightLeadTime),
    quoteWeightPaymentTerm: parseDecimal(d.quoteWeightPaymentTerm),
    quoteWeightRating: parseDecimal(d.quoteWeightRating),
    approvalReminderHours: parseDecimal(d.approvalReminderHours),
    // 0 șterge articolul de transport (null ar păstra valoarea de pe server).
    freightItemVariantId: d.freightItem?.id ?? 0,
  };
}

export const problemText = (error: unknown): string => (error instanceof Error ? error.message : t('app.loadError'));

import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import { t } from '../i18n';
import type { components } from '../api/schema';

export type PurchaseSettings = components['schemas']['PurchaseSettingsDto'];
export type SavePurchaseSettings = components['schemas']['SavePurchaseSettings'];

export const purchasingKeys = {
  settings: ['purchasing', 'settings'] as const,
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
  /** Setările facturilor (A5 3.5), păstrate neschimbate de formularul A1–A4. */
  readonly invoiceSettings: InvoiceSettings;
  readonly rowVersion: string;
}

export type InvoiceSettings = Pick<PurchaseSettings, 'invoiceApprovalWithoutOrderAboveRon' | 'paymentBlockOnDifferences' | 'domesticEInvoiceRequired'
  | 'vatRoundingToleranceRon' | 'goodsInTransitReclass' | 'inboxAssignment' | 'registrationDeadlineDays' | 'importCostRate' | 'intraEuCostRate'
  | 'waitForCostsOnImportReceipt' | 'viesCheckOnInvoice' | 'defaultCustomsBrokerId' | 'landedCostAutoValidateBelowRon' | 'needReviewDays' | 'rfqRequiredAboveRon'
  | 'minQuotesAboveRon' | 'minQuotesCount' | 'rfqResponseDays' | 'quoteComparisonBasis' | 'quoteWeightPrice' | 'quoteWeightLeadTime' | 'quoteWeightPaymentTerm'
  | 'quoteWeightRating' | 'approvalReminderHours'>;

/** Numar din text romanesc („0,50”) sau invariant („0.50”); gol sau invalid → NaN. */
export function parseDecimal(text: string): number {
  const value = text.trim().replace(',', '.');
  return value === '' || !/^\d+(\.\d+)?$/.test(value) ? Number.NaN : Number(value);
}

export const decimalText = (value: number) => String(value).replace('.', ',');

export function draftOfSettings(s: PurchaseSettings): SettingsDraft {
  return {
    allowInvoiceWithReceipt: s.allowInvoiceWithReceipt, receiptTolerancePct: decimalText(s.receiptTolerancePct),
    underDeliveryAutoClosePct: decimalText(s.underDeliveryAutoClosePct), requiresOrder: s.requiresOrder,
    requiresOrderAboveAmount: s.requiresOrderAboveAmount === null ? '' : decimalText(s.requiresOrderAboveAmount), blindReceipt: s.blindReceipt,
    receiptDateRule: s.receiptDateRule, priceVarianceTolerancePct: decimalText(s.priceVarianceTolerancePct),
    priceVarianceToleranceAmount: decimalText(s.priceVarianceToleranceAmount), qtyVarianceTolerancePct: decimalText(s.qtyVarianceTolerancePct),
    eInvoiceAutoMatch: s.eInvoiceAutoMatch, eInvoiceAutoLearn: s.eInvoiceAutoLearn, eInvoiceAutoDraft: s.eInvoiceAutoDraft,
    defaultReceiptWarehouseId: s.defaultReceiptWarehouseId, orderPdfTemplateId: s.orderPdfTemplateId, rowVersion: s.rowVersion,
    orderConfirmationRequired: s.orderConfirmationRequired, orderConfirmationReminderDays: String(s.orderConfirmationReminderDays),
    overdueReminderDays: String(s.overdueReminderDays), orderReapprovalTolerancePct: decimalText(s.orderReapprovalTolerancePct),
    orderSendMode: s.orderSendMode, receiveServicesOnReceipt: s.receiveServicesOnReceipt,
    invoiceSettings: {
      invoiceApprovalWithoutOrderAboveRon: s.invoiceApprovalWithoutOrderAboveRon, paymentBlockOnDifferences: s.paymentBlockOnDifferences,
      domesticEInvoiceRequired: s.domesticEInvoiceRequired, vatRoundingToleranceRon: s.vatRoundingToleranceRon, goodsInTransitReclass: s.goodsInTransitReclass,
      inboxAssignment: s.inboxAssignment, registrationDeadlineDays: s.registrationDeadlineDays, importCostRate: s.importCostRate,
      intraEuCostRate: s.intraEuCostRate, waitForCostsOnImportReceipt: s.waitForCostsOnImportReceipt, viesCheckOnInvoice: s.viesCheckOnInvoice,
      defaultCustomsBrokerId: s.defaultCustomsBrokerId ?? null, landedCostAutoValidateBelowRon: s.landedCostAutoValidateBelowRon,
      // Setarile A2 (necesar si oferte, 3.6), pastrate neschimbate pana la grupul lor din formular.
      needReviewDays: s.needReviewDays, rfqRequiredAboveRon: s.rfqRequiredAboveRon, minQuotesAboveRon: s.minQuotesAboveRon, minQuotesCount: s.minQuotesCount,
      rfqResponseDays: s.rfqResponseDays, quoteComparisonBasis: s.quoteComparisonBasis, quoteWeightPrice: s.quoteWeightPrice,
      quoteWeightLeadTime: s.quoteWeightLeadTime, quoteWeightPaymentTerm: s.quoteWeightPaymentTerm, quoteWeightRating: s.quoteWeightRating,
      approvalReminderHours: s.approvalReminderHours,
    },
  };
}

export type SettingsErrors = Partial<Record<keyof SettingsDraft, 'invalid' | 'range'>>;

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
  return errors;
}

export function toSaveSettings(d: SettingsDraft): SavePurchaseSettings {
  return {
    allowInvoiceWithReceipt: d.allowInvoiceWithReceipt, receiptTolerancePct: parseDecimal(d.receiptTolerancePct),
    underDeliveryAutoClosePct: parseDecimal(d.underDeliveryAutoClosePct), requiresOrder: d.requiresOrder as SavePurchaseSettings['requiresOrder'],
    requiresOrderAboveAmount: d.requiresOrderAboveAmount.trim() === '' ? null : parseDecimal(d.requiresOrderAboveAmount), blindReceipt: d.blindReceipt,
    receiptDateRule: d.receiptDateRule, priceVarianceTolerancePct: parseDecimal(d.priceVarianceTolerancePct),
    priceVarianceToleranceAmount: parseDecimal(d.priceVarianceToleranceAmount), qtyVarianceTolerancePct: parseDecimal(d.qtyVarianceTolerancePct),
    eInvoiceAutoMatch: d.eInvoiceAutoMatch, eInvoiceAutoLearn: d.eInvoiceAutoLearn, eInvoiceAutoDraft: d.eInvoiceAutoDraft,
    defaultReceiptWarehouseId: d.defaultReceiptWarehouseId, orderPdfTemplateId: d.orderPdfTemplateId, rowVersion: d.rowVersion,
    orderConfirmationRequired: d.orderConfirmationRequired, orderConfirmationReminderDays: parseDecimal(d.orderConfirmationReminderDays),
    overdueReminderDays: parseDecimal(d.overdueReminderDays), orderReapprovalTolerancePct: parseDecimal(d.orderReapprovalTolerancePct),
    orderSendMode: d.orderSendMode, receiveServicesOnReceipt: d.receiveServicesOnReceipt, ...d.invoiceSettings,
  };
}

export const problemText = (error: unknown): string => {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : t('app.loadError');
  const fields = Object.values(error.fieldErrors).flat();
  return fields.length > 0 ? [...new Set(fields)].join(' · ') : error.message;
};

import { t } from '../i18n';

const notInSpv = 'FIN_OPEN_ITEM_NOT_IN_SPV_UNCONFIRMED';
const disputed = 'FIN_OPEN_ITEM_DISPUTED_UNCONFIRMED';
const anafInactive = 'FIN_PAYMENT_ORDER_ANAF_INACTIVE_UNCONFIRMED';

/** Avertizarile unei plati pe o factura indicata (F3 3.8, 4.2): neprimita in SPV sau in litigiu; aceleasi pe orice document care o stinge. */
export const invoiceWarnings = (): Readonly<Record<string, string>> => ({ [notInSpv]: t('cash.confirmWarning'), [disputed]: t('cash.confirmWarning') });

/** Avertizarile unui document de casa: ale facturilor lui si limita legala de numerar (F1). */
export const cashWarnings = (): Readonly<Record<string, string>> => ({ ...invoiceWarnings(), FIN_CASH_LIMIT_WARNING_UNCONFIRMED: t('cash.confirmWarning') });

/** Avertizarile unui ordin de plata: ale facturilor lui si furnizorul inactiv la ANAF (F2 3.6 regula 4). */
export const orderWarnings = (): Readonly<Record<string, string>> => ({ ...invoiceWarnings(), [anafInactive]: t('order.confirmAnaf') });

/** Ce s-a confirmat, in forma ceruta de validarea unui ordin de plata. */
export const orderConfirmations = (confirmed: ReadonlySet<string>) => ({
  confirmAnafInactive: confirmed.has(anafInactive),
  confirmWarnings: confirmed.has(notInSpv) || confirmed.has(disputed),
});

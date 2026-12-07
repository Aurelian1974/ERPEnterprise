import { useState } from 'react';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { t, type TextKey } from '../i18n';
import { ExceptionKind, REASON_PRICE_EXCEPTION, discountsApi, isBlocked, useOrderPricing, useQuotePricing, type OrderPricing } from './discountsApi';
import { useReasons, useRunner } from './DocumentParts';
import { errorText, moneyText, numberText } from './salesApi';

const exceptionValue = (kind: number, value: number) =>
  (kind === ExceptionKind.belowCost || kind === ExceptionKind.missingPrice ? numberText(value) : `${numberText(value)} %`);

/**
 * Comanda/Oferta › Prețuri (02.03, V2 3.7–3.10; machetele v2-05 și v2-08): discounturile aplicate pe linii, marja, excepțiile de preț și justificarea lor.
 * Oferta (`quote`) are aceleași reguli: excepțiile se aprobă înainte de trimitere.
 */
export function OrderPricingPanel({ orderId, rowVersion, canJustify, quote = false }: {
  readonly orderId: number; readonly rowVersion: string; readonly canJustify: boolean; readonly quote?: boolean;
}) {
  const orderPricing = useOrderPricing(quote ? undefined : orderId);
  const quotePricing = useQuotePricing(quote ? orderId : undefined);
  const pricing = quote ? quotePricing : orderPricing;
  if (pricing.isError) return <LoadError message={errorText(pricing.error)} onRetry={() => void pricing.refetch()} />;
  if (pricing.data === undefined) return <p className="muted">{t('app.loading')}</p>;
  return <PricingBody p={pricing.data} orderId={orderId} rowVersion={rowVersion} canJustify={canJustify} quote={quote} />;
}

function PricingBody({ p, orderId, rowVersion, canJustify, quote }: {
  readonly p: OrderPricing; readonly orderId: number; readonly rowVersion: string; readonly canJustify: boolean; readonly quote: boolean;
}) {
  const reasons = useReasons(REASON_PRICE_EXCEPTION);
  const { busy, error, run } = useRunner();
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [note, setNote] = useState('');
  const blocked = p.exceptions.some(isBlocked);
  const level = p.state.priceApprovalLevel;
  return (
    <>
      {p.exceptions.length === 0
        ? <p className="muted">{t('sales.px.none')}</p>
        : (
          <>
            <p><span className={blocked ? 'pill off' : 'pill warn'}>{blocked ? t('sales.px.blocked') : t('sales.px.needsApproval', { level: level ?? 0 })}</span></p>
            <table className="simple" aria-label={t('sales.px.exceptions')}>
              <thead><tr><th scope="col" className="num">{t('sales.px.line')}</th><th scope="col">{t('sales.px.kind')}</th><th scope="col" className="num">{t('sales.px.value')}</th>
                <th scope="col" className="num">{t('sales.px.limit')}</th><th scope="col">{t('sales.px.resolution')}</th></tr></thead>
              <tbody>{p.exceptions.map((x) => (
                <tr key={`${x.lineNo ?? 0}-${x.kind}`}>
                  <td className="num">{x.lineNo ?? '—'}</td><td>{t(`sales.px.kind.${x.kind}` as TextKey)}</td>
                  <td className="num">{exceptionValue(x.kind, x.value)}</td><td className="num">{exceptionValue(x.kind, x.limit)}</td>
                  <td>{isBlocked(x) ? t('sales.px.blockedRow') : x.requiredLevel === 0 ? t('sales.px.withinLimit') : t('sales.px.level', { level: x.requiredLevel })}</td>
                </tr>
              ))}</tbody>
            </table>
          </>
        )}

      <h3>{t('sales.px.discounts')}</h3>
      {p.discounts.length === 0 ? <p className="muted small">{t('sales.px.noDiscounts')}</p> : (
        <table className="simple">
          <thead><tr><th scope="col" className="num">{t('sales.px.line')}</th><th scope="col">{t('sales.px.rule')}</th><th scope="col" className="num">{t('sales.px.pct')}</th>
            <th scope="col" className="num">{t('sales.px.amount')}</th><th scope="col">{t('sales.px.bonus')}</th></tr></thead>
          <tbody>{p.discounts.map((d) => (
            <tr key={`${d.lineNo ?? 0}-${d.sequence}`}>
              <td className="num">{d.lineNo ?? '—'}</td>
              <td>{d.isManual ? t('sales.px.manual') : `${d.code}${d.ruleName == null ? '' : ` · ${d.ruleName}`}`}{d.isPromotion && <> <span className="pill info">{t('sales.dr.promotion')}</span></>}</td>
              <td className="num">{d.pct === 0 ? '—' : `${numberText(d.pct)} %`}</td><td className="num">{moneyText(d.amount)}</td>
              <td>{d.bonusQtyBase == null ? '' : `${numberText(d.bonusQtyBase)} × ${d.bonusVariantCode ?? ''}`}</td>
            </tr>
          ))}</tbody>
        </table>
      )}

      {p.canViewCost && p.lines.some((l) => l.marginPct != null) && (
        <>
          <h3>{t('sales.px.margin')}</h3>
          <table className="simple">
            <thead><tr><th scope="col" className="num">{t('sales.px.line')}</th><th scope="col" className="num">{t('sales.px.ruleDiscount')}</th>
              <th scope="col" className="num">{t('sales.px.cost')}</th><th scope="col" className="num">{t('sales.px.marginPct')}</th></tr></thead>
            <tbody>{p.lines.map((l) => (
              <tr key={l.lineNo}><td className="num">{l.lineNo}</td><td className="num">{numberText(l.ruleDiscountPct)} %</td>
                <td className="num">{l.unitCostRon == null ? '—' : numberText(l.unitCostRon)}</td><td className="num">{l.marginPct == null ? '—' : `${numberText(l.marginPct)} %`}</td></tr>
            ))}</tbody>
          </table>
        </>
      )}

      {canJustify && p.exceptions.length > 0 && !blocked && (
        <div className="banner info">
          <h3>{t('sales.px.justify')}</h3>
          <p className="muted small">{t('sales.px.justifyHelp')}</p>
          <div className="form-grid">
            <label>{t('sales.ret.reason')}
              <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}>
                <option value="">{t('sales.doc.chooseReason')}</option>
                {reasons.map((r) => <option key={r.id} value={r.id}>{r.code} · {r.name}</option>)}
              </select>
            </label>
            <label>{t('field.notes')}
              <input className="cell-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
            </label>
          </div>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy || (reasonId === undefined && note.trim() === '')}
              onClick={() => void run(() => (quote ? discountsApi.justifyQuote : discountsApi.justify)(orderId, reasonId ?? null, note.trim() === '' ? null : note.trim(), rowVersion), t('sales.px.justified'), () => setNote(''))}>
              {t('sales.px.saveJustify')}</button>
          </div>
        </div>
      )}
    </>
  );
}

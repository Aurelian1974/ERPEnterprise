import { useState } from 'react';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import type { DocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { t, type TextKey } from '../i18n';
import {
  ExceptionKind,
  REASON_PRICE_EXCEPTION,
  discountsApi,
  isBlocked,
  useDraftPricing,
  useOrderPricing,
  useQuotePricing,
  type DraftPricingKind,
  type OrderPricing,
} from './discountsApi';
import { ApprovalPanel, useReasons, useRunner } from './DocumentParts';
import { useApprovalHistory } from './documentsApi';
import { errorText, moneyText, numberText } from './salesApi';

const exceptionValue = (kind: number, value: number | string) =>
  kind === ExceptionKind.belowCost || kind === ExceptionKind.missingPrice ? numberText(value) : `${numberText(value)} %`;

/**
 * Comanda/Oferta › Prețuri (02.03, V2 3.7–3.10; machetele v2-05 și v2-08): discounturile aplicate pe linii, marja, excepțiile de preț și justificarea lor.
 * Oferta (`quote`) are aceleași reguli: excepțiile se aprobă înainte de trimitere.
 */
export function OrderPricingPanel({
  orderId,
  version,
  tracked,
  canJustify,
  quote = false,
}: DocumentVersion & {
  readonly orderId: number;
  readonly canJustify: boolean;
  readonly quote?: boolean;
}) {
  const orderPricing = useOrderPricing(quote ? undefined : orderId);
  const quotePricing = useQuotePricing(quote ? orderId : undefined);
  const pricing = quote ? quotePricing : orderPricing;
  if (pricing.isLoadingError) return <LoadError message={errorText(pricing.error)} onRetry={() => void pricing.refetch()} />;
  if (pricing.data === undefined) return <p className="muted">{t('app.loading')}</p>;
  const justify = (reasonId: number | null, note: string | null) =>
    tracked(() => (quote ? discountsApi.justifyQuote : discountsApi.justify)(orderId, reasonId, note, version))();
  return <PricingBody p={pricing.data} canJustify={canJustify} justify={justify} version={version} />;
}

/**
 * Proforma scrisă de mână și factura fără sursă › Prețuri (V2 3.9): excepțiile prețurilor scrise, motivul și cererea de aprobare; documentul se
 * emite / validează după aprobare. Fără excepții, panoul nu apare.
 */
function DraftPricingPanel({
  kind,
  id,
  isDraft,
  canEdit,
  pendingApproval,
  version,
  tracked,
  round,
  leaveForms,
}: DocumentVersion & {
  readonly kind: DraftPricingKind;
  readonly id: number;
  readonly isDraft: boolean;
  readonly canEdit: boolean;
  readonly pendingApproval: boolean;
  /** Intră în `key`-ul justificării: crește la `leaveForms`, care o golește. */
  readonly round: string;
  readonly leaveForms: (work: () => void) => void;
}) {
  const pricing = useDraftPricing(kind, id);
  const { busy, error, run } = useRunner(version);
  if (pricing.isLoadingError) return <LoadError message={errorText(pricing.error)} onRetry={() => void pricing.refetch()} />;
  const p = pricing.data;
  if (p === undefined || (p.exceptions.length === 0 && p.discounts.length === 0)) return null;
  const level = p.state.priceApprovalLevel;
  const canRequest = isDraft && canEdit && level != null && !pendingApproval && !p.exceptions.some(isBlocked);
  return (
    <section className="card" aria-labelledby={`px-${kind}-${id}`}>
      <h2 id={`px-${kind}-${id}`}>{t('sales.doc.tab.pricing')}</h2>
      <PricingBody
        key={`${id}-${round}`}
        p={p}
        canJustify={isDraft && canEdit}
        version={version}
        justify={(reasonId, note) => tracked(() => discountsApi.justifyDraft(kind, id, reasonId, note, version))()}
      />
      {canRequest && (
        <>
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() =>
                leaveForms(
                  () =>
                    void run(
                      tracked(() => discountsApi.requestPriceApproval(kind, id)),
                      t('sales.px.requested'),
                    ),
                )
              }
            >
              {t('sales.px.request')}
            </button>
          </div>
        </>
      )}
    </section>
  );
}

/**
 * Excepțiile de preț ale proformei sau facturii fără sursă cu circuitul lor (V2 3.9): prețurile și cererea, apoi decizia aprobatorului (nu autorul).
 * Aprobarea privește doar prețurile; documentul rămâne în ciornă.
 */
export function DraftPriceApproval({
  kind,
  id,
  partnerId,
  isDraft,
  canEdit,
  version,
  tracked,
  sheetRound,
}: DocumentVersion & {
  readonly kind: DraftPricingKind;
  readonly id: number;
  readonly partnerId: number;
  /** Crește când o acțiune a fișei pleacă după „Renunț”: justificarea începută se golește. */
  readonly sheetRound: number;
  readonly isDraft: boolean;
  readonly canEdit: boolean;
}) {
  const documentType = kind === 'proforma' ? 3 : 6;
  const history = useApprovalHistory(documentType, id);
  const pricing = useDraftPricing(kind, id);
  const user = useCurrentUser();
  const last = history.data?.[0];
  const pending = isDraft && pricing.data?.state.priceApprovalLevel != null && last?.action === 1;
  // La „Renunț” justificarea începută se golește: cererea și decizia pleacă fără ea.
  const [round, setRound] = useState(0);
  const leaveForms = (work: () => void) =>
    unsavedChanges.whenDiscarded(() => {
      setRound((n) => n + 1);
      work();
    }, 'form');
  return (
    <>
      <DraftPricingPanel
        kind={kind}
        id={id}
        isDraft={isDraft}
        canEdit={canEdit}
        pendingApproval={pending}
        version={version}
        tracked={tracked}
        round={`${sheetRound}-${round}`}
        leaveForms={leaveForms}
      />
      {pricing.data !== undefined && (
        <ApprovalPanel
          documentType={documentType}
          id={id}
          partnerId={partnerId}
          // Se aprobă prețurile de pe ecran, deci cu versiunea lor, nu cu cea a documentului recitit între timp.
          rowVersion={pricing.data.state.rowVersion}
          tracked={tracked}
          leaveForms={leaveForms}
          pending={pending}
          requiredLevel={pricing.data.state.priceApprovalLevel ?? null}
          showContext={false}
          canDecide={(user.data?.permissions.includes('Sales.Approval.Value') ?? false) && last?.actorId !== user.data?.userId}
        />
      )}
    </>
  );
}

function PricingBody({
  p,
  canJustify,
  justify,
  version,
}: {
  readonly p: OrderPricing;
  readonly canJustify: boolean;
  readonly version: string;
  readonly justify: (reasonId: number | null, note: string | null) => Promise<unknown>;
}) {
  const blocked = p.exceptions.some(isBlocked);
  const level = p.state.priceApprovalLevel;
  return (
    <>
      {p.exceptions.length === 0 ? (
        <p className="muted">{t('sales.px.none')}</p>
      ) : (
        <>
          <p>
            <span className={blocked ? 'pill off' : 'pill warn'}>{blocked ? t('sales.px.blocked') : t('sales.px.needsApproval', { level: level ?? 0 })}</span>
          </p>
          <table className="simple" aria-label={t('sales.px.exceptions')}>
            <thead>
              <tr>
                <th scope="col" className="num">
                  {t('sales.px.line')}
                </th>
                <th scope="col">{t('sales.px.kind')}</th>
                <th scope="col" className="num">
                  {t('sales.px.value')}
                </th>
                <th scope="col" className="num">
                  {t('sales.px.limit')}
                </th>
                <th scope="col">{t('sales.px.resolution')}</th>
              </tr>
            </thead>
            <tbody>
              {p.exceptions.map((x) => (
                <tr key={`${x.lineNo ?? 0}-${x.kind}`}>
                  <td className="num">{x.lineNo ?? '—'}</td>
                  <td>{t(`sales.px.kind.${x.kind}` as TextKey)}</td>
                  <td className="num">{exceptionValue(x.kind, x.value)}</td>
                  <td className="num">{exceptionValue(x.kind, x.limit)}</td>
                  <td>
                    {isBlocked(x)
                      ? t('sales.px.blockedRow')
                      : x.requiredLevel === 0
                        ? t('sales.px.withinLimit')
                        : t('sales.px.level', { level: x.requiredLevel })}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}

      <h3>{t('sales.px.discounts')}</h3>
      {p.discounts.length === 0 ? (
        <p className="muted small">{t('sales.px.noDiscounts')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" className="num">
                {t('sales.px.line')}
              </th>
              <th scope="col">{t('sales.px.rule')}</th>
              <th scope="col" className="num">
                {t('sales.px.pct')}
              </th>
              <th scope="col" className="num">
                {t('sales.px.amount')}
              </th>
              <th scope="col">{t('sales.px.bonus')}</th>
            </tr>
          </thead>
          <tbody>
            {p.discounts.map((d) => (
              <tr key={`${d.lineNo ?? 0}-${d.sequence}`}>
                <td className="num">{d.lineNo ?? '—'}</td>
                <td>
                  {d.isManual ? t('sales.px.manual') : `${d.code}${d.ruleName == null ? '' : ` · ${d.ruleName}`}`}
                  {d.isPromotion && (
                    <>
                      {' '}
                      <span className="pill info">{t('sales.dr.promotion')}</span>
                    </>
                  )}
                </td>
                <td className="num">{Number(d.pct) === 0 ? '—' : `${numberText(d.pct)} %`}</td>
                <td className="num">{moneyText(d.amount)}</td>
                <td>{d.bonusQtyBase == null ? '' : `${numberText(d.bonusQtyBase)} × ${d.bonusVariantCode ?? ''}`}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {p.canViewCost && p.lines.some((l) => l.marginPct != null) && (
        <>
          <h3>{t('sales.px.margin')}</h3>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col" className="num">
                  {t('sales.px.line')}
                </th>
                <th scope="col" className="num">
                  {t('sales.px.ruleDiscount')}
                </th>
                <th scope="col" className="num">
                  {t('sales.px.cost')}
                </th>
                <th scope="col" className="num">
                  {t('sales.px.marginPct')}
                </th>
              </tr>
            </thead>
            <tbody>
              {p.lines.map((l) => (
                <tr key={l.lineNo}>
                  <td className="num">{l.lineNo}</td>
                  <td className="num">{numberText(l.ruleDiscountPct)} %</td>
                  <td className="num">{l.unitCostRon == null ? '—' : numberText(l.unitCostRon)}</td>
                  <td className="num">{l.marginPct == null ? '—' : `${numberText(l.marginPct)} %`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}

      {canJustify && p.exceptions.length > 0 && !blocked && <JustifyForm justify={justify} version={version} />}
    </>
  );
}

/** Motivul și nota excepțiilor de preț; componentă proprie, ca garda (UI-18) să țină numai cât formularul e pe ecran. */
function JustifyForm({ justify, version }: { readonly justify: (reasonId: number | null, note: string | null) => Promise<unknown>; readonly version: string }) {
  const reasons = useReasons(REASON_PRICE_EXCEPTION);
  const { busy, error, run } = useRunner(version);
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [note, setNote] = useState('');
  const guard = useDraftGuard([reasonId, note]);
  return (
    <div className="banner info">
      <h3>{t('sales.px.justify')}</h3>
      <p className="muted small">{t('sales.px.justifyHelp')}</p>
      <div className="form-grid">
        <label>
          {t('sales.ret.reason')}
          <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}>
            <option value="">{t('sales.doc.chooseReason')}</option>
            {reasons.map((r) => (
              <option key={r.id} value={r.id}>
                {r.code} · {r.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('field.notes')}
          <input className="cell-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
        </label>
      </div>
      <ErrorBanner message={error} />
      <div className="actions">
        <button
          type="button"
          className="btn primary"
          disabled={busy || (reasonId === undefined && note.trim() === '')}
          onClick={() =>
            void run(
              () => justify(reasonId ?? null, note.trim() === '' ? null : note.trim()),
              t('sales.px.justified'),
              () => {
                setNote('');
                guard.markClean();
              },
            )
          }
        >
          {t('sales.px.saveJustify')}
        </button>
      </div>
    </div>
  );
}

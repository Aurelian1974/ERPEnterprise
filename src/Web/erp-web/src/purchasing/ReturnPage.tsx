import { Link, useParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { unsavedChanges } from '../components/UnsavedChanges';
import { useActionForm } from '../components/useActionForm';
import { useErrorStop } from '../components/useErrorStop';
import { useLeave } from '../components/useLeave';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import { useWarehouses, quantityForEdit } from '../inventory/inventoryApi';
import { isoToRo } from '../partners/partnerModel';
import { DocumentTrailPanel } from './DocumentTrailPanel';
import { moneyText } from './ordersApi';
import { priceText, qtyText } from './pricesApi';
import { parseDecimal, problemText } from './purchasingApi';
import { receiptKeys, receiptLabel } from './receiptsApi';
import {
  RETURN_STATUS_LABEL,
  RETURN_STATUS_PILL,
  ReturnStatus,
  returnApi,
  returnKeys,
  returnLabel,
  toSaveReturn,
  useReturn,
  useReturns,
  type ReturnDetail,
} from './returnsApi';
import { ReverseForm } from './ReverseForm';
import { trailKeys } from './trailApi';
import { LoadError } from '../components/LoadError';

type ReturnLine = ReturnDetail['lines'][number];
/** Cantitatea scrisă, pe linia de marfă: serverul rescrie liniile la salvare, deci id-ul lor se schimbă; două linii la fel se numără. */
type Quantities = Readonly<Record<string, string>>;
const byLine = (lines: readonly ReturnLine[]) => {
  const count = new Map<string, number>();
  return lines.map((line) => {
    const goods = JSON.stringify([line.sourceTrackingId, line.itemVariantId, line.uomId, line.lotId, line.serialId]);
    const n = (count.get(goods) ?? 0) + 1;
    count.set(goods, n);
    return { line, key: `${goods}:${n}` };
  });
};

/**
 * Returul la furnizor (02.04, A4 3.5, 4.11): liniile cu lotul, prețul cerut furnizorului și costul ieșirii (costul NIR-ului), NIR-ul sursă al fiecărei linii.
 * În ciornă cantitățile se pot micșora (cel mult cât a rămas nereturnat din lot); validarea scoate marfa din stoc și dă numărul din seria RT. Returul validat se
 * stornează întreg, cu motiv, prin alt retur (R216).
 */
export function ReturnPage() {
  const { id } = useParams();
  const returnId = Number(id);
  const valid = Number.isInteger(returnId) && returnId > 0;
  const detail = useReturn(valid ? returnId : undefined);
  if (!valid)
    return (
      <div className="page">
        <p className="muted">{t('purch.return.notFound')}</p>
      </div>
    );
  if (detail.data === undefined)
    return (
      <div className="page">
        {detail.isError ? (
          <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
        ) : (
          <p className="muted" role="status">
            {t('app.loading')}
          </p>
        )}
      </div>
    );
  return <ReturnBody key={detail.data.header.id} ret={detail.data} />;
}

function ReturnBody({ ret }: { readonly ret: ReturnDetail }) {
  const h = ret.header;
  const warehouses = useWarehouses('');
  const leave = useLeave();
  const queryClient = useQueryClient();
  const permissions = useCurrentUser().data?.permissions ?? [];
  const stopped = useErrorStop();
  const { error, setError, busy, run } = useServerAction(returnKeys.all, receiptKeys.all, trailKeys.all);
  const draft = h.status === ReturnStatus.draft;
  const canEdit = draft && permissions.includes('Purch.Return.Edit');
  const isReversal = typeof h.reversalOfId === 'number';
  const canReverse = h.status === ReturnStatus.validated && !isReversal && permissions.includes('Purch.Return.Validate');
  const { form: action, open, close } = useActionForm<'reverse'>();
  const lines = byLine(ret.lines);
  const read: Quantities = Object.fromEntries(lines.map(({ line, key }) => [key, quantityForEdit(line.qty)]));
  const form = useMergedDraft(read, h.rowVersion, undefined, canEdit);
  const dirty = form.isDirty;
  const isWrong = (key: string) => !(parseDecimal(form.draft[key] ?? read[key] ?? '') > 0);
  const warehouse = warehouses.data?.warehouses.find((w) => w.id === h.warehouseId);

  /** Pleacă numai cantitățile schimbate, ca text; celelalte rămân cele de pe server, nu textul lor formatat. */
  const save = async () => {
    const typed = lines.flatMap(({ line, key }) => {
      const qty = form.draft[key] ?? read[key];
      return qty === undefined || qty === read[key] ? [] : [[line.id, qty] as const];
    });
    const saved = await withShownRows(
      returnApi.save({ ...toSaveReturn(ret, Object.fromEntries(typed)), rowVersion: form.version ?? h.rowVersion }),
      ret.lines,
      (l) => l.lineNumber,
    );
    form.saved(form.draft, saved.rowVersion);
  };
  const validate = async () => {
    if (!dirty) return returnApi.validate(h.id);
    await save();
    try {
      return await returnApi.validate(h.id);
    } catch (e) {
      // Cantitățile sunt deja salvate: retururile se recitesc, ca valorile de pe ecran să fie cele salvate, iar refuzul rămâne la vedere.
      await queryClient.invalidateQueries({ queryKey: returnKeys.all });
      throw e;
    }
  };
  /** Salvarea și validarea pleacă numai cu toate cantitățile citite. */
  const start = (work: () => Promise<unknown>, done: TextKey) => {
    if (stopped(canEdit && lines.some(({ key }) => isWrong(key)))) {
      setError(t('purch.return.qtyInvalid'));
      return;
    }
    void run(work, done);
  };
  const cancel = async () => {
    form.reset();
    if (await run(() => returnApi.cancel(h.id), 'purch.return.cancelled')) leave('/achizitii/retururi');
  };

  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/retururi">{t('menu.returns.purch')}</Link> › {returnLabel(h.number, h.id)}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.return.heading', { number: returnLabel(h.number, h.id) })}</h1>
          <div className="sub2">
            {h.partnerName} <span className={RETURN_STATUS_PILL[h.status] ?? 'pill'}>{t(RETURN_STATUS_LABEL[h.status] ?? 'purch.return.status.1')}</span>
          </div>
        </div>
      </div>
      <section className="card">
        <div className="kpi-row compact">
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.net')}</span>
            <span className="kpi-value">
              {moneyText(h.netAmount)} {h.currencyCode}
            </span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.vat')}</span>
            <span className="kpi-value">{moneyText(h.vatAmountRon)}</span>
          </div>
          <div className="kpi">
            <span className="kpi-label">{t('purch.return.cost')}</span>
            <span className="kpi-value">{moneyText(h.costAmountRon)}</span>
          </div>
        </div>
        <p className="muted small">
          {t('purch.return.meta', { warehouse: warehouse?.code ?? `#${h.warehouseId}`, date: isoToRo(h.returnDate), transaction: h.transactionCode })}
          {h.reason !== null && <> · {t('purch.return.reason', { reason: h.reason })}</>}
          {h.expectCreditNote && (draft || h.status === ReturnStatus.validated) && <> · {t('purch.return.expectCreditNote')}</>}
        </p>
        {typeof h.reversalOfId === 'number' && (
          <p className="small">
            {t('purch.return.reversalOf')} <Link to={`/achizitii/retururi/${h.reversalOfId}`}>{returnLabel(h.reversalOfNumber, h.reversalOfId)}</Link>
          </p>
        )}
        {typeof h.reversedById === 'number' && (
          <p className="small">
            {t('purch.return.reversedBy')} <Link to={`/achizitii/retururi/${h.reversedById}`}>{returnLabel(h.reversedByNumber, h.reversedById)}</Link>
          </p>
        )}
        <ErrorBanner message={error} />
        <div className="actions">
          {canEdit && (
            <button type="button" className="btn" disabled={busy || !dirty} onClick={() => start(save, 'purch.return.saved')}>
              {t('purch.return.act.save')}
            </button>
          )}
          {draft && permissions.includes('Purch.Return.Validate') && (
            <button type="button" className="btn primary" disabled={busy} onClick={() => start(validate, 'purch.return.validated')}>
              {t('purch.return.act.validate')}
            </button>
          )}
          {canEdit && (
            <button type="button" className="btn danger" disabled={busy} onClick={() => unsavedChanges.whenDiscarded(() => void cancel())}>
              {t('purch.return.act.cancel')}
            </button>
          )}
          {canReverse && (
            <button type="button" className="btn" disabled={busy} onClick={() => open('reverse')}>
              {t('purch.reverse.act')}
            </button>
          )}
        </div>
        {action === 'reverse' && canReverse && (
          <ReverseForm
            note={t('purch.return.reverse.note')}
            busy={busy}
            onReverse={(reason) => void run(() => returnApi.reverse(h.id, reason), 'purch.return.reversed', close)}
            onClose={close}
          />
        )}
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('purch.receipt.col.item')}</th>
              <th scope="col">{t('purch.return.col.lot')}</th>
              <th scope="col">{t('purch.receipt.col.uom')}</th>
              <th scope="col" className="num">
                {t('purch.return.col.qty')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.price')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.net')}
              </th>
              <th scope="col" className="num">
                {t('purch.return.col.cost')}
              </th>
              <th scope="col">{t('purch.return.col.receipt')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map(({ line: l, key }) => (
              <tr key={l.id}>
                <td>{l.lineNumber}</td>
                <td>
                  <strong>{l.variantCode}</strong> {l.variantName}
                </td>
                <td className="small">{[l.lotCode, l.serialNo].filter(Boolean).join(' · ') || '—'}</td>
                <td>{l.uomCode}</td>
                <td className="num">
                  {canEdit ? (
                    <input
                      className="cell-input num"
                      aria-label={t('purch.return.qtyOf', { item: l.variantCode })}
                      inputMode="decimal"
                      aria-invalid={isWrong(key)}
                      value={form.draft[key] ?? quantityForEdit(l.qty)}
                      onChange={(e) => form.set({ [key]: e.target.value })}
                    />
                  ) : (
                    qtyText(l.qty)
                  )}
                </td>
                <td className="num">{priceText(l.unitPrice)}</td>
                <td className="num">{moneyText(l.netAmountRon)}</td>
                <td className="num">{l.costAmountRon === null ? '—' : moneyText(l.costAmountRon)}</td>
                <td>
                  {l.sourceReceiptId === null ? (
                    '—'
                  ) : (
                    <Link to={`/achizitii/receptii/${l.sourceReceiptId}`}>{receiptLabel(l.sourceReceiptNumber, l.sourceReceiptId)}</Link>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {!draft && (
        <section className="card">
          <DocumentTrailPanel document={{ module: 'purch', documentType: 'Purchasing.SupplierReturn', documentId: h.id }} />
        </section>
      )}
    </div>
  );
}

/** Retururile la furnizor ale gestiunilor permise (A4 3.5), cele mai noi întâi. */
export function ReturnsPage() {
  const returns = useReturns();
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.returns.purch')}
      </div>
      <div className="head">
        <div>
          <h1>{t('purch.return.list.title')}</h1>
          <div className="sub2">{t('purch.return.list.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        {returns.data === undefined ? (
          returns.isError ? (
            <LoadError message={problemText(returns.error)} onRetry={() => void returns.refetch()} />
          ) : (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )
        ) : returns.data.length === 0 ? (
          <p className="muted">{t('purch.return.list.empty')}</p>
        ) : (
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('purch.return.col.number')}</th>
                <th scope="col">{t('purch.return.col.date')}</th>
                <th scope="col">{t('purch.return.col.partner')}</th>
                <th scope="col">{t('purch.return.col.status')}</th>
                <th scope="col" className="num">
                  {t('purch.return.col.net')}
                </th>
              </tr>
            </thead>
            <tbody>
              {returns.data.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/achizitii/retururi/${r.id}`}>{returnLabel(r.number, r.id)}</Link>
                  </td>
                  <td>{isoToRo(r.returnDate)}</td>
                  <td>{r.partnerName}</td>
                  <td>
                    <span className={RETURN_STATUS_PILL[r.status] ?? 'pill'}>{t(RETURN_STATUS_LABEL[r.status] ?? 'purch.return.status.1')}</span>
                    {typeof r.reversalOfId === 'number' && <span className="muted small"> {t('purch.return.reversal')}</span>}
                  </td>
                  <td className="num">{moneyText(r.netAmountRon)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}

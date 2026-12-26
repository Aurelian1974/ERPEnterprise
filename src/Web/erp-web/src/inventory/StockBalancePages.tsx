import { addDecimals } from '../format/money';
import { useState, type ReactNode } from 'react';
import { Download } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { formatDate, todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { methodLabel } from './inventoryApi';
import { VariantPicker, WarehouseSelect } from './LotPickers';
import { downloadCsv, num, toCsv, useStockAtDate, useStockCard, useStockInterval } from './stockReportsApi';
import { LoadError } from '../components/LoadError';

/** Lotul si seria unei miscari: ambele cand articolul se urmareste pe serie si lot (separate prin „ · ”), altfel cea care exista. */
export const lotSerialText = (lot: string | null | undefined, serial: string | null | undefined): string =>
  [lot, serial].filter((x): x is string => x !== null && x !== undefined && x !== '').join(' · ');

export const today = () => todayIso();
export const monthStartOf = (iso: string) => `${iso.slice(0, 7)}-01`;

/** Antetul comun al rapoartelor de stoc (S7 3.1): calea, titlul, subtitlul si exportul CSV. */
export function ReportHead({
  title,
  subtitle,
  onExport,
  children,
}: {
  readonly title: TextKey;
  readonly subtitle: TextKey;
  readonly onExport?: (() => void) | undefined;
  readonly children?: ReactNode;
}) {
  return (
    <>
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stockReports')} › {t(title)}
      </div>
      <div className="head">
        <div>
          <h1>{t(title)}</h1>
          <div className="sub2">{t(subtitle)}</div>
        </div>
        <div className="actions">
          {children}
          {onExport !== undefined && (
            <button type="button" className="btn ghost" onClick={onExport}>
              <Download size={16} aria-hidden="true" /> {t('inv.sr.exportCsv')}
            </button>
          )}
        </div>
      </div>
    </>
  );
}

export function DateField({ label, value, onChange }: { readonly label: TextKey; readonly value: string; readonly onChange: (v: string) => void }) {
  return (
    <label className="picker">
      <span className="muted small">{t(label)}</span>
      <DateInput value={value} onChange={onChange} />
    </label>
  );
}

/** Stocul la o data (S7 3.1; macheta s7-07): cantitatea si valoarea de la sfarsitul zilei, pe gestiune, SKU si, optional, lot. */
export function StockAtDatePage() {
  const [atDate, setAtDate] = useState(today());
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [byLot, setByLot] = useState(false);
  const [custody, setCustody] = useState(false);
  const rows = useStockAtDate(atDate, warehouse, variant?.id, byLot, custody);
  const data = rows.data ?? [];
  const total = addDecimals(...data.map((r) => r.value));
  const hasValues = data.some((r) => r.value != null);

  const exportCsv = () =>
    downloadCsv(
      `stoc-la-${atDate}.csv`,
      toCsv(
        [
          t('inv.col.warehouse'),
          t('inv.sr.sku'),
          t('inv.sr.name'),
          t('inv.sr.uom'),
          t('inv.sr.lot'),
          t('inv.sr.method'),
          t('inv.sr.qty'),
          t('inv.sr.unitCost'),
          t('inv.sr.value'),
        ],
        data.map((r) => [
          r.warehouseCode,
          r.variantCode,
          r.variantName,
          r.baseUomCode,
          r.lotCode,
          r.valuationMethod == null ? '' : t(methodLabel(r.valuationMethod)),
          r.qty,
          r.unitCost,
          r.value,
        ]),
      ),
    );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockAtDate" subtitle="inv.sr.atDateSubtitle" onExport={exportCsv} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <DateField label="inv.sr.atDate" value={atDate} onChange={setAtDate} />
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
            <VariantPicker value={variant} onChange={setVariant} />
            <label className="check">
              <input type="checkbox" checked={byLot} onChange={(e) => setByLot(e.target.checked)} />
              {t('inv.sr.byLot')}
            </label>
            <label className="check">
              <input type="checkbox" checked={custody} onChange={(e) => setCustody(e.target.checked)} />
              {t('inv.sr.includeCustody')}
            </label>
          </div>
          {rows.isError && <LoadError message={rows.error.message} onRetry={() => void rows.refetch()} />}
          {data.length === 0 && !rows.isFetching && !rows.isError && <p className="muted">{t('inv.sr.empty')}</p>}
          <table className="inline-table report-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.col.warehouse')}</th>
                <th scope="col">{t('inv.sr.sku')}</th>
                {byLot && <th scope="col">{t('inv.sr.lot')}</th>}
                <th scope="col">{t('inv.sr.method')}</th>
                <th scope="col" className="num">
                  {t('inv.sr.qty')}
                </th>
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.unitCost')}
                  </th>
                )}
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.value')}
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {data.map((r) => (
                <tr key={`${r.warehouseId}-${r.itemVariantId}-${r.lotId ?? 0}`}>
                  <td>{r.warehouseCode}</td>
                  <td>{`${r.variantCode} · ${r.variantName}`}</td>
                  {byLot && (
                    <td>
                      {r.lotCode ?? '—'}
                      {r.expiryDate == null ? '' : ` · ${formatDate(new Date(r.expiryDate))}`}
                    </td>
                  )}
                  <td>{r.valuationMethod == null ? '—' : t(methodLabel(r.valuationMethod))}</td>
                  <td className="num">{`${num(r.qty)} ${r.baseUomCode ?? ''}`}</td>
                  {hasValues && <td className="num">{num(r.unitCost)}</td>}
                  {hasValues && <td className="num">{num(r.value, 2)}</td>}
                </tr>
              ))}
            </tbody>
            {hasValues && data.length > 0 && (
              <tfoot>
                <tr>
                  <th scope="row" colSpan={byLot ? 6 : 5}>
                    {t('inv.sr.total')}
                  </th>
                  <td className="num strong">{num(total, 2)}</td>
                </tr>
              </tfoot>
            )}
          </table>
        </div>
      </section>
    </div>
  );
}

/** Stocul pe interval si balanta de stocuri (S7 3.1; machetele s7-01, s7-08): nivelul gestiune (balanta), SKU sau lot. */
export function StockIntervalPage({ balance = false }: { readonly balance?: boolean }) {
  const [from, setFrom] = useState(monthStartOf(today()));
  const [to, setTo] = useState(today());
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const [level, setLevel] = useState(balance ? 1 : 2);
  const [custody, setCustody] = useState(false);
  const rows = useStockInterval(from, to, warehouse, variant?.id, level, custody);
  const data = rows.data ?? [];
  const hasValues = data.some((r) => r.closingValue != null);
  const sum = (pick: (r: (typeof data)[number]) => string | null | undefined) => addDecimals(...data.map(pick));
  const title: TextKey = balance ? 'menu.stockBalance' : 'menu.stockInterval';

  const exportCsv = () =>
    downloadCsv(
      `${balance ? 'balanta-stocuri' : 'stoc-interval'}-${from}-${to}.csv`,
      toCsv(
        [
          t('inv.col.warehouse'),
          t('inv.sr.sku'),
          t('inv.sr.lot'),
          t('inv.sr.openingQty'),
          t('inv.sr.openingValue'),
          t('inv.sr.inQty'),
          t('inv.sr.inValue'),
          t('inv.sr.outQty'),
          t('inv.sr.outValue'),
          t('inv.sr.adjustValue'),
          t('inv.sr.closingQty'),
          t('inv.sr.closingValue'),
        ],
        data.map((r) => [
          r.warehouseCode,
          r.variantCode,
          r.lotCode,
          r.openingQty,
          r.openingValue,
          r.inQty,
          r.inValue,
          r.outQty,
          r.outValue,
          r.adjustValue,
          r.closingQty,
          r.closingValue,
        ]),
      ),
    );

  return (
    <div className="page wide">
      <ReportHead title={title} subtitle={balance ? 'inv.sr.balanceSubtitle' : 'inv.sr.intervalSubtitle'} onExport={exportCsv} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <DateField label="inv.rep.from" value={from} onChange={setFrom} />
            <DateField label="inv.rep.to" value={to} onChange={setTo} />
            <WarehouseSelect value={warehouse} onChange={setWarehouse} />
            {!balance && <VariantPicker value={variant} onChange={setVariant} />}
            {!balance && (
              <select className="chip" aria-label={t('inv.sr.level')} value={level} onChange={(e) => setLevel(Number(e.target.value))}>
                <option value={2}>{t('inv.sr.level.2')}</option>
                <option value={3}>{t('inv.sr.level.3')}</option>
              </select>
            )}
            <label className="check">
              <input type="checkbox" checked={custody} onChange={(e) => setCustody(e.target.checked)} />
              {t('inv.sr.includeCustody')}
            </label>
          </div>
          {from > to && <p role="alert">{t('inv.sr.badInterval')}</p>}
          {rows.isError && <LoadError message={rows.error.message} onRetry={() => void rows.refetch()} />}
          {data.length === 0 && !rows.isFetching && !rows.isError && <p className="muted">{t('inv.sr.empty')}</p>}
          <table className="inline-table report-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.col.warehouse')}</th>
                {level > 1 && <th scope="col">{t('inv.sr.sku')}</th>}
                {level > 2 && <th scope="col">{t('inv.sr.lot')}</th>}
                <th scope="col" className="num">
                  {t('inv.sr.openingQty')}
                </th>
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.openingValue')}
                  </th>
                )}
                <th scope="col" className="num">
                  {t('inv.sr.inQty')}
                </th>
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.inValue')}
                  </th>
                )}
                <th scope="col" className="num">
                  {t('inv.sr.outQty')}
                </th>
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.outValue')}
                  </th>
                )}
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.adjustValue')}
                  </th>
                )}
                <th scope="col" className="num">
                  {t('inv.sr.closingQty')}
                </th>
                {hasValues && (
                  <th scope="col" className="num">
                    {t('inv.sr.closingValue')}
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {data.map((r) => (
                <tr key={`${r.warehouseId}-${r.itemVariantId ?? 0}-${r.lotId ?? 0}`}>
                  <td>{`${r.warehouseCode} · ${r.warehouseName}`}</td>
                  {level > 1 && <td>{`${r.variantCode ?? ''} · ${r.variantName ?? ''}`}</td>}
                  {level > 2 && <td>{r.lotCode ?? '—'}</td>}
                  <td className="num">{level > 1 ? num(r.openingQty) : '—'}</td>
                  {hasValues && <td className="num">{num(r.openingValue, 2)}</td>}
                  <td className="num">{level > 1 ? num(r.inQty) : '—'}</td>
                  {hasValues && <td className="num">{num(r.inValue, 2)}</td>}
                  <td className="num">{level > 1 ? num(r.outQty) : '—'}</td>
                  {hasValues && <td className="num">{num(r.outValue, 2)}</td>}
                  {hasValues && <td className="num">{num(r.adjustValue, 2)}</td>}
                  <td className="num">{level > 1 ? num(r.closingQty) : '—'}</td>
                  {hasValues && <td className="num">{num(r.closingValue, 2)}</td>}
                </tr>
              ))}
            </tbody>
            {hasValues && data.length > 0 && (
              <tfoot>
                <tr>
                  <th scope="row" colSpan={level}>
                    {t('inv.sr.total')}
                  </th>
                  <td />
                  <td className="num strong">
                    {num(
                      sum((r) => r.openingValue),
                      2,
                    )}
                  </td>
                  <td />
                  <td className="num strong">
                    {num(
                      sum((r) => r.inValue),
                      2,
                    )}
                  </td>
                  <td />
                  <td className="num strong">
                    {num(
                      sum((r) => r.outValue),
                      2,
                    )}
                  </td>
                  <td className="num strong">
                    {num(
                      sum((r) => r.adjustValue),
                      2,
                    )}
                  </td>
                  <td />
                  <td className="num strong">
                    {num(
                      sum((r) => r.closingValue),
                      2,
                    )}
                  </td>
                </tr>
              </tfoot>
            )}
          </table>
          {balance && <p className="muted small">{t('inv.sr.balanceHint')}</p>}
        </div>
      </section>
    </div>
  );
}

/** Fisa de magazie (formularul 14-3-8; macheta s7-09): un SKU intr-o gestiune, fiecare miscare cu stocul dupa ea. */
export function StockCardPage() {
  const [from, setFrom] = useState(monthStartOf(today()));
  const [to, setTo] = useState(today());
  const [warehouse, setWarehouse] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>();
  const card = useStockCard(warehouse, variant?.id, from, to);
  const c = card.data;
  const hasValues = c?.closingValue != null;

  const exportCsv =
    c === undefined
      ? undefined
      : () =>
          downloadCsv(
            `fisa-magazie-${c.warehouseCode}-${c.variantCode}.csv`,
            toCsv(
              [
                t('inv.sr.date'),
                t('inv.sr.movement'),
                t('inv.sr.document'),
                t('inv.sr.partner'),
                t('inv.sr.lot'),
                t('inv.sr.inQty'),
                t('inv.sr.outQty'),
                t('inv.sr.balanceQty'),
                t('inv.sr.unitCost'),
                t('inv.sr.value'),
                t('inv.sr.balanceValue'),
              ],
              [
                [from, t('inv.sr.opening'), '', '', '', '', '', c.openingQty, '', '', c.openingValue],
                ...c.rows.map((r) => [
                  r.date,
                  r.movementTypeCode,
                  r.sourceDocumentNumber,
                  r.partnerName ?? r.counterWarehouseCode,
                  lotSerialText(r.lotCode, r.serialNo),
                  r.qtyIn,
                  r.qtyOut,
                  r.balanceQty,
                  r.unitCost,
                  r.value,
                  r.balanceValue,
                ]),
                [to, t('inv.sr.closing'), '', '', '', '', '', c.closingQty, '', '', c.closingValue],
              ],
            ),
          );

  return (
    <div className="page wide">
      <ReportHead title="menu.stockCard" subtitle="inv.sr.cardSubtitle" onExport={exportCsv} />
      <section className="card">
        <div className="node-form">
          <div className="chips-row report-filters">
            <DateField label="inv.rep.from" value={from} onChange={setFrom} />
            <DateField label="inv.rep.to" value={to} onChange={setTo} />
            <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
            <VariantPicker value={variant} onChange={setVariant} />
          </div>
          {(warehouse === undefined || variant === undefined) && <p className="muted">{t('inv.sr.cardChoose')}</p>}
          {card.isError && <LoadError message={card.error.message} onRetry={() => void card.refetch()} />}
          {c !== undefined && (
            <>
              <h2 className="form-title">{`${c.warehouseCode} · ${c.warehouseName} — ${c.variantCode} · ${c.variantName} (${c.baseUomCode ?? ''})`}</h2>
              <table className="inline-table report-table">
                <thead>
                  <tr>
                    <th scope="col">{t('inv.sr.date')}</th>
                    <th scope="col">{t('inv.sr.movement')}</th>
                    <th scope="col">{t('inv.sr.document')}</th>
                    <th scope="col">{t('inv.sr.partner')}</th>
                    <th scope="col">{t('inv.sr.lot')}</th>
                    <th scope="col" className="num">
                      {t('inv.sr.inQty')}
                    </th>
                    <th scope="col" className="num">
                      {t('inv.sr.outQty')}
                    </th>
                    <th scope="col" className="num">
                      {t('inv.sr.balanceQty')}
                    </th>
                    {hasValues && (
                      <th scope="col" className="num">
                        {t('inv.sr.value')}
                      </th>
                    )}
                    {hasValues && (
                      <th scope="col" className="num">
                        {t('inv.sr.balanceValue')}
                      </th>
                    )}
                  </tr>
                </thead>
                <tbody>
                  <tr className="strong">
                    <td>{formatDate(new Date(from))}</td>
                    <td colSpan={6}>{t('inv.sr.opening')}</td>
                    <td className="num">{num(c.openingQty)}</td>
                    {hasValues && <td />}
                    {hasValues && <td className="num">{num(c.openingValue, 2)}</td>}
                  </tr>
                  {c.rows.map((r) => (
                    <tr key={`${r.movementId ?? 0}-${r.adjustmentId ?? 0}`}>
                      <td>{formatDate(new Date(r.date))}</td>
                      <td>{r.movementTypeCode}</td>
                      <td>{r.sourceDocumentNumber ?? '—'}</td>
                      <td>{r.partnerName ?? r.counterWarehouseCode ?? '—'}</td>
                      <td>{lotSerialText(r.lotCode, r.serialNo) || '—'}</td>
                      <td className="num">{Number(r.qtyIn) === 0 ? '' : num(r.qtyIn)}</td>
                      <td className="num">{Number(r.qtyOut) === 0 ? '' : num(r.qtyOut)}</td>
                      <td className="num">{num(r.balanceQty)}</td>
                      {hasValues && <td className="num">{num(r.value, 2)}</td>}
                      {hasValues && <td className="num">{num(r.balanceValue, 2)}</td>}
                    </tr>
                  ))}
                  <tr className="strong">
                    <td>{formatDate(new Date(to))}</td>
                    <td colSpan={6}>{t('inv.sr.closing')}</td>
                    <td className="num">{num(c.closingQty)}</td>
                    {hasValues && <td />}
                    {hasValues && <td className="num">{num(c.closingValue, 2)}</td>}
                  </tr>
                </tbody>
              </table>
            </>
          )}
        </div>
      </section>
    </div>
  );
}

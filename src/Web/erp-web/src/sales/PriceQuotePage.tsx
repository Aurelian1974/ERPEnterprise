import { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { PartnerPicker, VariantPicker } from '../inventory/LotPickers';
import { useCurrencies } from '../rates/ratesApi';
import { t } from '../i18n';
import { dateText, errorText, moneyText, numberText, parseNumber } from './salesApi';
import { TargetKind, roundingText, targetText, usePriceLists, usePriceQuote, useVariantPriceHistory, type QuoteArgs } from './pricingApi';

/** Vânzări › Prețuri › Prețul unui articol (02.03, V2 3.6 și 3.10; machetele v2-06 și v2-10): de unde vine prețul, pas cu pas, și istoricul în toate listele. */
export function PriceQuotePage() {
  const [variant, setVariant] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [partner, setPartner] = useState<{ id: number; name: string } | undefined>();
  const [listId, setListId] = useState<number | undefined>();
  const [qty, setQty] = useState('1');
  const [date, setDate] = useState(todayIso());
  const [currency, setCurrency] = useState('RON');
  const lists = usePriceLists();
  const currencies = useCurrencies();
  const q = parseNumber(qty);
  const args: QuoteArgs | undefined =
    variant === undefined || (partner === undefined && listId === undefined) || Number.isNaN(q) || q <= 0 || date === ''
      ? undefined
      : {
          itemVariantId: variant.id,
          qty: q,
          date,
          currencyCode: currency,
          ...(listId === undefined ? {} : { priceListId: listId }),
          ...(partner === undefined ? {} : { partnerId: partner.id }),
        };
  const quote = usePriceQuote(args);
  const history = useVariantPriceHistory(variant?.id);

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesPriceQuote')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesPriceQuote')}</h1>
          <div className="sub2">{t('sales.pq.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="grid g3">
          <label className="stacked">
            {t('sales.pq.variant')} *
            <VariantPicker value={variant} onChange={setVariant} />
          </label>
          <label className="stacked">
            {t('sales.pq.customer')}
            <PartnerPicker value={partner} onChange={setPartner} placeholder={t('sales.pq.customerAny')} />
          </label>
          <label className="stacked">
            {t('sales.pq.list')}
            <select className="cell-input" value={listId ?? ''} onChange={(e) => setListId(e.target.value === '' ? undefined : Number(e.target.value))}>
              <option value="">{t('sales.pq.listAuto')}</option>
              {(lists.data ?? [])
                .filter((l) => l.isActive)
                .map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.code} · {l.name}
                  </option>
                ))}
            </select>
          </label>
          <label className="stacked">
            {t('sales.pq.qty')}
            <input
              className="cell-input num"
              inputMode="decimal"
              value={qty}
              aria-invalid={Number.isNaN(q) || q <= 0}
              onChange={(e) => setQty(e.target.value)}
            />
          </label>
          <label className="stacked">
            {t('sales.pq.date')}
            <DateInput value={date} required onChange={setDate} />
          </label>
          <label className="stacked">
            {t('sales.pl.currency')}
            <select className="cell-input" value={currency} onChange={(e) => setCurrency(e.target.value)}>
              {['RON', ...(currencies.data ?? []).filter((c) => c.isActive && c.code !== 'RON').map((c) => c.code)].map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </label>
        </div>
        <p className="muted small">{t('sales.pl.precedenceHelp')}</p>
      </section>

      {args === undefined && <p className="muted">{t('sales.pq.pick')}</p>}
      {quote.isError && <LoadError message={errorText(quote.error)} onRetry={() => void quote.refetch()} />}
      {args !== undefined && quote.data !== undefined && (
        <section className="card" aria-label={t('sales.pq.stepsTitle')}>
          <h2>{t('sales.pq.stepsTitle')}</h2>
          {quote.data.priceListId == null && <p className="pill warn">{t('sales.pq.noList')}</p>}
          {quote.data.priceListId != null && quote.data.line?.listPrice == null && <p className="pill warn">{t('sales.pq.noPrice')}</p>}
          {quote.data.line?.listPrice != null && (
            <p className="price-big">
              {moneyText(quote.data.line.listPrice)} {currency}
              <span className="muted small"> · {t('sales.pq.perUnit')}</span>
            </p>
          )}
          {quote.data.chain.length > 0 && (
            <ol className="price-steps">
              {quote.data.chain.map((c) => {
                const found = quote.data.line?.source?.priceListId === c.priceListId;
                const rounding = roundingText(c);
                return (
                  <li key={c.priceListId} className={found ? 'current' : ''}>
                    <strong>{c.code}</strong> · {c.currencyCode}
                    {c.pricesIncludeVat ? ` · ${t('sales.pl.withVat')}` : ''}
                    {Number(c.parentAdjustPct) !== 0 && ` · ${t('sales.pq.adjust', { pct: numberText(c.parentAdjustPct) })}`}
                    {rounding !== null && ` · ${t('sales.pq.rounding', { rule: rounding })}`}
                    {found && <span className="pill ok">{t('sales.pq.found')}</span>}
                  </li>
                );
              })}
            </ol>
          )}
          {quote.data.line?.source != null &&
            (() => {
              const s = quote.data.line.source;
              return (
                <ul className="price-facts">
                  <li>{t(s.level === TargetKind.item ? 'sales.pq.levelItem' : 'sales.pq.levelVariant')}</li>
                  {s.depth > 0 && <li>{t('sales.pq.inherited', { depth: s.depth, pct: numberText(s.cumulativeAdjustPct) })}</li>}
                  {Number(s.uomFactor) !== 1 && <li>{t('sales.pq.uom', { factor: numberText(s.uomFactor) })}</li>}
                  {Number(s.baseQty) > 0 && <li>{t('sales.pq.baseQty', { qty: numberText(s.baseQty) })}</li>}
                  {s.isConverted && <li>{t('sales.pq.converted', { rate: numberText(s.exchangeRate ?? 0) })}</li>}
                  {s.vatPercent != null && <li>{t('sales.pq.vat', { pct: numberText(s.vatPercent) })}</li>}
                  <li>{t('sales.pq.priceDate', { date: dateText(s.priceDate) })}</li>
                </ul>
              );
            })()}
        </section>
      )}

      {variant !== undefined && (
        <section className="card" aria-label={t('sales.pq.historyTitle')}>
          <h2>{t('sales.pq.historyTitle')}</h2>
          {history.isError && <LoadError message={errorText(history.error)} onRetry={() => void history.refetch()} />}
          {history.data !== undefined && history.data.length === 0 && <p className="muted">{t('sales.pl.noLines')}</p>}
          {history.data !== undefined && history.data.length > 0 && (
            <table className="simple">
              <thead>
                <tr>
                  <th scope="col">{t('sales.pq.list')}</th>
                  <th scope="col">{t('sales.pl.col.target')}</th>
                  <th scope="col" className="num">
                    {t('sales.pl.col.minQty')}
                  </th>
                  <th scope="col" className="num">
                    {t('sales.pl.col.price')}
                  </th>
                  <th scope="col">{t('sales.pl.col.period')}</th>
                  <th scope="col">{t('sales.pl.col.origin')}</th>
                </tr>
              </thead>
              <tbody>
                {history.data.map((l) => (
                  <tr key={l.id} className={l.isInEffect ? 'current' : ''}>
                    <td>{l.priceListCode}</td>
                    <td>
                      {targetText(l)}
                      {l.itemVariantId == null ? ` (${t('sales.pl.model')})` : ''}
                    </td>
                    <td className="num">{numberText(l.minQty)}</td>
                    <td className="num">{moneyText(l.price)}</td>
                    <td>
                      {dateText(l.validFrom)} – {l.validTo == null ? t('sales.pf.open') : dateText(l.validTo)}
                      {l.isTemporary && <span className="pill warn">{t('sales.pl.temporary')}</span>}
                      {l.isInEffect && <span className="pill ok">{t('sales.pl.inEffect')}</span>}
                    </td>
                    <td className="muted small">{[l.priceChangeNumber, l.reasonCode, l.createdByName].filter((x) => x != null && x !== '').join(' · ')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      )}
    </div>
  );
}

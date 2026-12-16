import { addDecimals } from '../format/money';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { formatLongDate } from '../format/date';
import { t } from '../i18n';
import { VariantPicker, WarehouseSelect } from './LotPickers';
import { qtyToRo } from './lotsApi';
import { flowKindLabel, projectedDaysToShow, useProjected } from './reservationsApi';
import { LoadError } from '../components/LoadError';

const horizons = [14, 30, 60, 90] as const;

/**
 * Stocuri › Stoc › Disponibil › Proiectat (02.05, S5 3.4; macheta s5-04): cat se poate promite la o data, pe zile: disponibilul de azi, intrarile
 * asteptate si iesirile cerute, cu zilele critice (proiectat negativ) si documentele fiecarei zile.
 */
export function ProjectedAvailabilityPage() {
  const [params] = useSearchParams();
  const initialVariant = params.get('variant');
  const [variant, setVariant] = useState<{ id: number; label: string } | undefined>(
    initialVariant === null ? undefined : { id: Number(initialVariant), label: params.get('code') ?? initialVariant },
  );
  const [warehouse, setWarehouse] = useState<number | undefined>(params.get('warehouse') === null ? undefined : Number(params.get('warehouse')));
  const [days, setDays] = useState<number>(30);
  const projected = useProjected(warehouse, variant?.id, days);
  const view = projected.data;
  const shown = view === undefined ? [] : projectedDaysToShow(view);
  const sum = (pick: (d: { incoming: string; outgoing: string }) => string) => addDecimals(...(view?.days ?? []).map(pick));

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.stock')} › {t('menu.availability')} › {t('inv.proj.crumb')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.projected')}</h1>
          <div className="sub2">{t('inv.proj.subtitle')}</div>
        </div>
      </div>
      <section className="card">
        <div className="chips-row">
          <VariantPicker value={variant} onChange={setVariant} />
          <WarehouseSelect value={warehouse} onChange={setWarehouse} allowAll={false} />
          <select className="chip" aria-label={t('inv.proj.horizon')} value={days} onChange={(e) => setDays(Number(e.target.value))}>
            {horizons.map((h) => (
              <option key={h} value={h}>
                {t('inv.proj.nextDays', { count: h })}
              </option>
            ))}
          </select>
        </div>
        {projected.isError && <LoadError message={projected.error.message} onRetry={() => void projected.refetch()} />}
        {(variant === undefined || warehouse === undefined) && <p className="muted">{t('inv.proj.choose')}</p>}
        {view !== undefined && (
          <>
            <div className="kpi-row">
              <div className="kpi">
                <div className="kpi-label">{t('inv.proj.today')}</div>
                <div className="kpi-value">{qtyToRo(view.availableToday)}</div>
              </div>
              <div className="kpi">
                <div className="kpi-label">{t('inv.proj.incoming')}</div>
                <div className="kpi-value">+{qtyToRo(sum((d) => d.incoming))}</div>
              </div>
              <div className="kpi">
                <div className="kpi-label">{t('inv.proj.outgoing')}</div>
                <div className="kpi-value">−{qtyToRo(sum((d) => d.outgoing))}</div>
              </div>
              <div className="kpi">
                <div className="kpi-label">{t('inv.proj.end')}</div>
                <div className="kpi-value">{qtyToRo(view.days[view.days.length - 1]?.projected)}</div>
              </div>
            </div>
            <table className="inline-table">
              <thead>
                <tr>
                  <th scope="col">{t('inv.proj.day')}</th>
                  <th scope="col" className="num">
                    {t('inv.proj.in')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.proj.out')}
                  </th>
                  <th scope="col" className="num">
                    {t('inv.proj.projected')}
                  </th>
                  <th scope="col">{t('inv.proj.what')}</th>
                </tr>
              </thead>
              <tbody>
                {shown.map((d) => (
                  <tr key={d.day} className={d.isNegative ? 'row-bad' : undefined}>
                    <td>{formatLongDate(new Date(`${d.day}T12:00:00`))}</td>
                    <td className="num">{Number(d.incoming) === 0 ? '' : `+${qtyToRo(d.incoming)}`}</td>
                    <td className="num">{Number(d.outgoing) === 0 ? '' : `−${qtyToRo(d.outgoing)}`}</td>
                    <td className="num">
                      <strong>{qtyToRo(d.projected)}</strong> {d.isNegative && <span className="pill bad">{t('inv.proj.negative')}</span>}
                    </td>
                    <td>
                      {view.flows
                        .filter((f) => f.day === d.day)
                        .map((f, i) => (
                          <div key={i} className="small">
                            {f.reference ?? '—'} · {t(flowKindLabel(f.kind))} {f.isFlagged && <span className="pill warn">{t('inv.proj.flagged')}</span>}
                          </div>
                        ))}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {view.firstNegativeDay != null && (
              <div className="banner">{t('inv.proj.negativeBanner', { day: formatLongDate(new Date(`${view.firstNegativeDay}T12:00:00`)) })}</div>
            )}
            <div className="banner dashed">{t('inv.proj.note')}</div>
          </>
        )}
      </section>
    </div>
  );
}

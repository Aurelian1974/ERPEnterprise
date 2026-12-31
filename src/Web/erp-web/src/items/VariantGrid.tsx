import { useMemo, useRef, useState } from 'react';
import { useOutletContext } from 'react-router';
import { api } from '../api/client';
import { errorMessage, unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { PENDING_ENTRY } from '../components/useErrorStop';
import { useExclusive } from '../components/useExclusive';
import { useServerAction } from '../components/useServerAction';
import { isQuantity, typedNumber } from '../format/typedNumber';
import { t } from '../i18n';
import { itemModelApi, itemModelKeys, useItemVariants, type Variant, type VariantPage } from './modelApi';

/** O celulă completată a grilei: varianta, cu eticheta ei („SKU · denumire”), și cantitatea scrisă. */
export type VariantGridLine = {
  readonly variantId: number;
  readonly label: string;
  readonly quantity: string;
};

type AllowedValue = VariantPage['allowed'][number];

/** O celulă: valorile axelor (al doilea și al treilea slot pot lipsi) și numele ei („Roșu / M”). */
interface Cell {
  readonly key: string;
  readonly values: readonly [number, number | null, number | null];
  readonly name: string;
}

const cellKey = (value1: number | null, value2: number | null, value3: number | null) => `${value1 ?? 0}:${value2 ?? 0}:${value3 ?? 0}`;
const cellOf = (row: AllowedValue, column: AllowedValue | undefined, third: AllowedValue | undefined): Cell => ({
  key: cellKey(row.valueId, column?.valueId ?? null, third?.valueId ?? null),
  values: [row.valueId, column?.valueId ?? null, third?.valueId ?? null],
  name: [row, column, third].flatMap((v) => (v === undefined ? [] : [v.name])).join(' / '),
});
/** Un slot fără valori ține locul lui cu o singură poziție goală, ca grila să rămână un produs de liste. */
const orNone = (values: readonly AllowedValue[]): readonly (AllowedValue | undefined)[] => (values.length === 0 ? [undefined] : values);
const byCell = (page: VariantPage) => new Map(page.variants.map((v) => [cellKey(v.axis1ValueId, v.axis2ValueId, v.axis3ValueId), v]));

/**
 * Grila de introducere a variantelor într-un document (Nucleu 3.3.1, regula 15): primul slot pe rânduri, al doilea pe coloane, al treilea ales
 * deasupra. Fiecare celulă cu cantitate devine o linie, în ordinea grilei; varianta care nu există încă se creează pe server (modul „la prima
 * utilizare”). Variantele inactive sunt ascunse; cine administrează articolele le poate arăta și reactiva.
 */
export function VariantGrid({ itemId, onApply }: { readonly itemId: number; readonly onApply: (lines: readonly VariantGridLine[]) => void }) {
  const page = useItemVariants(itemId);
  const isManager = useOutletContext<CurrentUser>().permissions.includes('Core.Item.Manage');
  // Cu numele celulei: după ce valoarea ei e scoasă din model, numai de aici se mai știe a cui e cantitatea.
  const [typed, setTyped] = useState<Readonly<Record<string, { readonly name: string; readonly quantity: string }>>>({});
  const [third, setThird] = useState<number | null>(null);
  const [showsInactive, setShowsInactive] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const grid = useRef<HTMLDivElement>(null);
  const exclusive = useExclusive();
  const reactivation = useServerAction(...itemModelKeys(itemId));
  // Zero nu e nimic de adăugat, deci nici de păzit.
  const written = Object.entries(typed).filter(([, { quantity }]) => quantity.trim() !== '' && typedNumber(quantity) !== 0);
  const guard = useDraftGuard(written, PENDING_ENTRY);

  const allowed = useMemo(() => page.data?.allowed ?? [], [page.data]);
  const rows = useMemo(() => allowed.filter((a) => a.slot === 1), [allowed]);
  const columns = useMemo(() => allowed.filter((a) => a.slot === 2), [allowed]);
  const thirds = useMemo(() => allowed.filter((a) => a.slot === 3), [allowed]);
  const variants = useMemo(() => (page.data === undefined ? new Map<string, Variant>() : byCell(page.data)), [page.data]);
  if (page.data === undefined) {
    return page.isError ? (
      <LoadError message={errorMessage(page.error)} onRetry={() => void page.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const current = page.data;
  const { slots } = current;
  const axisName = (slot: number) => slots.find((s) => s.slot === slot)?.attributeName;
  const withoutValues = slots.filter((s) => !allowed.some((a) => a.slot === s.slot)).map((s) => s.attributeName);
  if (slots.length === 0 || withoutValues.length > 0) {
    return <p className="banner warn">{slots.length === 0 ? t('variant.noAxes') : t('variant.noValues', { axes: withoutValues.join(', ') })}</p>;
  }

  const thirdValue = thirds.find((v) => v.valueId === third) ?? thirds[0];
  const cells = orNone(thirds).flatMap((th) => rows.flatMap((r) => orNone(columns).map((c) => cellOf(r, c, th))));
  const quantityOf = (cell: Cell) => typed[cell.key]?.quantity ?? '';
  const filled = cells.flatMap((cell) => {
    const quantity = quantityOf(cell);
    return typedNumber(quantity) > 0 ? [{ ...cell, quantity: quantity.trim() }] : [];
  });
  // Cantitatea care nu se poate citi oprește adăugarea, altfel varianta ei ar lipsi fără niciun mesaj.
  const isUnreadable = (cell: Cell) => quantityOf(cell).trim() !== '' && !isQuantity(quantityOf(cell));
  const unreadable = cells.filter(isUnreadable);
  // La fel cantitatea a cărei valoare a fost scoasă între timp din model: nu mai are celulă, deci s-ar pierde neobservată.
  const gone = written.filter(([key]) => !cells.some((cell) => cell.key === key));

  const inactiveOf = (cell: Cell) => {
    const variant = variants.get(cell.key);
    return variant?.isActive === false ? variant : undefined;
  };
  /** Varianta dezactivată după ce i s-a scris cantitatea rămâne la vedere, altfel cantitatea ar dispărea neobservată. */
  const hasInput = (cell: Cell) => inactiveOf(cell) === undefined || quantityOf(cell) !== '';
  const isShown = (cell: Cell) => showsInactive || hasInput(cell);
  const shownRows = rows.filter((r) => orNone(columns).some((c) => isShown(cellOf(r, c, thirdValue))));
  const shownColumns = orNone(columns).filter((c) => rows.some((r) => isShown(cellOf(r, c, thirdValue))));

  const clearErrors = () => {
    setError(undefined);
    reactivation.setError(undefined);
  };
  const apply = exclusive(async () => {
    clearErrors();
    setBusy(true);
    try {
      for (const cell of filled.filter((c) => !variants.has(c.key))) {
        const [value1, value2, value3] = cell.values;
        try {
          unwrap(await api.POST('/api/core/items/{id}/variants/ensure', { params: { path: { id: itemId } }, body: { itemId, value1, value2, value3 } }));
        } catch (e) {
          setError(`${cell.name}: ${errorMessage(e)}`);
          return;
        }
      }
      // Recitirea dă SKU-ul și denumirea variantelor create acum și arată pe cele dezactivate între timp.
      const fresh = byCell((await page.refetch({ throwOnError: true })).data ?? current);
      const inactive = filled.filter((cell) => fresh.get(cell.key)?.isActive !== true);
      if (inactive.length > 0) {
        setError(t(isManager ? 'variant.inactiveTyped.manager' : 'variant.inactiveTyped', { names: inactive.map((cell) => cell.name).join(', ') }));
        return;
      }
      guard.markClean();
      onApply(
        filled.flatMap((cell) => {
          const variant = fresh.get(cell.key);
          return variant === undefined ? [] : [{ variantId: variant.id, label: `${variant.code} · ${variant.name}`, quantity: cell.quantity }];
        }),
      );
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  });

  const reactivate = (variant: Variant) => {
    clearErrors();
    const { id, code, name, rowVersion } = variant;
    void reactivation.run(async () => {
      try {
        return await itemModelApi.saveVariant({ id, itemId, code, name, isActive: true, rowVersion });
      } catch (e) {
        // Varianta schimbată între timp de altcineva: fără recitire, fiecare apăsare ar trimite aceeași versiune veche.
        await page.refetch();
        throw e;
      }
    }, 'variant.reactivated');
  };

  return (
    <div ref={grid} className="variant-grid" role="group" tabIndex={-1} aria-label={t('variant.grid')}>
      <ErrorBanner message={error ?? reactivation.error} />
      {thirds.length > 0 && (
        <label className="field">
          <span className="label">{axisName(3)}</span>
          <select className="cell-input" value={thirdValue?.valueId ?? ''} onChange={(e) => setThird(Number(e.target.value))}>
            {thirds.map((v) => (
              <option key={v.valueId} value={v.valueId}>
                {v.name}
              </option>
            ))}
          </select>
        </label>
      )}
      {isManager && cells.some((cell) => inactiveOf(cell) !== undefined) && (
        <label className="check">
          <input type="checkbox" checked={showsInactive} onChange={(e) => setShowsInactive(e.target.checked)} />
          {t('variant.showInactive')}
        </label>
      )}
      {shownRows.length === 0 ? (
        <p className="muted">{t('variant.allInactive')}</p>
      ) : (
        <div className="table-scroll">
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{axisName(1)}</th>
                {shownColumns.map((c) => (
                  <th key={c?.valueId ?? 0} scope="col">
                    {c?.name ?? t('variant.quantity')}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {shownRows.map((r) => (
                <tr key={r.valueId}>
                  <th scope="row">{r.name}</th>
                  {shownColumns.map((c) => {
                    const cell = cellOf(r, c, thirdValue);
                    const inactive = inactiveOf(cell);
                    return (
                      <td key={c?.valueId ?? 0}>
                        {hasInput(cell) && (
                          <input
                            className="cell-input num"
                            inputMode="decimal"
                            value={quantityOf(cell)}
                            placeholder={variants.has(cell.key) ? undefined : t('variant.new')}
                            aria-invalid={isUnreadable(cell)}
                            aria-label={cell.name}
                            onChange={(e) => {
                              clearErrors();
                              setTyped({ ...typed, [cell.key]: { name: cell.name, quantity: e.target.value } });
                            }}
                          />
                        )}
                        {inactive !== undefined && isManager && isShown(cell) && (
                          <button
                            type="button"
                            className="btn ghost small"
                            disabled={reactivation.busy}
                            aria-label={t('variant.reactivateNamed', { name: cell.name })}
                            onClick={() => reactivate(inactive)}
                          >
                            {t('variant.reactivate')}
                          </button>
                        )}
                        {!isShown(cell) && (
                          <span className="muted" title={t('variant.inactive')}>
                            {t('common.none')}
                          </span>
                        )}
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {gone.length > 0 && (
        <div className="banner warn" role="alert">
          {t('variant.gone', { names: gone.map(([, { name, quantity }]) => `${name} (${quantity.trim()})`).join(', ') })}{' '}
          <button
            type="button"
            className="btn ghost small"
            onClick={() => {
              setTyped(Object.fromEntries(Object.entries(typed).filter(([key]) => !gone.some(([lost]) => lost === key))));
              grid.current?.focus();
            }}
          >
            {t('variant.dropGone')}
          </button>
        </div>
      )}
      <div className="form-footer">
        <button
          type="button"
          className="btn primary"
          disabled={busy || filled.length === 0 || unreadable.length > 0 || gone.length > 0}
          onClick={() => void apply()}
        >
          {t('variant.apply', { count: filled.length })}
        </button>
        <p role="status" className="field-error">
          {unreadable.length > 0 && t('variant.unreadable', { names: unreadable.map((cell) => cell.name).join(', ') })}
        </p>
      </div>
    </div>
  );
}

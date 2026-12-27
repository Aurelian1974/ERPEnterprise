import { useMemo, useState } from 'react';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { t } from '../i18n';
import { problemText } from '../purchasing/purchasingApi';
import { useItemVariants } from './modelApi';
import { decimalForApi, typedNumber } from '../format/typedNumber';

/** O linie de document pe varianta: valorile axelor si cantitatea (șir, conform regulii JSON pentru cantități). */
export type VariantGridLine = {
  readonly variantId: number;
  readonly value1: number | null;
  readonly value2: number | null;
  readonly value3: number | null;
  readonly quantity: string;
};

/**
 * Grila de introducere a variantelor într-un document (Nucleu 3.3.1, §15): primul slot pe rânduri, al doilea pe coloane (al treilea slot, dacă există, se alege deasupra).
 * Fiecare celulă cu cantitate cere varianta de la server (o creează la prima utilizare, dacă familia o permite) și întoarce liniile completate prin onApply.
 */
export function VariantGrid({
  itemId,
  onApply,
  onCancel,
}: {
  readonly itemId: number;
  readonly onApply: (lines: readonly VariantGridLine[]) => void;
  readonly onCancel: () => void;
}) {
  const page = useItemVariants(itemId);
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  const [third, setThird] = useState<number | null>(null);
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const exclusive = useExclusive();
  const guard = useDraftGuard(quantities);

  const slots = page.data?.slots ?? [];
  const allowed = useMemo(() => page.data?.allowed ?? [], [page.data]);
  const rows = useMemo(() => allowed.filter((a) => a.slot === 1), [allowed]);
  const columns = useMemo(() => allowed.filter((a) => a.slot === 2), [allowed]);
  const thirds = useMemo(() => allowed.filter((a) => a.slot === 3), [allowed]);
  if (page.data === undefined) {
    return page.isError ? (
      <LoadError message={problemText(page.error)} onRetry={() => void page.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const thirdValue = slots.some((s) => s.slot === 3) ? (third ?? thirds[0]?.valueId ?? null) : null;
  const key = (row: number, column: number | null) => `${row}:${column ?? 0}:${thirdValue ?? 0}`;
  const filled = Object.entries(quantities).filter(([, q]) => typedNumber(q) > 0);

  // Cantitatea care nu se poate citi oprește adăugarea, altfel varianta ei ar lipsi fără niciun mesaj.
  const isUnreadable = Object.values(quantities).some((q) => q.trim() !== '' && Number.isNaN(typedNumber(q)));

  const apply = exclusive(async () => {
    setError(undefined);
    setBusy(true);
    try {
      const lines: VariantGridLine[] = [];
      for (const [cell, quantity] of filled) {
        const [r, c, th] = cell.split(':').map(Number);
        const ensured = unwrap(
          await api.POST('/api/core/items/{id}/variants/ensure', {
            params: { path: { id: itemId } },
            body: { itemId, value1: r ?? null, value2: c === 0 ? null : (c ?? null), value3: th === 0 ? null : (th ?? null) },
          }),
        );
        lines.push({
          variantId: ensured.variantId,
          value1: r ?? null,
          value2: c === 0 ? null : (c ?? null),
          value3: th === 0 ? null : (th ?? null),
          quantity: decimalForApi(quantity),
        });
      }
      guard.markClean();
      onApply(lines);
    } catch (e) {
      setError(problemText(e));
    } finally {
      setBusy(false);
    }
  });

  const nameOf = (slot: number, valueId: number) => allowed.find((a) => a.slot === slot && a.valueId === valueId)?.name ?? String(valueId);

  return (
    <div className="variant-grid" role="group" aria-label={t('variant.grid')}>
      {error !== undefined && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {thirds.length > 0 && (
        <label className="field">
          <span className="label">{slots.find((s) => s.slot === 3)?.attributeName}</span>
          <select className="cell-input" value={thirdValue ?? ''} onChange={(e) => setThird(Number(e.target.value))}>
            {thirds.map((v) => (
              <option key={v.valueId} value={v.valueId}>
                {v.name}
              </option>
            ))}
          </select>
        </label>
      )}
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{slots.find((s) => s.slot === 1)?.attributeName}</th>
            {columns.length === 0 ? (
              <th scope="col">{t('variant.quantity')}</th>
            ) : (
              columns.map((c) => (
                <th key={c.valueId} scope="col">
                  {nameOf(2, c.valueId)}
                </th>
              ))
            )}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.valueId}>
              <th scope="row">{nameOf(1, r.valueId)}</th>
              {(columns.length === 0 ? [null] : columns.map((c) => c.valueId)).map((c) => (
                <td key={c ?? 0}>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={quantities[key(r.valueId, c)] ?? ''}
                    aria-invalid={(quantities[key(r.valueId, c)] ?? '').trim() !== '' && Number.isNaN(typedNumber(quantities[key(r.valueId, c)] ?? ''))}
                    aria-label={`${nameOf(1, r.valueId)}${c === null ? '' : ` ${nameOf(2, c)}`}`}
                    onChange={(e) => setQuantities({ ...quantities, [key(r.valueId, c)]: e.target.value })}
                  />
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      <div className="form-footer">
        <button type="button" className="btn ghost" onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy || filled.length === 0 || isUnreadable} onClick={() => void apply()}>
          {t('variant.apply', { count: filled.length })}
        </button>
      </div>
    </div>
  );
}

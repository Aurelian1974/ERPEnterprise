import { useState } from 'react';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { t } from '../i18n';
import { searchRecoveryVariants, useRecoveryWarehouses, type RecoveryDraft, type RecoveryState } from './disposalsApi';

/** Editorul materialelor recuperate: gestiunea, căutarea materialului după cod și liniile cu cantitatea și prețul. */
export function RecoveryEditor({
  value,
  onChange,
  canSave,
}: {
  readonly value: RecoveryState;
  readonly onChange: (next: RecoveryState) => void;
  readonly canSave: boolean;
}) {
  const [material, setMaterial] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const warehouses = useRecoveryWarehouses(canSave || value.recoveries.length > 0);

  const addMaterial = async () => {
    setError(undefined);
    setBusy(true);
    try {
      const found = await searchRecoveryVariants(material.trim());
      const exact = found.find((v) => v.code.toUpperCase() === material.trim().toUpperCase()) ?? (found.length === 1 ? found[0] : undefined);
      if (exact === undefined) {
        setError(t(found.length === 0 ? 'fa.imf.materialNotFound' : 'fa.imf.materialAmbiguous'));
        return;
      }
      if (!value.recoveries.some((r) => r.itemVariantId === exact.id)) {
        onChange({
          ...value,
          recoveries: [
            ...value.recoveries,
            { itemVariantId: exact.id, label: `${exact.code} · ${exact.name}`, uomCode: exact.uomCode, qty: '', unitPrice: '' },
          ],
        });
      }
      setMaterial('');
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const setRecovery = (index: number, patch: Partial<RecoveryDraft>) =>
    onChange({ ...value, recoveries: value.recoveries.map((r, i) => (i === index ? { ...r, ...patch } : r)) });

  return (
    <fieldset disabled={!canSave}>
      <legend>{t('fa.imf.recoveries')}</legend>
      <div className="cols3">
        <label className="stacked">
          {t('fa.imf.warehouse')}
          <select
            className="cell-input"
            value={value.warehouseId ?? ''}
            onChange={(e) => onChange({ ...value, warehouseId: e.target.value === '' ? null : Number(e.target.value) })}
          >
            <option value="">—</option>
            {(warehouses.data ?? []).map((w) => (
              <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
            ))}
          </select>
        </label>
        {canSave && (
          <>
            <label className="stacked">
              {t('fa.imf.materialCode')}
              <input
                className="cell-input mono"
                value={material}
                maxLength={50}
                onChange={(e) => setMaterial(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && material.trim() !== '') {
                    e.preventDefault();
                    void addMaterial();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || material.trim() === ''} onClick={() => void addMaterial()}>
                {t('fa.imf.addMaterial')}
              </button>
            </div>
          </>
        )}
      </div>
      <ErrorBanner message={error} />
      {value.recoveries.length === 0 && <p className="muted small">{t('fa.imf.noRecoveries')}</p>}
      {value.recoveries.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.imf.material')}</th>
              <th scope="col">{t('fa.imf.qty')}</th>
              <th scope="col">{t('fa.imf.unitPrice')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {value.recoveries.map((r, i) => (
              <tr key={r.itemVariantId}>
                <td>{r.label}</td>
                <td>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={r.qty}
                    aria-label={`${t('fa.imf.qty')} ${r.label}`}
                    onChange={(e) => setRecovery(i, { qty: e.target.value })}
                  />{' '}
                  {r.uomCode}
                </td>
                <td>
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={r.unitPrice}
                    aria-label={`${t('fa.imf.unitPrice')} ${r.label}`}
                    onChange={(e) => setRecovery(i, { unitPrice: e.target.value })}
                  />
                </td>
                <td>
                  <button type="button" className="btn ghost" onClick={() => onChange({ ...value, recoveries: value.recoveries.filter((_, j) => j !== i) })}>
                    {t('fa.bmf.remove')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('fa.imf.recoveriesHint')}</p>
    </fieldset>
  );
}

import { useState } from 'react';
import { problemMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { useToastAction } from '../components/useServerAction';
import { nomenclatureApi, useCpvSearch } from '../config/eInvoiceNomenclatureApi';
import { t } from '../i18n';
import { itemKeys } from './itemApi';

/**
 * Codul CPV al articolului (V5.5, BT-158 cu schema STI pe e-Factura catre autoritati): cautare in vocabularul CPV 2008 si salvare imediata, separat de
 * restul fisei: ce e scris si nesalvat in ea ramane peste reincarcare (`useMergedForm`).
 */
export function ItemCpvField({
  itemId,
  code,
  name,
  disabled,
}: {
  readonly itemId: number;
  readonly code: string | null;
  readonly name: string | null;
  readonly disabled: boolean;
}) {
  const [query, setQuery] = useState('');
  const { busy, run } = useToastAction(itemKeys.detail(itemId));
  const found = useCpvSearch(query);

  const save = (value: string | null) =>
    run(
      () => nomenclatureApi.setItemCpv(itemId, value),
      'item.cpvSet',
      () => setQuery(''),
    );

  return (
    <div className="field span2">
      <span className="label">{t('item.cpv')}</span>
      <span className="readonly">
        {code === null ? (
          t('common.none')
        ) : (
          <>
            <span className="mono">{code}</span> · {name}
          </>
        )}
        {code !== null && !disabled && (
          <button type="button" className="btn ghost small" disabled={busy} onClick={() => void save(null)}>
            {t('item.cpvClear')}
          </button>
        )}
      </span>
      {!disabled && (
        <>
          <input
            className="cell-input"
            value={query}
            placeholder={t('item.cpvSearch')}
            aria-label={t('item.cpvSearch')}
            onChange={(e) => setQuery(e.target.value)}
          />
          {found.isLoadingError && <LoadError message={problemMessage(found.error)} onRetry={() => void found.refetch()} />}
          {query.trim().length >= 2 &&
            found.data !== undefined &&
            (found.data.length === 0 ? (
              <span className="muted small">{t('item.cpvNone')}</span>
            ) : (
              <ul className="plain small cpv-results" aria-label={t('item.cpv')}>
                {found.data.map((c) => (
                  <li key={c.code}>
                    <button type="button" className="link" disabled={busy} onClick={() => void save(c.code)}>
                      <span className="mono">{c.code}</span> · {c.nameRo}
                    </button>
                  </li>
                ))}
              </ul>
            ))}
        </>
      )}
      <span className="muted small">{t('item.cpvHelp')}</span>
    </div>
  );
}

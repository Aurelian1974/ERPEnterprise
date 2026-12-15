import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useNotifier } from '../components/Notifier';
import { nomenclatureApi, useCpvSearch } from '../config/eInvoiceNomenclatureApi';
import { t } from '../i18n';
import { itemKeys } from './itemApi';

/**
 * Codul CPV al articolului (V5.5, BT-158 cu schema STI pe e-Factura catre autoritati): cautare in vocabularul CPV 2008 si salvare imediata, separat de
 * restul fisei (articolul nu trebuie sa aiba modificari nesalvate: reincarcarea fisei le-ar pierde).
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
  const [busy, setBusy] = useState(false);
  const found = useCpvSearch(query);
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  const save = async (value: string | null) => {
    setBusy(true);
    try {
      await nomenclatureApi.setItemCpv(itemId, value);
      setQuery('');
      await queryClient.invalidateQueries({ queryKey: itemKeys.detail(itemId) });
      notify(t('item.cpvSet'));
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      setBusy(false);
    }
  };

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

import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { inUseKeys, inUseSheetApi, unconfirmedIds, useMyInUseItems } from './inUseApi';
import { SheetBody } from './InUseSheetPage';
import { useExclusive } from '../components/useExclusive';

/**
 * „Bunurile mele” (pasul M6.5, decizia 8 din M6): obiectele de inventar și mijloacele fixe ale angajatului utilizatorului, cu confirmarea primirii
 * (o confirmare pe poziție și pe an, folosită la inventariere).
 */
export function MyInUsePage() {
  const exclusive = useExclusive();
  const mine = useMyInUseItems();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const confirm = exclusive(async (ids: readonly number[] | null) => {
    setBusy(true);
    setError(undefined);
    try {
      const result = await inUseSheetApi.confirm(ids);
      await queryClient.invalidateQueries({ queryKey: inUseKeys.all });
      notify(t('fa.mine.confirmed', { count: result.confirmed }));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });
  const open = mine.data === undefined ? [] : unconfirmedIds(mine.data.positions);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faMyItems')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faMyItems')}</h1>
          <div className="sub2">{t('fa.mine.subtitle')}</div>
        </div>
        {open.length > 0 && (
          <div className="actions">
            <button type="button" className="btn primary" disabled={busy} onClick={() => void confirm(null)}>
              {t('fa.mine.confirmAll')}
            </button>
          </div>
        )}
      </div>
      <ErrorBanner message={error} />
      {mine.isError && mine.data === undefined && <LoadError message={mine.error.message} onRetry={() => void mine.refetch()} />}
      {mine.data !== undefined && (
        <SheetBody
          sheet={mine.data}
          busy={mine.isFetching}
          actions={(id, confirmed) =>
            confirmed === null && (
              <button type="button" className="btn ghost sm" disabled={busy} onClick={() => void confirm([id])}>
                {t('fa.mine.confirm')}
              </button>
            )
          }
        />
      )}
    </div>
  );
}

import { useMemo, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { downloadFile } from '../api/download';
import { ApiError, problemMessage, withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { money } from './DocumentParts';
import { useDocumentLookups } from './documentsApi';
import { quantityText, sumAmounts } from '../format/money';
import { countKeys, type AssetCount } from './countApi';
import {
  allowedResolutions,
  DIFF,
  differenceKey,
  differencesApi,
  draftOf,
  RES,
  resolutionBody,
  resolutionProblem,
  useDifferences,
  type Difference,
  type ResolutionDraft,
} from './differencesApi';
import { useAssetGroups } from './fixedAssetsApi';
import { useExclusive } from '../components/useExclusive';
import { useUnsavedChanges } from '../components/UnsavedChanges';

const diffKey = (k: number) => `fa.diff.kind.${String(k)}` as TextKey;
const resKey = (k: number) => `fa.diff.res.${String(k)}` as TextKey;
/** Bunul unei diferențe, cum e scris pe rând. */
const assetText = (d: Difference) => `${d.labelCode ?? ''} ${d.name ?? ''}`.trim();

/**
 * Diferențele inventarului (m7-03, pasul M7.3): lista cu filtrele (toate, de rezolvat, mijloace fixe, obiecte de inventar), rezolvarea fiecăreia
 * (imputarea, valoarea justă și grupa plusului, motivul), salvarea, validarea care generează ciornele, închiderea după validarea lor și procesul-verbal.
 * Validarea cere locațiile încheiate (plan 5.3, punctul 6); cu dreptul de forțare, după refuz se poate valida cu motiv.
 */
export function CountDifferences({ count }: { readonly count: AssetCount }) {
  const exclusive = useExclusive();
  const editable = count.status === 2;
  const differences = useDifferences(count.id, count.status >= 2 && count.status <= 4);
  const lookups = useDocumentLookups();
  const groups = useAssetGroups();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [drafts, setDrafts] = useState<Record<string, ResolutionDraft>>({});
  const [filter, setFilter] = useState<'all' | 'open' | 'assets' | 'inUse'>('all');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const [unfinished, setUnfinished] = useState(false);
  const [unfinishedReason, setUnfinishedReason] = useState('');
  const user = useCurrentUser();
  const canForce = user.data?.permissions.includes('FixedAssets.Count.ForceUnfinished') ?? false;
  const employees = lookups.data?.employees ?? [];
  const groupList = useMemo(() => (groups.data ?? []).filter((g) => g.isActive), [groups.data]);
  const rows = differences.data ?? [];
  const draftFor = (d: Difference) => drafts[differenceKey(d)] ?? draftOf(d);
  const changed = rows.filter((d) => {
    const mine = drafts[differenceKey(d)];
    // O rezolvare aleasa si apoi scoasa, pe un rand nerezolvat, nu e o modificare: nu are ce se trimite.
    return mine !== undefined && !(mine.resolutionKind === null && d.resolutionKind === null) && JSON.stringify(mine) !== JSON.stringify(draftOf(d));
  });
  const guard = useUnsavedChanges(editable && changed.length > 0);
  const problems = changed.map((d) => resolutionProblem(d, draftFor(d))).filter((p) => p !== undefined);
  const open = rows.filter((d) => draftFor(d).resolutionKind === null).length;
  const shown = rows.filter(
    (d) => filter === 'all' || (filter === 'open' ? draftFor(d).resolutionKind === null : filter === 'assets' ? d.lineKind === 1 : d.lineKind === 2),
  );
  const set = (d: Difference, change: Partial<ResolutionDraft>) => setDrafts({ ...drafts, [differenceKey(d)]: { ...draftFor(d), ...change } });

  const run = exclusive(async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      guard.markClean();
      setUnfinished(false);
      setUnfinishedReason('');
      setDrafts({});
      await queryClient.invalidateQueries({ queryKey: countKeys.all });
      notify(t(done));
    } catch (e) {
      setUnfinished(e instanceof ApiError && e.code === 'FA_COUNT_LOCATIONS_UNFINISHED');
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  });

  if (differences.isError && differences.data === undefined) {
    return <LoadError message={differences.error.message} onRetry={() => void differences.refetch()} />;
  }
  const missingValue = sumAmounts(rows.filter((d) => d.differenceKind === DIFF.MISSING && d.lineKind !== 3).map((d) => d.bookValue));
  return (
    <section aria-label={t('fa.diff.title')} aria-busy={differences.isFetching}>
      <h3>{t('fa.diff.title')}</h3>
      <p className="muted small">{t('fa.diff.summary', { count: rows.length, open, missing: money(missingValue) })}</p>
      <div className="chips-row">
        {(['all', 'open', 'assets', 'inUse'] as const).map((f) => (
          <button key={f} type="button" className={filter === f ? 'chip on' : 'chip'} onClick={() => setFilter(f)}>
            {t(`fa.diff.filter.${f}` as TextKey)}
          </button>
        ))}
      </div>
      <ErrorBanner message={error} />
      {rows.length === 0 && <p className="muted">{t('fa.diff.none')}</p>}
      {shown.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.diff.kind')}</th>
              <th scope="col">{t('fa.diff.asset')}</th>
              <th scope="col" className="num">
                {t('fa.diff.quantity')}
              </th>
              <th scope="col" className="num">
                {t('fa.inv.bookValue')}
              </th>
              <th scope="col">{t('fa.diff.resolution')}</th>
              <th scope="col">{t('fa.diff.document')}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((d) => {
              const r = draftFor(d);
              const problem = drafts[differenceKey(d)] === undefined ? undefined : resolutionProblem(d, r);
              const where =
                d.differenceKind === DIFF.OTHER
                  ? t('fa.diff.moved', { from: d.expectedLocationName ?? '—', to: d.foundLocationName ?? '—' })
                  : [d.expectedLocationName ?? d.foundLocationName, d.expectedEmployeeName].filter(Boolean).join(' · ');
              return (
                <tr key={differenceKey(d)} className={r.resolutionKind === null ? 'warnr' : undefined}>
                  <td>
                    {t(diffKey(d.differenceKind))}
                    {d.condition !== null && d.differenceKind === DIFF.CONDITION ? ` · ${t(`fa.scan.condition.${String(d.condition)}` as TextKey)}` : ''}
                  </td>
                  <td>
                    {assetText(d)}
                    <div className="muted small">{where}</div>
                  </td>
                  <td className="num">{quantityText(d.quantity)}</td>
                  <td className="num">{d.bookValue === null ? '—' : money(d.bookValue)}</td>
                  <td>
                    {editable ? (
                      <div className="scan-detail">
                        <select
                          className="cell-input"
                          aria-label={t('fa.diff.resolution')}
                          value={r.resolutionKind ?? ''}
                          onChange={(e) => set(d, { resolutionKind: e.target.value === '' ? null : Number(e.target.value) })}
                        >
                          <option value="">{t('fa.diff.choose')}</option>
                          {allowedResolutions(d).map((k) => (
                            <option key={k} value={k}>
                              {t(resKey(k))}
                            </option>
                          ))}
                        </select>
                        {r.resolutionKind === RES.CHARGED && (
                          <>
                            <select
                              className="cell-input"
                              aria-label={t('fa.diff.chargeEmployee')}
                              value={r.chargeEmployeeId ?? ''}
                              onChange={(e) => set(d, { chargeEmployeeId: e.target.value === '' ? null : Number(e.target.value) })}
                            >
                              <option value="">{t('fa.diff.chargeEmployee')}</option>
                              {employees.map((e) => (
                                <option key={e.id} value={e.id}>
                                  {e.name}
                                </option>
                              ))}
                            </select>
                            <input
                              className="cell-input num"
                              inputMode="decimal"
                              aria-label={t('fa.diff.chargeAmount')}
                              placeholder={t('fa.diff.chargeAmount')}
                              value={r.chargeAmount}
                              onChange={(e) => set(d, { chargeAmount: e.target.value })}
                            />
                          </>
                        )}
                        {r.resolutionKind === RES.SURPLUS && d.differenceKind === DIFF.EXTRA && (
                          <>
                            <select
                              className="cell-input"
                              aria-label={t('fa.diff.group')}
                              value={r.assetGroupId ?? ''}
                              onChange={(e) => set(d, { assetGroupId: e.target.value === '' ? null : Number(e.target.value) })}
                            >
                              <option value="">{t('fa.diff.group')}</option>
                              {groupList.map((g) => (
                                <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
                              ))}
                            </select>
                            <input
                              className="cell-input num"
                              inputMode="decimal"
                              aria-label={t('fa.diff.fairValue')}
                              placeholder={t('fa.diff.fairValue')}
                              value={r.fairValue}
                              onChange={(e) => set(d, { fairValue: e.target.value })}
                            />
                          </>
                        )}
                        {r.resolutionKind === RES.IMPAIRMENT && (
                          <input
                            className="cell-input num"
                            inputMode="decimal"
                            aria-label={t('fa.diff.recoverable')}
                            placeholder={t('fa.diff.recoverable')}
                            value={r.fairValue}
                            onChange={(e) => set(d, { fairValue: e.target.value })}
                          />
                        )}
                        {r.resolutionKind !== null && (
                          <input
                            className="cell-input"
                            maxLength={500}
                            aria-label={t('fa.diff.reason')}
                            placeholder={t('fa.diff.reason')}
                            value={r.reason}
                            onChange={(e) => set(d, { reason: e.target.value })}
                          />
                        )}
                        {problem !== undefined && <span className="error-text">{t(problem as TextKey)}</span>}
                      </div>
                    ) : (
                      <>
                        {r.resolutionKind === null ? '—' : t(resKey(r.resolutionKind))}
                        {d.chargeEmployeeName !== null && ` · ${d.chargeEmployeeName} ${money(d.chargeAmount ?? 0)}`}
                        {d.fairValue !== null &&
                          ` · ${t(d.resolutionKind === RES.IMPAIRMENT ? 'fa.diff.recoverable' : 'fa.diff.fairValue')} ${money(d.fairValue)}`}
                        {d.reason !== null && <div className="muted small">{d.reason}</div>}
                      </>
                    )}
                  </td>
                  <td>{d.documentId === null ? '—' : `${d.documentNumber ?? t('fa.diff.draft')}${d.documentValidated === true ? ' ✓' : ''}`}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      <div className="actions">
        <button
          type="button"
          className="btn ghost"
          onClick={() => void downloadFile(`/api/fixed-assets/asset-counts/${String(count.id)}/report`, {}, 'proces-verbal-inventariere.pdf')}
        >
          {t('fa.diff.report')}
        </button>
        {editable && (
          <button
            type="button"
            className="btn"
            disabled={busy || changed.length === 0 || problems.length > 0}
            onClick={() =>
              void run(
                () =>
                  withShownRows(
                    differencesApi.resolve(
                      count.id,
                      changed.map((d) => resolutionBody(d, draftFor(d))),
                    ),
                    changed,
                    assetText,
                  ),
                'fa.diff.saved',
              )
            }
          >
            {t('fa.diff.save')}
          </button>
        )}
        {editable && (
          <button
            type="button"
            className="btn primary"
            disabled={busy || changed.length > 0}
            onClick={() => void run(() => differencesApi.validate(count.id, count.rowVersion), 'fa.diff.validated')}
          >
            {t('fa.diff.validate')}
          </button>
        )}
        {count.status === 3 && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => differencesApi.close(count.id, count.rowVersion), 'fa.diff.closed')}
          >
            {t('fa.diff.close')}
          </button>
        )}
      </div>
      {editable && unfinished && canForce && (
        <div className="banner warn">
          <p className="small">{t('fa.diff.unfinishedHelp')}</p>
          <label className="block">
            {t('fa.diff.unfinishedReason')}
            <textarea className="cell-input" rows={2} maxLength={500} value={unfinishedReason} onChange={(e) => setUnfinishedReason(e.target.value)} />
          </label>
          <button
            type="button"
            className="btn"
            disabled={busy || changed.length > 0 || unfinishedReason.trim() === ''}
            onClick={() => void run(() => differencesApi.validate(count.id, count.rowVersion, unfinishedReason.trim()), 'fa.diff.validated')}
          >
            {t('fa.diff.validateUnfinished')}
          </button>
        </div>
      )}
    </section>
  );
}

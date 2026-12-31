import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { errorMessage, unwrap, withShownRows } from '../api/problem';
import type { components } from '../api/schema';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';

type Page = components['schemas']['DefaultDimensionPageDto'];
type Rule = { readonly valueId: number | null; readonly posting: number | null };
type Row = Rule & { readonly dimensionType: string; readonly typeName: string };

/** Sursa dimensiunilor implicite: 1 partener, 2 articol, 3 locatie. */
export type DimensionSource = 1 | 2 | 3;

const key = (source: DimensionSource, id: number) => ['core', 'default-dimensions', source, id] as const;

/** Randurile de trimis: doar tipurile cu regula; regula fixa fara valoare intoarce tipul care o incalca. */
export function defaultsToSave(rows: readonly Row[]): { dimensionType: string; dimensionValueId: number | null; valuePosting: number }[] | string {
  const invalid = rows.find((r) => r.posting === 3 && r.valueId === null);
  if (invalid !== undefined) {
    return invalid.typeName;
  }
  return rows.filter((r) => r.posting !== null).map((r) => ({ dimensionType: r.dimensionType, dimensionValueId: r.valueId, valuePosting: r.posting ?? 1 }));
}

/**
 * Dimensiunile implicite ale unui partener, articol sau locatii pe firma curenta (02.01, 3.6 punctul 14): pentru fiecare tip activ,
 * valoarea propusa pe documente si regula (optionala, obligatorie, fixa). Documentele le iau automat si le verifica la validare.
 */
export function DefaultDimensionsTab({
  source,
  sourceId,
  active,
  canManage,
}: {
  readonly source: DimensionSource;
  readonly sourceId: number;
  readonly active: boolean;
  readonly canManage: boolean;
}) {
  const query = useQuery({
    queryKey: key(source, sourceId),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/core/default-dimensions/{source}/{sourceId}', { params: { path: { source, sourceId } }, signal })),
    enabled: active,
  });
  if (query.data === undefined) {
    return query.isError ? (
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return <Editor key={`${source}-${sourceId}`} source={source} sourceId={sourceId} page={query.data} readAt={query.dataUpdatedAt} canManage={canManage} />;
}

function Editor({
  source,
  sourceId,
  page,
  readAt,
  canManage,
}: {
  readonly source: DimensionSource;
  readonly sourceId: number;
  readonly page: Page;
  readonly readAt: number;
  readonly canManage: boolean;
}) {
  const rules: Record<string, Rule> = Object.fromEntries(
    page.rows.map((r) => [r.dimensionType, { valueId: r.dimensionValueId ?? null, posting: r.valuePosting ?? null }]),
  );
  // Serverul nu tine o versiune a regulilor si le inlocuieste pe toate, deci ecranul opreste salvarea peste modificarea altcuiva (UI-18).
  const { draft, isDirty, isChanged, set, saved, reset } = useMergedDraft(rules, null, undefined, canManage, readAt);
  const { busy, error, setError, run } = useServerAction(key(source, sourceId));
  useConflictError(isChanged, setError);
  const rows: Row[] = page.rows.map((r) => {
    const rule = draft[r.dimensionType];
    return { dimensionType: r.dimensionType, typeName: r.typeName, valueId: rule?.valueId ?? null, posting: rule?.posting ?? null };
  });
  const change = ({ dimensionType, valueId, posting }: Row) => set({ [dimensionType]: { valueId, posting } });

  const save = () => {
    const body = defaultsToSave(rows);
    if (typeof body === 'string') {
      setError(t('defdim.fixedNeedsValue', { type: body }));
      return;
    }
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () =>
        withShownRows(
          async () =>
            unwrap(
              await api.PUT('/api/core/default-dimensions/{source}/{sourceId}', {
                params: { path: { source, sourceId } },
                body: { source, sourceId, rows: body },
              }),
            ),
          body,
          (r) => rows.find((x) => x.dimensionType === r.dimensionType)?.typeName,
        ),
      'common.saved',
      () => saved(draft),
    );
  };

  return (
    <div className="tab-body">
      <ErrorBanner message={error} />
      <table className="simple">
        <thead>
          <tr>
            <th scope="col">{t('defdim.type')}</th>
            <th scope="col">{t('defdim.value')}</th>
            <th scope="col">{t('defdim.rule')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.dimensionType}>
              <td>{r.typeName}</td>
              <td>
                <select
                  className="cell-input"
                  aria-label={`${r.typeName}: ${t('defdim.value')}`}
                  value={r.valueId ?? ''}
                  disabled={!canManage}
                  onChange={(e) => change({ ...r, valueId: e.target.value === '' ? null : Number(e.target.value), posting: r.posting ?? 1 })}
                >
                  <option value="">{t('defdim.noValue')}</option>
                  {page.values
                    .filter((v) => v.dimensionType === r.dimensionType)
                    .map((v) => (
                      <option key={v.id} value={v.id}>
                        {v.code} · {v.name}
                      </option>
                    ))}
                </select>
              </td>
              <td>
                <select
                  className="cell-input"
                  aria-label={`${r.typeName}: ${t('defdim.rule')}`}
                  value={r.posting ?? ''}
                  disabled={!canManage}
                  onChange={(e) => change({ ...r, posting: e.target.value === '' ? null : Number(e.target.value) })}
                >
                  <option value="">{t('defdim.posting.none')}</option>
                  {[1, 2, 3].map((p) => (
                    <option key={p} value={p}>
                      {t(`defdim.posting.${p}` as TextKey)}
                    </option>
                  ))}
                </select>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="banner dashed small">{t(`defdim.hint.${source}` as TextKey)}</p>
      {canManage && (
        <div className="form-footer">
          <span />
          <div className="actions">
            {isDirty && (
              <button
                type="button"
                className="btn ghost"
                disabled={busy}
                onClick={() => {
                  reset();
                  setError(undefined);
                }}
              >
                {t('common.cancel')}
              </button>
            )}
            <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </div>
  );
}

import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { Lock } from 'lucide-react';
import { errorMessage } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import {
  formatNumber,
  precisionApi,
  precisionKeys,
  previewLine,
  ROUNDING_MODES,
  usePrecisionPolicies,
  type PrecisionPage,
  type PrecisionPolicy,
} from './precisionApi';

const DIGITS = [0, 1, 2, 3, 4, 5, 6] as const;
const EXAMPLE = { quantity: 3.25, price: 12.345678 };

/**
 * Configurare › Precizie (02.01, 3.5; macheta 07d): politicile de zecimale (pret, cantitate; valoarea fixa 2), unde se aplica
 * (firmele, articolele cu zecimale proprii) si previzualizarea pe un exemplu. Schimbarea afecteaza doar documentele noi.
 */
export function PrecisionTab() {
  const query = usePrecisionPolicies();
  const data = query.data;
  const { selected, current: currentId, select, set } = useGuardedSelection<number, 'new'>(data?.policies.map((p) => p.id) ?? [], NEW_MODE);
  if (data === undefined) {
    return query.isError ? (
      <LoadError message={errorMessage(query.error)} onRetry={() => void query.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const policy = data.policies.find((p) => p.id === currentId);

  return (
    <div className="dimensions-layout precision-layout">
      <section className="card dimension-types" aria-labelledby="precision-list-title">
        <div className="card-head">
          <h2 id="precision-list-title">{t('precision.policies')}</h2>
          <button type="button" className="btn ghost small" onClick={() => void select('new')}>
            {t('precision.new')}
          </button>
        </div>
        <ul>
          {data.policies.map((p) => (
            <li key={p.id}>
              <button type="button" className={p.id === policy?.id && selected !== 'new' ? 'current' : ''} onClick={() => void select(p.id)}>
                <span>
                  {p.code}
                  {p.isActive ? '' : ` · ${t('dim.inactiveOne')}`}
                </span>
                <span className="muted small">
                  {p.pricePrecision} / {p.quantityPrecision} / {p.amountPrecision}
                </span>
              </button>
            </li>
          ))}
        </ul>
        <p className="muted small">{t('precision.legend')}</p>
      </section>
      {policy === undefined && currentId !== undefined ? (
        // Politica tocmai creata, cat lista nu s-a putut reciti: formularul „nou” ar crea-o inca o data.
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      ) : (
        <PolicyForm key={policy?.id ?? 'new'} page={data} policy={policy} onSaved={set} />
      )}
    </div>
  );
}

function PolicyForm({
  page,
  policy,
  onSaved,
}: {
  readonly page: PrecisionPage;
  readonly policy: PrecisionPolicy | undefined;
  readonly onSaved: (id: number) => void;
}) {
  const { draft, isDirty, set, version, saved, reset } = useMergedDraft(
    {
      code: policy?.code ?? '',
      name: policy?.name ?? '',
      price: policy?.pricePrecision ?? 4,
      quantity: policy?.quantityPrecision ?? 3,
      rounding: policy?.roundingMode ?? 1,
      isActive: policy?.isActive ?? true,
    },
    policy?.rowVersion ?? null,
  );
  const { code, name, price, quantity, rounding, isActive } = draft;
  const { busy, error, setError, run } = useServerAction(precisionKeys.all);
  const companies = page.companies.filter((c) => c.policyId === policy?.id);

  const save = async (active: boolean) => {
    const answers: number[] = [];
    await run(
      () =>
        precisionApi.save({
          id: policy?.id ?? null,
          code: code.trim(),
          name: name.trim(),
          pricePrecision: price,
          quantityPrecision: quantity,
          roundingMode: rounding,
          isActive: active,
          rowVersion: version,
        }),
      'common.saved',
      (answer) => {
        set({ isActive: active });
        saved({ ...draft, isActive: active }, answer.rowVersion);
        answers.push(answer.id);
      },
    );
    answers.forEach(onSaved);
  };

  const digits = (label: string, value: number, change: (n: number) => void) => (
    <div className="field">
      <span className="label">{label}</span>
      <div className="segmented digits" role="radiogroup" aria-label={label}>
        {DIGITS.map((n) => (
          <button key={n} type="button" role="radio" aria-checked={value === n} className={value === n ? 'on' : ''} onClick={() => change(n)}>
            {n}
          </button>
        ))}
      </div>
    </div>
  );

  const rows = [...new Set([2, 4, 6, price])].sort((a, b) => a - b).map((p) => ({ p, line: previewLine(EXAMPLE.quantity, EXAMPLE.price, p, quantity) }));

  return (
    <>
      <section className="card dimension-values" aria-labelledby="precision-form-title">
        <div className="role-editor-head">
          <h2 id="precision-form-title">{policy?.code ?? t('precision.newTitle')}</h2>
          {companies.length > 0 && <span className="muted">{t('precision.defaultFor', { count: companies.length })}</span>}
        </div>
        <ErrorBanner message={error} />
        <div className="grid g2">
          <label className="field">
            <span className="label">{t('field.code')}</span>
            <input className="cell-input" value={code} maxLength={20} onChange={(e) => set({ code: e.target.value.toUpperCase() })} />
          </label>
          <label className="field">
            <span className="label">{t('field.name')}</span>
            <input className="cell-input" value={name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
          </label>
        </div>
        <div className="grid g2">
          {digits(t('precision.price'), price, (n) => set({ price: n }))}
          {digits(t('precision.quantity'), quantity, (n) => set({ quantity: n }))}
          <div className="field">
            <span className="label">{t('precision.amount')}</span>
            <span className="readonly-value">
              2 <Lock size={13} aria-hidden="true" /> {t('precision.amountFixed')}
            </span>
          </div>
          <label className="field">
            <span className="label">{t('precision.rounding')}</span>
            <select className="cell-input" value={rounding} onChange={(e) => set({ rounding: Number(e.target.value) })}>
              {ROUNDING_MODES.map((m) => (
                <option key={m} value={m}>
                  {t(`precision.mode.${m}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        </div>
        <h3 className="section">{t('precision.where')}</h3>
        <p className="banner dashed small">{t('precision.hierarchy')}</p>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('precision.level')}</th>
              <th scope="col">{t('precision.whereCol')}</th>
              <th scope="col">{t('precision.policy')}</th>
            </tr>
          </thead>
          <tbody>
            {page.companies.map((c) => (
              <tr key={c.companyId}>
                <td>{t('dim.company')}</td>
                <td>{c.companyName}</td>
                <td>
                  <span className={c.policyId === policy?.id ? 'pill info' : 'pill'}>{page.policies.find((p) => p.id === c.policyId)?.code ?? '—'}</span>
                </td>
              </tr>
            ))}
            <tr>
              <td>{t('precision.item')}</td>
              <td>{t('precision.itemOverrides', { count: page.itemOverrides })}</td>
              <td className="muted">{t('precision.ownDigits')}</td>
            </tr>
          </tbody>
        </table>
        <div className="form-footer">
          <span className="muted small">{policy === undefined ? '' : t('precision.usedBy', { count: policy.companyCount })}</span>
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
            {policy !== undefined && (
              <button type="button" className="btn ghost" disabled={busy} onClick={() => void save(!isActive)}>
                {isActive ? t('dim.deactivate') : t('dim.activate')}
              </button>
            )}
            <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={() => void save(isActive)}>
              {t('common.save')}
            </button>
          </div>
        </div>
      </section>

      <section className="card dimension-detail" aria-labelledby="precision-preview-title">
        <div className="role-editor-head">
          <h2 id="precision-preview-title">{t('precision.preview')}</h2>
          <span className="muted">{t('precision.previewSub')}</span>
        </div>
        <table className="simple rates-table">
          <thead>
            <tr>
              <th scope="col">{t('precision.decimals')}</th>
              <th scope="col" className="num">
                {t('precision.priceShort')}
              </th>
              <th scope="col" className="num">
                {t('precision.quantityShort')}
              </th>
              <th scope="col" className="num">
                {t('precision.amountShort')}
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map(({ p, line }) => (
              <tr key={p} className={p === price ? 'current' : ''}>
                <td>
                  {p} / {quantity}
                </td>
                <td className="num">{formatNumber(line.price, p)}</td>
                <td className="num">{formatNumber(line.quantity, quantity)}</td>
                <td className="num">{formatNumber(line.amount, 2)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="banner dashed small">{t('precision.example')}</p>
        <p className="banner warn small">{t('precision.onlyNew')}</p>
      </section>
    </>
  );
}

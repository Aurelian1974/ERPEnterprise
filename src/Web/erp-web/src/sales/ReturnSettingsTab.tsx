import { decimalOf } from '../format/money';
import { useMemo, useState } from 'react';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { useReasons, useRunner } from './DocumentParts';
import {
  ReasonKind,
  policyErrors,
  returnSettingsErrors,
  returnsApi,
  useCreditApprovalRules,
  useReturnPolicies,
  useReturnSettings,
  type ReturnPolicy,
  type ReturnSettings,
  type SaveReturnSettings,
} from './returnsApi';
import { errorText, moneyText, numberText, parseNumber } from './salesApi';

const loading = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

/** Configurare › Vanzari › Retururi (v6-08): setarile V6 §3.8, politicile de retur (§3.6) si plafoanele de aprobare ale notelor de credit. */
export function ReturnSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useReturnSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  return (
    <>
      {settings.data === undefined ? loading(settings) : <SettingsForm key={settings.data.rowVersion} initial={settings.data} canSave={canSave} />}
      <PoliciesCard canSave={canSave} />
      <ApprovalRulesCard />
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: ReturnSettings; readonly canSave: boolean }) {
  const baseline = useMemo<SaveReturnSettings>(() => ({ ...initial }), [initial]);
  const baseTexts = useMemo(() => ({ sgrDays: String(initial.sgrReturnLookbackDays), rebateDay: String(initial.rebateSettlementDay) }), [initial]);
  const [draft, setDraft] = useState(baseline);
  const [texts, setTexts] = useState(baseTexts);
  const { busy, error, run } = useRunner();
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline) || JSON.stringify(texts) !== JSON.stringify(baseTexts);
  const { markClean } = useUnsavedChanges(dirty);
  const errors = returnSettingsErrors(texts);
  const invalid = errors.sgrDays || errors.rebateDay;
  const head = (key: string) => (
    <span>
      <strong>{t(`sales.rcfg.${key}` as TextKey)}</strong>
      <span className="muted small block">{t(`sales.rcfg.${key}Help` as TextKey)}</span>
    </span>
  );
  const yesNo = (key: 'returnQualityCheck' | 'autoCreditOnReturn') => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key] ? '1' : '0'} disabled={!canSave} onChange={(e) => setDraft({ ...draft, [key]: e.target.value === '1' })}>
        <option value="1">{t(`sales.rcfg.${key}.1` as TextKey)}</option>
        <option value="0">{t(`sales.rcfg.${key}.0` as TextKey)}</option>
      </select>
    </label>
  );
  return (
    <section className="card">
      <h2>{t('sales.rcfg.title')}</h2>
      <p className="muted small">{t('sales.rcfg.subtitle')}</p>
      {yesNo('returnQualityCheck')}
      {yesNo('autoCreditOnReturn')}
      <label className="setting-row">
        {head('eInvoiceCreditNoteFormat')}
        <select
          className="cell-input"
          value={draft.eInvoiceCreditNoteFormat}
          disabled={!canSave}
          onChange={(e) => setDraft({ ...draft, eInvoiceCreditNoteFormat: Number(e.target.value) })}
        >
          <option value={381}>{t('sales.rcfg.eInvoiceCreditNoteFormat.381')}</option>
          <option value={380}>{t('sales.rcfg.eInvoiceCreditNoteFormat.380')}</option>
        </select>
      </label>
      <label className="setting-row">
        {head('sgrReturnLookbackDays')}
        <span>
          <input
            className="cell-input num"
            inputMode="numeric"
            value={texts.sgrDays}
            disabled={!canSave}
            aria-invalid={errors.sgrDays}
            onChange={(e) => setTexts({ ...texts, sgrDays: e.target.value })}
          />
          {errors.sgrDays && (
            <span className="field-error" role="alert">
              {t('sales.rcfg.err.sgrDays')}
            </span>
          )}
        </span>
      </label>
      <label className="setting-row">
        {head('rebateSettlementDay')}
        <span>
          <input
            className="cell-input num"
            inputMode="numeric"
            value={texts.rebateDay}
            disabled={!canSave}
            aria-invalid={errors.rebateDay}
            onChange={(e) => setTexts({ ...texts, rebateDay: e.target.value })}
          />
          {errors.rebateDay && (
            <span className="field-error" role="alert">
              {t('sales.rcfg.err.rebateDay')}
            </span>
          )}
        </span>
      </label>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button
            type="button"
            className="btn"
            disabled={busy || !dirty}
            onClick={() => {
              setDraft(baseline);
              setTexts(baseTexts);
            }}
          >
            {t('common.cancel')}
          </button>
          <button
            type="button"
            className="btn primary"
            disabled={busy || !dirty || invalid}
            onClick={() =>
              void run(
                () => returnsApi.saveSettings({ ...draft, sgrReturnLookbackDays: Number(texts.sgrDays), rebateSettlementDay: Number(texts.rebateDay) }),
                t('common.saved'),
                markClean,
              )
            }
          >
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

interface PolicyDraft {
  readonly id: number | null;
  readonly code: string;
  readonly name: string;
  readonly maxDays: string;
  readonly requiresApproval: boolean;
  readonly approvalValidDays: string;
  readonly restockingFeePct: string;
  readonly creditMode: number;
  readonly isDefault: boolean;
  readonly isActive: boolean;
  readonly reasonIds: readonly number[];
  readonly rowVersion: string | null;
}

const newPolicy = (): PolicyDraft => ({
  id: null,
  code: '',
  name: '',
  maxDays: '30',
  requiresApproval: false,
  approvalValidDays: '14',
  restockingFeePct: '0',
  creditMode: 1,
  isDefault: false,
  isActive: true,
  reasonIds: [],
  rowVersion: null,
});
const toDraft = (p: ReturnPolicy): PolicyDraft => ({
  id: p.id,
  code: p.code,
  name: p.name,
  maxDays: String(p.maxDays),
  requiresApproval: p.requiresApproval,
  approvalValidDays: String(p.approvalValidDays),
  restockingFeePct: numberText(p.restockingFeePct),
  creditMode: p.creditMode,
  isDefault: p.isDefault,
  isActive: p.isActive,
  reasonIds: p.reasonIds,
  rowVersion: p.rowVersion,
});

function PoliciesCard({ canSave }: { readonly canSave: boolean }) {
  const policies = useReturnPolicies();
  const reasons = useReasons(ReasonKind.customerReturn);
  const [editing, setEditing] = useState<PolicyDraft | undefined>();
  const [show, setShow] = useState(false);
  const { busy, error, run } = useRunner();
  const rows = policies.data ?? [];
  const reasonNames = (ids: readonly number[]) =>
    ids.length === 0 ? t('sales.rcfg.policy.allReasons') : ids.map((id) => reasons.find((r) => r.id === id)?.name ?? `#${id}`).join(', ');
  const errors = editing === undefined ? undefined : policyErrors(editing);
  const save = () => {
    if (editing === undefined || errors === undefined) return;
    setShow(true);
    if (Object.values(errors).some(Boolean)) return;
    void run(
      () =>
        returnsApi.savePolicy({
          id: editing.id,
          code: editing.code.trim(),
          name: editing.name.trim(),
          maxDays: Number(editing.maxDays),
          requiresApproval: editing.requiresApproval,
          approvalValidDays: Number(editing.approvalValidDays),
          restockingFeePct: decimalOf(parseNumber(editing.restockingFeePct)),
          creditMode: editing.creditMode,
          isDefault: editing.isDefault,
          isActive: editing.isActive,
          reasonIds: [...editing.reasonIds],
          rowVersion: editing.rowVersion,
        }),
      t('common.saved'),
      () => {
        setEditing(undefined);
        setShow(false);
      },
    );
  };
  const set = (patch: Partial<PolicyDraft>) => editing !== undefined && setEditing({ ...editing, ...patch });
  return (
    <section className="card">
      <h2>{t('sales.rcfg.policies')}</h2>
      <p className="muted small">{t('sales.rcfg.policiesHelp')}</p>
      {policies.data === undefined ? (
        loading(policies)
      ) : rows.length === 0 ? (
        <p className="muted">{t('sales.rcfg.policy.none')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.rcfg.policy.name')}</th>
              <th scope="col" className="num">
                {t('sales.rcfg.policy.maxDays')}
              </th>
              <th scope="col">{t('sales.rcfg.policy.approval')}</th>
              <th scope="col">{t('sales.rcfg.policy.reasons')}</th>
              <th scope="col" className="num">
                {t('sales.rcfg.policy.fee')}
              </th>
              <th scope="col">{t('sales.rcfg.policy.creditMode')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {rows.map((p) => (
              <tr key={p.id} className={p.isActive ? '' : 'row-off'}>
                <td>
                  {p.code} · {p.name}
                  {p.isDefault && (
                    <>
                      {' '}
                      <span className="pill info">{t('sales.rcfg.policy.default')}</span>
                    </>
                  )}
                  {!p.isActive && (
                    <>
                      {' '}
                      <span className="pill off">{t('common.inactive')}</span>
                    </>
                  )}
                </td>
                <td className="num">{p.maxDays}</td>
                <td>{p.requiresApproval ? t('sales.rcfg.policy.approvalDays', { count: p.approvalValidDays }) : t('common.no')}</td>
                <td>{reasonNames(p.reasonIds)}</td>
                <td className="num">{numberText(p.restockingFeePct)} %</td>
                <td>{t(`sales.rcfg.policy.creditMode.${p.creditMode}` as TextKey)}</td>
                <td className="num">
                  {canSave && (
                    <button
                      type="button"
                      className="btn ghost"
                      disabled={busy}
                      onClick={() => {
                        setEditing(toDraft(p));
                        setShow(false);
                      }}
                    >
                      {t('common.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && editing === undefined && (
        <div className="actions">
          <button
            type="button"
            className="btn"
            onClick={() => {
              setEditing(newPolicy());
              setShow(false);
            }}
          >
            {t('sales.rcfg.policy.add')}
          </button>
        </div>
      )}
      {editing !== undefined && errors !== undefined && (
        <div className="banner info">
          <h3>{t(editing.id === null ? 'sales.rcfg.policy.add' : 'sales.rcfg.policy.edit')}</h3>
          <div className="form-grid">
            <label>
              {t('field.code')} *
              <input className="cell-input" value={editing.code} maxLength={20} onChange={(e) => set({ code: e.target.value })} />
              {show && errors.code && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </label>
            <label>
              {t('field.name')} *
              <input className="cell-input" value={editing.name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
              {show && errors.name && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </label>
            <label>
              {t('sales.rcfg.policy.maxDays')} *
              <input className="cell-input num" inputMode="numeric" value={editing.maxDays} onChange={(e) => set({ maxDays: e.target.value })} />
              {show && errors.maxDays && (
                <span className="field-error" role="alert">
                  {t('sales.rcfg.err.maxDays')}
                </span>
              )}
            </label>
            <label>
              {t('sales.rcfg.policy.fee')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={editing.restockingFeePct}
                onChange={(e) => set({ restockingFeePct: e.target.value })}
              />
              {show && errors.restockingFeePct && (
                <span className="field-error" role="alert">
                  {t('sales.rcfg.err.fee')}
                </span>
              )}
            </label>
            <label className="check">
              <input type="checkbox" checked={editing.requiresApproval} onChange={(e) => set({ requiresApproval: e.target.checked })} />
              {t('sales.rcfg.policy.requiresApproval')}
            </label>
            <label>
              {t('sales.rcfg.policy.approvalValidDays')}
              <input
                className="cell-input num"
                inputMode="numeric"
                value={editing.approvalValidDays}
                disabled={!editing.requiresApproval}
                onChange={(e) => set({ approvalValidDays: e.target.value })}
              />
              {show && errors.approvalValidDays && (
                <span className="field-error" role="alert">
                  {t('sales.rcfg.err.approvalValidDays')}
                </span>
              )}
            </label>
            <label>
              {t('sales.rcfg.policy.creditMode')}
              <select className="cell-input" value={editing.creditMode} onChange={(e) => set({ creditMode: Number(e.target.value) })}>
                <option value={1}>{t('sales.rcfg.policy.creditMode.1')}</option>
                <option value={2}>{t('sales.rcfg.policy.creditMode.2')}</option>
              </select>
            </label>
            <label className="check">
              <input type="checkbox" checked={editing.isDefault} onChange={(e) => set({ isDefault: e.target.checked })} />
              {t('sales.rcfg.policy.default')}
            </label>
            <label className="check">
              <input type="checkbox" checked={editing.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
              {t('common.active')}
            </label>
          </div>
          <fieldset className="stacked">
            <legend>
              {t('sales.rcfg.policy.reasons')} <span className="muted small">({t('sales.rcfg.policy.reasonsHelp')})</span>
            </legend>
            {reasons.map((r) => (
              <label key={r.id} className="check">
                <input
                  type="checkbox"
                  checked={editing.reasonIds.includes(r.id)}
                  onChange={(e) => set({ reasonIds: e.target.checked ? [...editing.reasonIds, r.id] : editing.reasonIds.filter((x) => x !== r.id) })}
                />
                {r.name}
              </label>
            ))}
          </fieldset>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn" disabled={busy} onClick={() => setEditing(undefined)}>
              {t('common.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={save}>
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

function ApprovalRulesCard() {
  const rules = useCreditApprovalRules();
  const rows = [...(rules.data ?? [])].filter((r) => r.isActive).sort((a, b) => a.level - b.level);
  return (
    <section className="card">
      <h2>{t('sales.rcfg.approval')}</h2>
      {rules.data === undefined ? (
        loading(rules)
      ) : rows.length === 0 ? (
        <p className="muted">{t('sales.rcfg.approvalNone')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col" className="num">
                {t('sales.rcfg.approval.level')}
              </th>
              <th scope="col">{t('sales.rcfg.approval.role')}</th>
              <th scope="col" className="num">
                {t('sales.rcfg.approval.limit')}
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="num">{r.level}</td>
                <td>{r.roleName}</td>
                <td className="num">{r.maxNetAmountRon == null ? t('sales.rcfg.approval.unlimited') : `${moneyText(r.maxNetAmountRon)} RON`}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('sales.rcfg.approvalHelp')}</p>
    </section>
  );
}

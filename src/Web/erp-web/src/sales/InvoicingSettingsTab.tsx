import { decimalOf } from '../format/money';
import { useState } from 'react';
import type { CurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { useRunner } from './DocumentParts';
import {
  invoicesApi,
  ruleInForce,
  templateLinesError,
  useEInvoiceRules,
  useInvoicingSettings,
  useScheduleTemplates,
  validSendTimes,
  validTime,
  type EInvoiceRule,
  type InvoicingSettings,
  type SaveEInvoiceRule,
  type SaveInvoicingSettings,
  type ScheduleTemplate,
} from './invoicesApi';
import { dateText, errorText, numberText, parseNumber } from './salesApi';

type Toggle = 'massInvoicingAutoValidate' | 'emailOnValidation' | 'eInvoiceForeignPartners' | 'eInvoiceAttachPdf' | 'cashPaymentLimitCheck';
type Choice = 'massInvoicingMode' | 'eInvoiceSendMode' | 'uninvoicedVatAtMonthEnd';
const CHOICES: Record<Choice, readonly number[]> = { massInvoicingMode: [0, 1], eInvoiceSendMode: [1, 2], uninvoicedVatAtMonthEnd: [1, 2] };

/** Configurare › Vanzari › Facturare (v5-09): setarile V5 §3.10. */
export function InvoicingSettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useInvoicingSettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  return (
    <>
      {settings.data === undefined ? loading(settings) : <SettingsForm initial={settings.data} canSave={canSave} />}
      <ScopeRulesCard canSave={canSave} />
      <TemplatesCard canSave={canSave} />
    </>
  );
}

const loading = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

interface Texts {
  readonly deadline: string;
  readonly publicTerm: string;
  readonly cashLimit: string;
}

type Settings = Pick<SaveInvoicingSettings, 'massInvoicingTime' | 'eInvoiceSendMode' | 'eInvoiceSendTimes'> & Texts;

/** Erorile formularului: ora „HH:mm”, orele de trimitere la modul cu ore fixe, termenul 1–30 zile, termenul autoritatilor 0–365, plafonul nenegativ. */
export function settingsErrors(d: Settings) {
  const deadline = Number(d.deadline);
  const term = Number(d.publicTerm);
  const cash = parseNumber(d.cashLimit);
  return {
    time: !validTime(d.massInvoicingTime),
    sendTimes: d.eInvoiceSendMode === 2 && !validSendTimes(d.eInvoiceSendTimes ?? ''),
    deadline: !Number.isInteger(deadline) || deadline < 1 || deadline > 30,
    publicTerm: !Number.isInteger(term) || term < 0 || term > 365,
    cashLimit: Number.isNaN(cash) || cash < 0,
  };
}

function SettingsForm({ initial, canSave }: { readonly initial: InvoicingSettings; readonly canSave: boolean }) {
  const { rowVersion, eInvoiceSendDeadlineDays, publicAuthorityMaxTermDays, cashPaymentLimitAmount, ...values } = initial;
  const server = {
    ...values,
    deadline: String(eInvoiceSendDeadlineDays),
    publicTerm: String(publicAuthorityMaxTermDays),
    cashLimit: numberText(cashPaymentLimitAmount),
  };
  // Cardul ramane pe ecran cand se salveaza sau se deschide o regula ori un sablon de sub el, deci numai plecarea de pe ecran intreaba de el.
  const { draft, isDirty, set, version, saved, reset } = useMergedDraft(server, rowVersion, 'page');
  const { busy, error, run } = useRunner();
  const errors = settingsErrors(draft);
  const invalid = Object.values(errors).some(Boolean);
  const save = () => {
    const { deadline, publicTerm, cashLimit, ...body } = draft;
    void run(async () => {
      const answer = await invoicesApi.saveSettings({
        ...body,
        massInvoicingTime: draft.massInvoicingTime.trim(),
        eInvoiceSendDeadlineDays: Number(deadline),
        publicAuthorityMaxTermDays: Number(publicTerm),
        cashPaymentLimitAmount: decimalOf(parseNumber(cashLimit)),
        rowVersion: version ?? rowVersion,
      });
      saved(draft, answer.rowVersion);
      return answer;
    }, t('common.saved'));
  };

  const head = (key: string) => (
    <span>
      <strong>{t(`sales.icfg.${key}` as TextKey)}</strong>
      <span className="muted small block">{t(`sales.icfg.${key}Help` as TextKey)}</span>
    </span>
  );
  const choice = (key: Choice) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {CHOICES[key].map((v) => (
          <option key={v} value={v}>
            {t(`sales.icfg.${key}.${v}` as TextKey)}
          </option>
        ))}
      </select>
    </label>
  );
  const toggle = (key: Toggle) => (
    <label className="check setting-row">
      <input type="checkbox" checked={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: e.target.checked })} />
      {head(key)}
    </label>
  );
  const text = (key: keyof Texts, label: string, bad: boolean) => (
    <label className="setting-row">
      {head(label)}
      <input
        className="cell-input num"
        inputMode="decimal"
        value={draft[key]}
        disabled={!canSave}
        aria-label={t(`sales.icfg.${label}` as TextKey)}
        onChange={(e) => set({ [key]: e.target.value })}
      />
      {bad && (
        <span className="field-error" role="alert">
          {t('sales.cfg.invalidNumber')}
        </span>
      )}
    </label>
  );

  return (
    <section className="card purchase-settings sales-panel">
      <h2>{t('sales.icfg.title')}</h2>
      <p className="muted small">{t('sales.icfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('sales.icfg.mass')}</legend>
          {choice('massInvoicingMode')}
          <label className="setting-row">
            {head('massInvoicingTime')}
            <input
              className="cell-input"
              value={draft.massInvoicingTime}
              maxLength={5}
              disabled={!canSave}
              aria-label={t('sales.icfg.massInvoicingTime')}
              onChange={(e) => set({ massInvoicingTime: e.target.value })}
            />
            {errors.time && (
              <span className="field-error" role="alert">
                {t('sales.icfg.err.time')}
              </span>
            )}
          </label>
          {toggle('massInvoicingAutoValidate')}
          {toggle('emailOnValidation')}
          {choice('uninvoicedVatAtMonthEnd')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.icfg.einvoice')}</legend>
          {choice('eInvoiceSendMode')}
          {draft.eInvoiceSendMode === 2 && (
            <label className="setting-row">
              {head('eInvoiceSendTimes')}
              <input
                className="cell-input"
                value={draft.eInvoiceSendTimes ?? ''}
                maxLength={50}
                disabled={!canSave}
                aria-label={t('sales.icfg.eInvoiceSendTimes')}
                onChange={(e) => set({ eInvoiceSendTimes: e.target.value.trim() === '' ? null : e.target.value })}
              />
              {errors.sendTimes && (
                <span className="field-error" role="alert">
                  {t('sales.icfg.err.sendTimes')}
                </span>
              )}
            </label>
          )}
          {text('deadline', 'eInvoiceSendDeadlineDays', errors.deadline)}
          {toggle('eInvoiceForeignPartners')}
          {toggle('eInvoiceAttachPdf')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.icfg.limits')}</legend>
          {text('publicTerm', 'publicAuthorityMaxTermDays', errors.publicTerm)}
          {toggle('cashPaymentLimitCheck')}
          {text('cashLimit', 'cashPaymentLimitAmount', errors.cashLimit)}
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={busy || !isDirty} onClick={reset}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || !isDirty || invalid} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

const SCOPES = [1, 2, 3, 4] as const;
/** Razele celor doua carduri: „Modifica” intr-unul nu intreaba de formularul inceput in celalalt, care ramane deschis (UI-18). */
const SCOPE_RULE = 'card:e-invoice-rules';
const TEMPLATE = 'card:schedule-templates';

const ruleDraft = (r: EInvoiceRule | undefined): SaveEInvoiceRule =>
  r === undefined
    ? { id: null, code: '', name: '', partnerScope: 1, mode: 1, validFrom: todayIso(), validTo: null, legalBasis: null, isActive: true, rowVersion: null }
    : {
        id: r.id,
        code: r.code,
        name: r.name,
        partnerScope: r.partnerScope,
        mode: r.mode,
        validFrom: r.validFrom.slice(0, 10),
        validTo: r.validTo?.slice(0, 10) ?? null,
        legalBasis: r.legalBasis,
        isActive: r.isActive,
        rowVersion: r.rowVersion,
      };

/** Codul si denumirea obligatorii, perioada in ordine. */
export function scopeRuleErrors(d: SaveEInvoiceRule): string[] {
  const out: string[] = [];
  if (d.code.trim() === '' || d.name.trim() === '') out.push('required');
  if (d.validTo !== null && d.validTo < d.validFrom) out.push('period');
  return out;
}

/**
 * Regulile de aplicare e-Factura (V5 3.7, V5.5): pentru fiecare tip de client, regula in vigoare azi; cele livrate se pot doar dezactiva, o schimbare de
 * lege e o regula noua cu data de inceput.
 */
function ScopeRulesCard({ canSave }: { readonly canSave: boolean }) {
  const rules = useEInvoiceRules();
  const [edit, setEdit] = useState<{ value: SaveEInvoiceRule; system: boolean } | undefined>();
  const guard = useDraftGuard(edit?.value ?? null, SCOPE_RULE);
  const { busy, error, run } = useRunner();
  const v = edit?.value;
  const errors = v === undefined ? [] : scopeRuleErrors(v);
  const set = (patch: Partial<SaveEInvoiceRule>) => {
    if (edit !== undefined) setEdit({ ...edit, value: { ...edit.value, ...patch } });
  };
  // Regula incarcata sau inchiderea formularului e punctul de pornire al modificarilor urmatoare.
  const show = (next: typeof edit) => {
    setEdit(next);
    guard.markClean();
  };
  const open = (r: EInvoiceRule) => {
    const next = { value: ruleDraft(r), system: r.isSystem };
    openRecord(v && { id: v.id, rowVersion: v.rowVersion }, { id: r.id, rowVersion: r.rowVersion }, () => show(next), SCOPE_RULE);
  };
  const today = todayIso();
  const locked = edit?.system === true;
  return (
    <section className="card" aria-labelledby="erule-title">
      <h2 id="erule-title">{t('sales.erule.title')}</h2>
      <p className="muted small">{t('sales.erule.help')}</p>
      {rules.data === undefined ? (
        loading(rules)
      ) : (
        <>
          <ul className="plain small">
            {SCOPES.map((sc) => {
              const r = ruleInForce(rules.data, sc, today);
              return (
                <li key={sc}>
                  <strong>{t(`sales.erule.scope.${sc}` as TextKey)}:</strong>{' '}
                  {r === undefined ? t('sales.erule.none') : `${t(`sales.erule.mode.${r.mode}` as TextKey)} (${r.code})`}
                </li>
              );
            })}
          </ul>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('sales.lcfg.code')}</th>
                <th scope="col">{t('sales.lcfg.name')}</th>
                <th scope="col">{t('sales.erule.scope')}</th>
                <th scope="col">{t('sales.erule.mode')}</th>
                <th scope="col">{t('sales.lcfg.valid')}</th>
                <th scope="col">{t('sales.erule.legalBasis')}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {rules.data.map((r) => (
                <tr key={r.id} className={r.isActive ? '' : 'muted'}>
                  <td>
                    {r.code}
                    {r.isSystem && <span className="pill small">{t('sales.lcfg.system')}</span>}
                  </td>
                  <td>{r.name}</td>
                  <td>{t(`sales.erule.scope.${r.partnerScope}` as TextKey)}</td>
                  <td>{t(`sales.erule.mode.${r.mode}` as TextKey)}</td>
                  <td>
                    {dateText(r.validFrom)} – {r.validTo === null ? '…' : dateText(r.validTo)}
                  </td>
                  <td>{r.legalBasis ?? '—'}</td>
                  <td>
                    {canSave && (
                      <button type="button" className="btn ghost small" onClick={() => open(r)}>
                        {t('sales.doc.edit')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      {canSave && v === undefined && (
        <button type="button" className="btn" onClick={() => show({ value: ruleDraft(undefined), system: false })}>
          {t('sales.erule.new')}
        </button>
      )}
      {edit !== undefined && v !== undefined && (
        <div className="reason-form">
          {locked && <p className="muted small">{t('sales.erule.systemHelp')}</p>}
          <div className="form-grid">
            <label>
              {t('sales.lcfg.code')} *
              <input className="cell-input" value={v.code} maxLength={30} disabled={locked} onChange={(e) => set({ code: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.name')} *
              <input className="cell-input" value={v.name} maxLength={200} disabled={locked} onChange={(e) => set({ name: e.target.value })} />
            </label>
            <label>
              {t('sales.erule.scope')}
              <select className="cell-input" value={v.partnerScope} disabled={locked} onChange={(e) => set({ partnerScope: Number(e.target.value) })}>
                {SCOPES.map((sc) => (
                  <option key={sc} value={sc}>
                    {t(`sales.erule.scope.${sc}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.erule.mode')}
              <select className="cell-input" value={v.mode} disabled={locked} onChange={(e) => set({ mode: Number(e.target.value) })}>
                {[0, 1, 2].map((m) => (
                  <option key={m} value={m}>
                    {t(`sales.erule.mode.${m}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.lcfg.validFrom')} *
              <DateInput value={v.validFrom} required disabled={locked} onChange={(d) => set({ validFrom: d })} aria-label={t('sales.lcfg.validFrom')} />
            </label>
            <label>
              {t('sales.lcfg.validTo')}
              <DateInput
                value={v.validTo ?? ''}
                disabled={locked}
                onChange={(d) => set({ validTo: d === '' ? null : d })}
                aria-label={t('sales.lcfg.validTo')}
              />
            </label>
            <label>
              {t('sales.erule.legalBasis')}
              <input
                className="cell-input"
                value={v.legalBasis ?? ''}
                maxLength={300}
                disabled={locked}
                onChange={(e) => set({ legalBasis: e.target.value.trim() === '' ? null : e.target.value })}
              />
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
              {t('sales.imp.active')}
            </label>
          </div>
          {errors.map((e) => (
            <p key={e} className="field-error" role="alert">
              {t(`sales.lcfg.err.${e}` as TextKey)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => show(undefined)}>
              {t('common.cancel')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy || errors.length > 0}
              onClick={() =>
                void run(
                  () => invoicesApi.saveRule({ ...v, code: v.code.trim(), name: v.name.trim() }),
                  t('common.saved'),
                  () => show(undefined),
                )
              }
            >
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

interface TemplateDraft {
  readonly id: number | null;
  readonly code: string;
  readonly name: string;
  readonly isActive: boolean;
  readonly rowVersion: string | null;
  readonly lines: readonly { pct: string; days: string }[];
}

const templateDraft = (x: ScheduleTemplate | undefined): TemplateDraft =>
  x === undefined
    ? {
        id: null,
        code: '',
        name: '',
        isActive: true,
        rowVersion: null,
        lines: [
          { pct: '50', days: '0' },
          { pct: '50', days: '30' },
        ],
      }
    : {
        id: x.id,
        code: x.code,
        name: x.name,
        isActive: x.isActive,
        rowVersion: x.rowVersion,
        lines: x.lines.map((l) => ({ pct: numberText(l.pct), days: String(l.daysAfter) })),
      };

/** Sabloanele de scadente (V5 3.8, V5.5): transe procentuale cu zilele de la data facturii; cele livrate sunt doar de citit. */
function TemplatesCard({ canSave }: { readonly canSave: boolean }) {
  const templates = useScheduleTemplates();
  const [edit, setEdit] = useState<TemplateDraft | undefined>();
  const guard = useDraftGuard(edit ?? null, TEMPLATE);
  const { busy, error, run } = useRunner();
  const linesError = edit === undefined ? null : templateLinesError(edit.lines);
  const required = edit !== undefined && (edit.code.trim() === '' || edit.name.trim() === '');
  const setLine = (i: number, patch: Partial<{ pct: string; days: string }>) => {
    if (edit !== undefined) setEdit({ ...edit, lines: edit.lines.map((l, j) => (j === i ? { ...l, ...patch } : l)) });
  };
  const show = (next: TemplateDraft | undefined) => {
    setEdit(next);
    guard.markClean();
  };
  const open = (x: ScheduleTemplate) =>
    openRecord(edit && { id: edit.id, rowVersion: edit.rowVersion }, { id: x.id, rowVersion: x.rowVersion }, () => show(templateDraft(x)), TEMPLATE);
  const describe = (x: ScheduleTemplate) => x.lines.map((l) => t('sales.tpl.line', { pct: numberText(l.pct), days: l.daysAfter })).join(' + ');
  return (
    <section className="card" aria-labelledby="tpl-title">
      <h2 id="tpl-title">{t('sales.tpl.title')}</h2>
      <p className="muted small">{t('sales.tpl.help')}</p>
      {templates.data === undefined ? (
        loading(templates)
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.lcfg.code')}</th>
              <th scope="col">{t('sales.lcfg.name')}</th>
              <th scope="col">{t('sales.tpl.lines')}</th>
              <th scope="col" className="num">
                {t('sales.tpl.customers')}
              </th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {templates.data.map((x) => (
              <tr key={x.id} className={x.isActive ? '' : 'muted'}>
                <td>
                  {x.code}
                  {x.isSystem && <span className="pill small">{t('sales.lcfg.system')}</span>}
                </td>
                <td>{x.name}</td>
                <td>{describe(x)}</td>
                <td className="num">{x.customerCount}</td>
                <td>
                  {canSave && !x.isSystem && (
                    <button type="button" className="btn ghost small" onClick={() => open(x)}>
                      {t('sales.doc.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && edit === undefined && (
        <button type="button" className="btn" onClick={() => show(templateDraft(undefined))}>
          {t('sales.tpl.new')}
        </button>
      )}
      {edit !== undefined && (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('sales.lcfg.code')} *
              <input className="cell-input" value={edit.code} maxLength={30} onChange={(e) => setEdit({ ...edit, code: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.name')} *
              <input className="cell-input" value={edit.name} maxLength={200} onChange={(e) => setEdit({ ...edit, name: e.target.value })} />
            </label>
            <label className="check inline">
              <input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} />
              {t('sales.imp.active')}
            </label>
          </div>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col" className="num">
                  {t('sales.tpl.pct')}
                </th>
                <th scope="col" className="num">
                  {t('sales.tpl.days')}
                </th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {edit.lines.map((l, i) => (
                <tr key={i}>
                  <td>{i + 1}</td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="decimal"
                      value={l.pct}
                      aria-label={t('sales.tpl.pctOf', { n: i + 1 })}
                      onChange={(e) => setLine(i, { pct: e.target.value })}
                    />
                  </td>
                  <td>
                    <input
                      className="cell-input num"
                      inputMode="numeric"
                      value={l.days}
                      aria-label={t('sales.tpl.daysOf', { n: i + 1 })}
                      onChange={(e) => setLine(i, { days: e.target.value })}
                    />
                  </td>
                  <td>
                    <button
                      type="button"
                      className="btn ghost small"
                      disabled={edit.lines.length <= 1}
                      aria-label={t('sales.tpl.removeOf', { n: i + 1 })}
                      onClick={() => setEdit({ ...edit, lines: edit.lines.filter((_, j) => j !== i) })}
                    >
                      ×
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <button
            type="button"
            className="btn ghost small"
            disabled={edit.lines.length >= 12}
            onClick={() => setEdit({ ...edit, lines: [...edit.lines, { pct: '', days: '' }] })}
          >
            {t('sales.tpl.addLine')}
          </button>
          {required && (
            <p className="field-error" role="alert">
              {t('sales.lcfg.err.required')}
            </p>
          )}
          {linesError !== null && (
            <p className="field-error" role="alert">
              {t(linesError)}
            </p>
          )}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => show(undefined)}>
              {t('common.cancel')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy || required || linesError !== null}
              onClick={() =>
                void run(
                  () =>
                    invoicesApi.saveTemplate({
                      id: edit.id,
                      code: edit.code.trim(),
                      name: edit.name.trim(),
                      isActive: edit.isActive,
                      rowVersion: edit.rowVersion,
                      lines: edit.lines.map((l) => ({ pct: decimalOf(Number(l.pct.replace(',', '.'))), daysAfter: Number(l.days) })),
                    }),
                  t('common.saved'),
                  () => show(undefined),
                )
              }
            >
              {t('common.save')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

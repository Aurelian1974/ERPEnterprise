import { decimalOf, decimalOrNull } from '../format/money';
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
  deliveryApi,
  useDeliverySettings,
  useETransportRules,
  useVehicles,
  type DeliverySettings,
  type ETransportRule,
  type SaveDeliverySettings,
  type SaveETransportRule,
  type SaveVehicle,
  type Vehicle,
} from './deliveryApi';
import { dateText, errorText, moneyText, numberText, optionalNumber, parseNumber } from './salesApi';

type Choice = 'pickingDocument' | 'shortPickAction' | 'eTransportCheck' | 'eTransportRequestAt';
type Toggle = 'trackDispatchAndPod' | 'podRequiredForInvoice';

const loading = (q: { isError: boolean; error: unknown; refetch: () => unknown }) =>
  q.isError ? (
    <LoadError message={errorText(q.error)} onRetry={() => void q.refetch()} />
  ) : (
    <p className="muted" role="status">
      {t('app.loading')}
    </p>
  );

/** Configurare › Vanzari › Livrare (v4-10): setarile V4 §3, regulile e-Transport si vehiculele. */
export function DeliverySettingsTab({ user }: { readonly user: CurrentUser }) {
  const settings = useDeliverySettings();
  const canSave = user.permissions.includes('Sales.Settings.Manage');
  return (
    <>
      {settings.data === undefined ? loading(settings) : <SettingsForm initial={settings.data} canSave={canSave} />}
      <RulesCard canSave={canSave} />
      <VehiclesCard canSave={canSave} />
    </>
  );
}

function SettingsForm({ initial, canSave }: { readonly initial: DeliverySettings; readonly canSave: boolean }) {
  const server: Omit<SaveDeliverySettings, 'rowVersion'> = {
    pickingDocument: initial.pickingDocument,
    shortPickAction: initial.shortPickAction,
    trackDispatchAndPod: initial.trackDispatchAndPod,
    podRequiredForInvoice: initial.podRequiredForInvoice,
    eTransportCheck: initial.eTransportCheck,
    eTransportRequestAt: initial.eTransportRequestAt,
  };
  // Cardul ramane pe ecran cand se salveaza sau se deschide o regula ori un vehicul de sub el, deci numai plecarea de pe ecran intreaba de el.
  const { draft, isDirty, set, version, saved, reset } = useMergedDraft(server, initial.rowVersion, 'page');
  const { busy, error, run } = useRunner();
  const save = () =>
    void run(async () => {
      const answer = await deliveryApi.saveSettings({ ...draft, rowVersion: version ?? initial.rowVersion });
      saved(draft, answer.rowVersion);
      return answer;
    }, t('common.saved'));

  const head = (key: string) => (
    <span>
      <strong>{t(`sales.lcfg.${key}` as TextKey)}</strong>
      <span className="muted small block">{t(`sales.lcfg.${key}Help` as TextKey)}</span>
    </span>
  );
  const choice = (key: Choice) => (
    <label className="setting-row">
      {head(key)}
      <select className="cell-input" value={draft[key]} disabled={!canSave} onChange={(e) => set({ [key]: Number(e.target.value) })}>
        {[1, 2].map((v) => (
          <option key={v} value={v}>
            {t(`sales.lcfg.${key}.${v}` as TextKey)}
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

  return (
    <section className="card purchase-settings sales-panel">
      <h2>{t('sales.lcfg.title')}</h2>
      <p className="muted small">{t('sales.lcfg.subtitle')}</p>
      <div className="cols2">
        <fieldset>
          <legend>{t('sales.lcfg.picking')}</legend>
          {choice('pickingDocument')}
          {choice('shortPickAction')}
          {toggle('trackDispatchAndPod')}
          {toggle('podRequiredForInvoice')}
        </fieldset>
        <fieldset>
          <legend>{t('sales.lcfg.etransport')}</legend>
          {choice('eTransportCheck')}
          {choice('eTransportRequestAt')}
          <p className="muted small">
            {t('sales.lcfg.fixed', { pct: numberText(initial.underDeliveryAutoClosePct), days: initial.uninvoicedDeliveryAlertDays })}
          </p>
        </fieldset>
      </div>
      <ErrorBanner message={error} />
      {canSave && (
        <div className="actions">
          <button type="button" className="btn ghost" disabled={busy || !isDirty} onClick={reset}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={busy || !isDirty} onClick={save}>
            {t('common.save')}
          </button>
        </div>
      )}
    </section>
  );
}

interface RuleDraft {
  readonly value: SaveETransportRule;
  readonly weight: string;
  readonly amount: string;
}
const ruleDraft = (r: ETransportRule | undefined): RuleDraft => ({
  value:
    r === undefined
      ? {
          id: null,
          code: '',
          name: '',
          scope: 1,
          cnCodePrefixes: null,
          minGrossWeightKg: '0',
          minValueRon: '0',
          thresholdBasis: 1,
          validFrom: todayIso(),
          validTo: null,
          isActive: true,
          rowVersion: null,
        }
      : {
          id: r.id,
          code: r.code,
          name: r.name,
          scope: r.scope,
          cnCodePrefixes: r.cnCodePrefixes,
          minGrossWeightKg: r.minGrossWeightKg,
          minValueRon: r.minValueRon,
          thresholdBasis: r.thresholdBasis,
          validFrom: r.validFrom.slice(0, 10),
          validTo: r.validTo?.slice(0, 10) ?? null,
          isActive: r.isActive,
          rowVersion: r.rowVersion,
        },
  weight: numberText(r?.minGrossWeightKg ?? 0),
  amount: numberText(r?.minValueRon ?? 0),
});

/** Codul si denumirea obligatorii, pragurile nenegative, perioada in ordine. */
export function ruleErrors(d: RuleDraft): string[] {
  const out: string[] = [];
  if (d.value.code.trim() === '' || d.value.name.trim() === '') out.push('required');
  if (!(parseNumber(d.weight) >= 0) || !(parseNumber(d.amount) >= 0)) out.push('threshold');
  if (d.value.validTo !== null && d.value.validTo < d.value.validFrom) out.push('period');
  return out;
}

/** Razele celor doua carduri: „Modifica” intr-unul nu intreaba de formularul inceput in celalalt, care ramane deschis (UI-18). */
const RULES = 'card:etransport-rules';
const VEHICLES = 'card:vehicles';

/** Regulile e-Transport (V4 3.6): cele de sistem se pot doar dezactiva; o schimbare de lege e o regula noua cu data de inceput. */
function RulesCard({ canSave }: { readonly canSave: boolean }) {
  const rules = useETransportRules();
  const [edit, setEdit] = useState<RuleDraft | undefined>();
  const guard = useDraftGuard(edit, RULES);
  const { busy, error, run } = useRunner();
  const v = edit?.value;
  const errors = edit === undefined ? [] : ruleErrors(edit);
  const set = (patch: Partial<SaveETransportRule>) => {
    if (edit !== undefined) setEdit({ ...edit, value: { ...edit.value, ...patch } });
  };
  /** Ce se deschide sau se inchide e punctul de pornire al modificarilor. */
  const show = (next: RuleDraft | undefined) => {
    setEdit(next);
    guard.markClean();
  };
  return (
    <section className="card">
      <h2>{t('sales.lcfg.rules')}</h2>
      <p className="muted small">{t('sales.lcfg.rulesHelp')}</p>
      {rules.data === undefined ? (
        loading(rules)
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.lcfg.code')}</th>
              <th scope="col">{t('sales.lcfg.name')}</th>
              <th scope="col">{t('sales.lcfg.scope')}</th>
              <th scope="col">{t('sales.lcfg.cn')}</th>
              <th scope="col" className="num">
                {t('sales.lcfg.minWeight')}
              </th>
              <th scope="col" className="num">
                {t('sales.lcfg.minValue')}
              </th>
              <th scope="col">{t('sales.lcfg.basis')}</th>
              <th scope="col">{t('sales.lcfg.valid')}</th>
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
                <td>{t(`sales.lcfg.scope.${r.scope}` as TextKey)}</td>
                <td>{r.cnCodePrefixes ?? '—'}</td>
                <td className="num">{numberText(r.minGrossWeightKg)}</td>
                <td className="num">{moneyText(r.minValueRon)}</td>
                <td>{t(`sales.lcfg.basis.${r.thresholdBasis}` as TextKey)}</td>
                <td>
                  {dateText(r.validFrom)} – {r.validTo === null ? '…' : dateText(r.validTo)}
                </td>
                <td>
                  {canSave && (
                    <button type="button" className="btn ghost small" onClick={() => openRecord(v, r, () => show(ruleDraft(r)), RULES)}>
                      {t('sales.doc.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && v === undefined && (
        <button type="button" className="btn" onClick={() => show(ruleDraft(undefined))}>
          {t('sales.lcfg.newRule')}
        </button>
      )}
      {edit !== undefined && v !== undefined && (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('sales.lcfg.code')} *<input className="cell-input" value={v.code} maxLength={30} onChange={(e) => set({ code: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.name')} *<input className="cell-input" value={v.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.scope')}
              <select className="cell-input" value={v.scope} onChange={(e) => set({ scope: Number(e.target.value) })}>
                {[1, 2, 3].map((s) => (
                  <option key={s} value={s}>
                    {t(`sales.lcfg.scope.${s}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.lcfg.cn')}
              <input
                className="cell-input"
                value={v.cnCodePrefixes ?? ''}
                placeholder={t('sales.lcfg.cnHint')}
                onChange={(e) => set({ cnCodePrefixes: e.target.value.trim() === '' ? null : e.target.value })}
              />
            </label>
            <label>
              {t('sales.lcfg.minWeight')}
              <input className="cell-input num" inputMode="decimal" value={edit.weight} onChange={(e) => setEdit({ ...edit, weight: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.minValue')}
              <input className="cell-input num" inputMode="decimal" value={edit.amount} onChange={(e) => setEdit({ ...edit, amount: e.target.value })} />
            </label>
            <label>
              {t('sales.lcfg.basis')}
              <select className="cell-input" value={v.thresholdBasis} onChange={(e) => set({ thresholdBasis: Number(e.target.value) })}>
                {[1, 2].map((b) => (
                  <option key={b} value={b}>
                    {t(`sales.lcfg.basis.${b}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('sales.lcfg.validFrom')} *
              <DateInput value={v.validFrom} required onChange={(d) => set({ validFrom: d })} aria-label={t('sales.lcfg.validFrom')} />
            </label>
            <label>
              {t('sales.lcfg.validTo')}
              <DateInput value={v.validTo ?? ''} onChange={(d) => set({ validTo: d === '' ? null : d })} aria-label={t('sales.lcfg.validTo')} />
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
                  () =>
                    deliveryApi.saveRule({
                      ...v,
                      code: v.code.trim(),
                      name: v.name.trim(),
                      minGrossWeightKg: decimalOf(parseNumber(edit.weight)),
                      minValueRon: decimalOf(parseNumber(edit.amount)),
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

interface VehicleDraft {
  readonly value: SaveVehicle;
  readonly kg: string;
  readonly m3: string;
}
const vehicleDraft = (x: Vehicle | undefined): VehicleDraft => ({
  value:
    x === undefined
      ? {
          id: null,
          plateNo: '',
          name: null,
          capacityKg: null,
          capacityM3: null,
          defaultTrailerNo: null,
          strictCapacity: false,
          isActive: true,
          rowVersion: null,
        }
      : {
          id: x.id,
          plateNo: x.plateNo,
          name: x.name,
          capacityKg: x.capacityKg,
          capacityM3: x.capacityM3,
          defaultTrailerNo: x.defaultTrailerNo,
          strictCapacity: x.strictCapacity,
          isActive: x.isActive,
          rowVersion: x.rowVersion,
        },
  kg: numberText(x?.capacityKg ?? null),
  m3: numberText(x?.capacityM3 ?? null),
});

const badCapacity = (s: string) => s.trim() !== '' && !(parseNumber(s) > 0);

/** Vehiculele firmei (V4 3.5): numarul unic, capacitatea in kg si m³; capacitatea stricta refuza incarcarea peste ea. */
function VehiclesCard({ canSave }: { readonly canSave: boolean }) {
  const vehicles = useVehicles();
  const [edit, setEdit] = useState<VehicleDraft | undefined>();
  const guard = useDraftGuard(edit, VEHICLES);
  const { busy, error, run } = useRunner();
  const v = edit?.value;
  const invalid = edit === undefined || edit.value.plateNo.trim() === '' || badCapacity(edit.kg) || badCapacity(edit.m3);
  const set = (patch: Partial<SaveVehicle>) => {
    if (edit !== undefined) setEdit({ ...edit, value: { ...edit.value, ...patch } });
  };
  /** Ce se deschide sau se inchide e punctul de pornire al modificarilor. */
  const show = (next: VehicleDraft | undefined) => {
    setEdit(next);
    guard.markClean();
  };
  return (
    <section className="card">
      <h2>{t('sales.lcfg.vehicles')}</h2>
      {vehicles.data === undefined ? (
        loading(vehicles)
      ) : vehicles.data.length === 0 ? (
        <p className="muted">{t('sales.lcfg.noVehicles')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.lcfg.plate')}</th>
              <th scope="col">{t('sales.lcfg.name')}</th>
              <th scope="col" className="num">
                {t('sales.lcfg.capKg')}
              </th>
              <th scope="col" className="num">
                {t('sales.lcfg.capM3')}
              </th>
              <th scope="col">{t('sales.lcfg.trailer')}</th>
              <th scope="col">{t('sales.lcfg.strict')}</th>
              <th scope="col" />
            </tr>
          </thead>
          <tbody>
            {vehicles.data.map((x) => (
              <tr key={x.id} className={x.isActive ? '' : 'muted'}>
                <td>{x.plateNo}</td>
                <td>{x.name ?? '—'}</td>
                <td className="num">{x.capacityKg === null ? '—' : numberText(x.capacityKg)}</td>
                <td className="num">{x.capacityM3 === null ? '—' : numberText(x.capacityM3)}</td>
                <td>{x.defaultTrailerNo ?? '—'}</td>
                <td>{x.strictCapacity ? t('common.yes') : t('common.no')}</td>
                <td>
                  {canSave && (
                    <button type="button" className="btn ghost small" onClick={() => openRecord(v, x, () => show(vehicleDraft(x)), VEHICLES)}>
                      {t('sales.doc.edit')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSave && v === undefined && (
        <button type="button" className="btn" onClick={() => show(vehicleDraft(undefined))}>
          {t('sales.lcfg.newVehicle')}
        </button>
      )}
      {edit !== undefined && v !== undefined && (
        <div className="reason-form">
          <div className="form-grid">
            <label>
              {t('sales.lcfg.plate')} *
              <input className="cell-input" value={v.plateNo} maxLength={20} onChange={(e) => set({ plateNo: e.target.value.toUpperCase() })} />
            </label>
            <label>
              {t('sales.lcfg.name')}
              <input
                className="cell-input"
                value={v.name ?? ''}
                maxLength={100}
                onChange={(e) => set({ name: e.target.value === '' ? null : e.target.value })}
              />
            </label>
            <label>
              {t('sales.lcfg.capKg')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={edit.kg}
                aria-invalid={badCapacity(edit.kg)}
                onChange={(e) => setEdit({ ...edit, kg: e.target.value })}
              />
            </label>
            <label>
              {t('sales.lcfg.capM3')}
              <input
                className="cell-input num"
                inputMode="decimal"
                value={edit.m3}
                aria-invalid={badCapacity(edit.m3)}
                onChange={(e) => setEdit({ ...edit, m3: e.target.value })}
              />
            </label>
            <label>
              {t('sales.lcfg.trailer')}
              <input
                className="cell-input"
                value={v.defaultTrailerNo ?? ''}
                maxLength={20}
                onChange={(e) => set({ defaultTrailerNo: e.target.value === '' ? null : e.target.value.toUpperCase() })}
              />
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.strictCapacity} onChange={(e) => set({ strictCapacity: e.target.checked })} />
              {t('sales.lcfg.strict')}
            </label>
            <label className="check inline">
              <input type="checkbox" checked={v.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
              {t('sales.imp.active')}
            </label>
          </div>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn ghost" disabled={busy} onClick={() => show(undefined)}>
              {t('common.cancel')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy || invalid}
              onClick={() =>
                void run(
                  () =>
                    deliveryApi.saveVehicle({
                      ...v,
                      plateNo: v.plateNo.trim(),
                      capacityKg: decimalOrNull(optionalNumber(edit.kg)),
                      capacityM3: decimalOrNull(optionalNumber(edit.m3)),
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

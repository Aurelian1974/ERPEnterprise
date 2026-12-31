import { useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { Trash2 } from 'lucide-react';
import { api } from '../api/client';
import { positionIn, unwrap, withShownRows } from '../api/problem';
import { ErrorBanner } from '../components/Field';
import { useErrorStop } from '../components/useErrorStop';
import { LoadError } from '../components/LoadError';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { useDraftGuard } from '../components/useDraftGuard';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { t, type TextKey } from '../i18n';
import { methodLabel } from './inventoryApi';
import { PartnerPicker, VariantPicker } from './LotPickers';
import {
  bucketsError,
  extrasForEdit,
  stockConfigKeys,
  toSaveCommand,
  useAgingBuckets,
  useMovementReasons,
  useStockConfiguration,
  useStockSettings,
  type AgingBucketInput,
  type StockSettings,
  type StockSettingsExtras,
} from './stockConfigApi';
import { decimalText } from '../format/money';
import { decimalForApi } from '../format/typedNumber';
import { useStockRights } from './stockRights';

const defaultExtras: StockSettingsExtras = {
  countBlind: true,
  countRecountPct: '2',
  countRecountValue: '500',
  countApprovalThreshold: '5000',
  unidentifiedLotCloseCheck: 1,
  reconciliationTime: '02:00',
  noMovementDays: 180,
};

/** Formularul comun al setarilor firmei: fiecare tab arata o parte; salvarea trimite tot randul, cu versiunea lui (54014 la coliziune). */
function SettingsCard({
  title,
  children,
}: {
  readonly title: TextKey;
  readonly children: (
    draft: StockSettings,
    set: (patch: Partial<StockSettings>) => void,
    extras: StockSettingsExtras,
    setExtras: (patch: Partial<StockSettingsExtras>) => void,
  ) => ReactNode;
}) {
  const settings = useStockSettings();
  if (settings.data === undefined)
    return settings.isError ? (
      <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} />
    ) : (
      <p className="muted">{t('app.loading')}</p>
    );
  return (
    <SettingsForm initial={settings.data} title={title}>
      {children}
    </SettingsForm>
  );
}

function SettingsForm({
  initial,
  title,
  children,
}: {
  readonly initial: StockSettings;
  readonly title: TextKey;
  readonly children: (
    draft: StockSettings,
    set: (patch: Partial<StockSettings>) => void,
    extras: StockSettingsExtras,
    setExtras: (patch: Partial<StockSettingsExtras>) => void,
  ) => ReactNode;
}) {
  // Formularul ramane pe ecran la recitire: metoda de descarcare de sub el, salvata separat, schimba si versiunea setarilor.
  const { rowVersion, ...values } = initial;
  const { draft, set, version, saved } = useMergedDraft<Omit<StockSettings, 'rowVersion'>>(
    { ...values, extras: extrasForEdit(values.extras ?? defaultExtras) },
    rowVersion,
  );
  const extras = draft.extras ?? defaultExtras;
  const { busy, error, run } = useServerAction(stockConfigKeys.settings);

  const save = () =>
    run(
      async () => unwrap(await api.PUT('/api/inventory/settings', { body: toSaveCommand({ ...draft, rowVersion: version ?? rowVersion }) })),
      'inv.cfg.saved',
      (answer) => saved(draft, answer.rowVersion),
    );

  return (
    <section className="card settings-form">
      <h2>{t(title)}</h2>
      {children({ ...draft, rowVersion }, set, extras, (patch) => set({ extras: { ...extras, ...patch } }))}
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn primary" disabled={busy} onClick={() => void save()}>
          {t('common.save')}
        </button>
      </div>
    </section>
  );
}

function Choice({
  label,
  value,
  options,
  onChange,
}: {
  readonly label: TextKey;
  readonly value: number;
  readonly options: readonly (readonly [number, TextKey])[];
  readonly onChange: (v: number) => void;
}) {
  return (
    <label>
      {t(label)}
      <select className="cell-input" value={value} onChange={(e) => onChange(Number(e.target.value))}>
        {options.map(([v, key]) => (
          <option key={v} value={v}>
            {t(key)}
          </option>
        ))}
      </select>
    </label>
  );
}

function NumberField({ label, value, onChange }: { readonly label: TextKey; readonly value: string | number; readonly onChange: (v: string) => void }) {
  return (
    <label>
      {t(label)}
      <input className="cell-input num" inputMode="decimal" value={value} onChange={(e) => onChange(e.target.value)} />
    </label>
  );
}

function Check({ label, checked, onChange }: { readonly label: TextKey; readonly checked: boolean; readonly onChange: (v: boolean) => void }) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      {t(label)}
    </label>
  );
}

const int = (v: string) => (v.trim() === '' ? 0 : Math.trunc(Number(v)));

/** Configurare › Stocuri › Generale (S7 3.8; macheta s7-05): evaluarea, stocul negativ, datarea in trecut, transferurile, costul, amanuntul. */
export function StockGeneralTab() {
  const { error: dischargeError, run } = useServerAction(stockConfigKeys.settings);
  const settings = useStockSettings();

  const setDischarge = (method: number) =>
    run(async () => unwrap(await api.PUT('/api/inventory/retail-discharge-method', { body: { warehouseId: null, method } })), 'inv.cfg.saved');

  return (
    <>
      <SettingsCard title="inv.cfg.general">
        {(d, set) => (
          <fieldset>
            <Choice
              label="inv.cfg.valuation"
              value={d.defaultValuationMethod}
              options={[1, 2, 3, 4].map((m) => [m, methodLabel(m)] as const)}
              onChange={(v) => set({ defaultValuationMethod: v })}
            />
            <p className="muted small">
              {`${t('inv.level.title')}: ${t(d.stockKeepingLevel === 2 ? 'inv.level.depot' : 'inv.level.warehouse')}`} ·{' '}
              <Link to="/stocuri/depozite">{t('inv.level.change')}</Link>
            </p>
            <Choice
              label="inv.cfg.negative"
              value={d.defaultNegativeStockPolicy}
              options={[
                [1, 'inv.negative.blocked'],
                [2, 'inv.negative.allowed'],
              ]}
              onChange={(v) => set({ defaultNegativeStockPolicy: v })}
            />
            <NumberField label="inv.cfg.backdatingDays" value={d.backdatingDays} onChange={(v) => set({ backdatingDays: int(v) })} />
            <Check label="inv.cfg.backdatingWithRight" checked={d.backdatingWithRight} onChange={(v) => set({ backdatingWithRight: v })} />
            <Choice
              label="inv.cfg.transferMode"
              value={d.transferMode}
              options={[
                [1, 'inv.cfg.transfer.1'],
                [2, 'inv.cfg.transfer.2'],
                [3, 'inv.cfg.transfer.3'],
              ]}
              onChange={(v) => set({ transferMode: v })}
            />
            <Choice
              label="inv.cfg.costRecalc"
              value={d.costRecalcScope}
              options={[
                [1, 'inv.cfg.recalc.1'],
                [2, 'inv.cfg.recalc.2'],
              ]}
              onChange={(v) => set({ costRecalcScope: v })}
            />
            <Choice
              label="inv.cfg.landedCost"
              value={d.landedCostAllocation}
              options={[
                [1, 'inv.cfg.landed.1'],
                [2, 'inv.cfg.landed.2'],
                [3, 'inv.cfg.landed.3'],
              ]}
              onChange={(v) => set({ landedCostAllocation: v })}
            />
          </fieldset>
        )}
      </SettingsCard>
      {settings.data !== undefined && (
        <section className="card settings-form">
          <h2>{t('inv.cfg.retailDischarge')}</h2>
          <p className="muted small">{t('inv.cfg.retailDischargeHelp')}</p>
          <Choice
            label="inv.cfg.retailDischargeMethod"
            value={settings.data.retailDischargeMethod ?? 1}
            options={[
              [1, 'inv.cfg.discharge.1'],
              [2, 'inv.cfg.discharge.2'],
            ]}
            onChange={(v) => void setDischarge(v)}
          />
          <ErrorBanner message={dischargeError} />
        </section>
      )}
    </>
  );
}

/** Configurare › Stocuri › Documente (S7 3.8; macheta s7-06): motivele de incarcare si descarcare, cu contarea, TVA-ul si aprobarea. */
export function StockReasonsTab() {
  const reasons = useMovementReasons();
  return (
    <section className="card">
      <div className="node-form">
        <h2 className="form-title">{t('inv.cfg.reasons')}</h2>
        <p className="muted small">{t('inv.cfg.reasonsHelp')}</p>
        {reasons.isError && <LoadError message={reasons.error.message} onRetry={() => void reasons.refetch()} />}
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col">{t('inv.cfg.code')}</th>
              <th scope="col">{t('inv.cfg.name')}</th>
              <th scope="col">{t('inv.cfg.direction')}</th>
              <th scope="col">{t('inv.cfg.deductible')}</th>
              <th scope="col">{t('inv.cfg.attachment')}</th>
              <th scope="col" className="num">
                {t('inv.cfg.approvalThreshold')}
              </th>
              <th scope="col">{t('inv.cfg.posting')}</th>
              <th scope="col">{t('inv.cfg.active')}</th>
            </tr>
          </thead>
          <tbody>
            {(reasons.data ?? []).map((r) => (
              <tr key={r.id}>
                <td>{r.code}</td>
                <td>{r.name}</td>
                <td>{t(r.direction > 0 ? 'inv.cfg.in' : 'inv.cfg.out')}</td>
                <td>{t(r.isDeductible ? 'common.yes' : 'common.no')}</td>
                <td>{t(r.requiresAttachment ? 'common.yes' : 'common.no')}</td>
                <td className="num">{r.approvalThreshold ?? '—'}</td>
                <td>{t(r.noPosting ? 'inv.cfg.noPosting' : 'inv.cfg.posted')}</td>
                <td>{t(r.isActive ? 'common.yes' : 'common.no')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

/** Configurare › Stocuri › Loturi si serii (S7 3.8): alegerea loturilor, avertizarea, loturile neidentificate, identificatorii pe unitate. */
export function StockLotsTab() {
  const { error, run } = useServerAction(stockConfigKeys.configuration);
  const configuration = useStockConfiguration();
  const canIdentifiers = useStockRights()('Settings.SerialIdentifiers');
  const [item, setItem] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [type, setType] = useState('');
  const [rule, setRule] = useState({ sortOrder: '100', requiredAtReceipt: true, requiredAtIssue: false, isUnique: true, onDocuments: false });
  const guard = useDraftGuard([item?.id, type, rule]);

  const saveRule = (body: {
    itemId: number | null;
    itemGroupId: number | null;
    typeCode: string;
    sortOrder: number;
    requiredAtReceipt: boolean;
    requiredAtIssue: boolean;
    isUnique: boolean;
    onDocuments: boolean;
    delete: boolean;
  }) =>
    run(
      async () => unwrap(await api.PUT('/api/inventory/serial-identifier-rules', { body })),
      body.delete ? 'inv.cfg.deleted' : 'inv.cfg.saved',
      body.delete ? undefined : guard.markClean,
    );

  return (
    <>
      <SettingsCard title="inv.cfg.lots">
        {(d, set, x, setX) => (
          <fieldset>
            <Choice
              label="inv.cfg.expiryPick"
              value={d.expiryPickRule}
              options={[
                [1, 'inv.cfg.pick.1'],
                [2, 'inv.cfg.pick.2'],
              ]}
              onChange={(v) => set({ expiryPickRule: v })}
            />
            <NumberField label="inv.cfg.expiryWarning" value={d.expiryWarningDays} onChange={(v) => set({ expiryWarningDays: int(v) })} />
            <Choice
              label="inv.cfg.unidentifiedLot"
              value={x.unidentifiedLotCloseCheck}
              options={[
                [1, 'inv.cfg.unidentified.1'],
                [2, 'inv.cfg.unidentified.2'],
                [0, 'inv.cfg.unidentified.0'],
              ]}
              onChange={(v) => setX({ unidentifiedLotCloseCheck: v })}
            />
          </fieldset>
        )}
      </SettingsCard>
      <section className="card">
        <div className="node-form">
          <h2 className="form-title">{t('inv.cfg.identifiers')}</h2>
          <p className="muted small">{t('inv.cfg.identifiersHelp')}</p>
          {configuration.isError && <LoadError message={configuration.error.message} onRetry={() => void configuration.refetch()} />}
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.cfg.ruleFor')}</th>
                <th scope="col">{t('inv.cfg.identifierType')}</th>
                <th scope="col" className="num">
                  {t('inv.cfg.order')}
                </th>
                <th scope="col">{t('inv.cfg.atReceipt')}</th>
                <th scope="col">{t('inv.cfg.atIssue')}</th>
                <th scope="col">{t('inv.cfg.unique')}</th>
                <th scope="col">{t('inv.cfg.onDocuments')}</th>
                <th scope="col" aria-label={t('common.delete')} />
              </tr>
            </thead>
            <tbody>
              {(configuration.data?.serialRules ?? []).map((r) => (
                <tr key={r.id}>
                  <td>{r.itemName ?? r.itemGroupName ?? '—'}</td>
                  <td>{r.typeCode}</td>
                  <td className="num">{r.sortOrder}</td>
                  <td>{t(r.requiredAtReceipt ? 'common.yes' : 'common.no')}</td>
                  <td>{t(r.requiredAtIssue ? 'common.yes' : 'common.no')}</td>
                  <td>{t(r.isUnique ? 'common.yes' : 'common.no')}</td>
                  <td>{t(r.onDocuments ? 'common.yes' : 'common.no')}</td>
                  <td>
                    {canIdentifiers && (
                      <button
                        type="button"
                        className="btn ghost"
                        title={t('common.delete')}
                        aria-label={t('common.delete')}
                        onClick={() =>
                          void saveRule({
                            itemId: r.itemId ?? null,
                            itemGroupId: r.itemGroupId ?? null,
                            typeCode: r.typeCode,
                            sortOrder: r.sortOrder,
                            requiredAtReceipt: r.requiredAtReceipt,
                            requiredAtIssue: r.requiredAtIssue,
                            isUnique: r.isUnique,
                            onDocuments: r.onDocuments,
                            delete: true,
                          })
                        }
                      >
                        <Trash2 size={16} aria-hidden="true" />
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {canIdentifiers && (
            <div className="chips-row">
              <VariantPicker value={item} onChange={setItem} />
              <select className="chip" aria-label={t('inv.cfg.identifierType')} value={type} onChange={(e) => setType(e.target.value)}>
                <option value="">{t('inv.cfg.chooseType')}</option>
                {(configuration.data?.identifierTypes ?? [])
                  .filter((x) => x.isActive)
                  .map((x) => (
                    <option key={x.code} value={x.code}>{`${x.code} · ${x.name}`}</option>
                  ))}
              </select>
              <input
                className="cell-input num"
                aria-label={t('inv.cfg.order')}
                value={rule.sortOrder}
                onChange={(e) => setRule({ ...rule, sortOrder: e.target.value })}
              />
              <Check label="inv.cfg.atReceipt" checked={rule.requiredAtReceipt} onChange={(v) => setRule({ ...rule, requiredAtReceipt: v })} />
              <Check label="inv.cfg.atIssue" checked={rule.requiredAtIssue} onChange={(v) => setRule({ ...rule, requiredAtIssue: v })} />
              <Check label="inv.cfg.unique" checked={rule.isUnique} onChange={(v) => setRule({ ...rule, isUnique: v })} />
              <Check label="inv.cfg.onDocuments" checked={rule.onDocuments} onChange={(v) => setRule({ ...rule, onDocuments: v })} />
              <button
                type="button"
                className="btn primary"
                disabled={item?.itemId === undefined || type === ''}
                onClick={() =>
                  void saveRule({
                    itemId: item?.itemId ?? null,
                    itemGroupId: null,
                    typeCode: type,
                    sortOrder: int(rule.sortOrder),
                    requiredAtReceipt: rule.requiredAtReceipt,
                    requiredAtIssue: rule.requiredAtIssue,
                    isUnique: rule.isUnique,
                    onDocuments: rule.onDocuments,
                    delete: false,
                  })
                }
              >
                {t('inv.cfg.addRule')}
              </button>
            </div>
          )}
          <ErrorBanner message={error} />
        </div>
      </section>
    </>
  );
}

/** Configurare › Stocuri › Clienti (S7 3.8): rezervarile (durata, avertizarea, alocarea automata), valabilitatea minima si regulile pe client. */
export function StockCustomersTab() {
  const { error, run } = useServerAction(stockConfigKeys.configuration);
  const configuration = useStockConfiguration();
  const canShelfLife = useStockRights()('ItemSettings.Manage');
  const [shelfPartner, setShelfPartner] = useState<{ id: number; name: string } | undefined>();
  const [shelfItem, setShelfItem] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [shelfDays, setShelfDays] = useState('');
  const [resPartner, setResPartner] = useState<{ id: number; name: string } | undefined>();
  const [resDays, setResDays] = useState('');
  const [resPriority, setResPriority] = useState('');

  const shelfGuard = useDraftGuard([shelfPartner?.id, shelfItem?.id, shelfDays]);
  const resGuard = useDraftGuard([resPartner?.id, resDays, resPriority]);

  /** Fara valori, regula clientului se sterge: formularul de adaugare de langa lista ramane cum e. */
  const send = (call: () => Promise<unknown>, deleted: boolean, added: () => void) =>
    run(call, deleted ? 'inv.cfg.deleted' : 'inv.cfg.saved', deleted ? undefined : added);
  const shelf = (body: { partnerId: number; itemId: number | null; itemGroupId: number | null; minRemainingDays: number | null }) =>
    send(async () => unwrap(await api.PUT('/api/inventory/partner-shelf-life-rules', { body })), body.minRemainingDays === null, shelfGuard.markClean);
  const reservation = (body: { partnerId: number; expiryDays: number | null; priority: number | null }) =>
    send(
      async () => unwrap(await api.PUT('/api/inventory/partner-reservation-rules', { body })),
      body.expiryDays === null && body.priority === null,
      resGuard.markClean,
    );
  // Fără valoare se trimite `null`, care șterge regula: un număr nevalid nu are voie să ajungă tot acolo, deci oprește butonul.
  const optional = (v: string) => (v.trim() === '' ? null : int(v));
  const invalid = (v: string) => Number.isNaN(optional(v));

  return (
    <>
      <SettingsCard title="inv.cfg.reservations">
        {(d, set) => (
          <fieldset>
            <NumberField label="inv.cfg.reservationExpiry" value={d.reservationExpiryDays} onChange={(v) => set({ reservationExpiryDays: int(v) })} />
            <NumberField label="inv.cfg.reservationWarn" value={d.reservationWarnDays ?? 2} onChange={(v) => set({ reservationWarnDays: int(v) })} />
            <Check label="inv.cfg.autoAllocate" checked={d.autoAllocateWaiting ?? true} onChange={(v) => set({ autoAllocateWaiting: v })} />
          </fieldset>
        )}
      </SettingsCard>
      <section className="card">
        <div className="node-form">
          <h2 className="form-title">{t('inv.cfg.shelfLife')}</h2>
          {configuration.isError && <LoadError message={configuration.error.message} onRetry={() => void configuration.refetch()} />}
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.cfg.customer')}</th>
                <th scope="col">{t('inv.cfg.ruleFor')}</th>
                <th scope="col" className="num">
                  {t('inv.cfg.minDays')}
                </th>
                <th scope="col" aria-label={t('common.delete')} />
              </tr>
            </thead>
            <tbody>
              {(configuration.data?.shelfLifeRules ?? []).map((r) => (
                <tr key={r.id}>
                  <td>{r.partnerName}</td>
                  <td>{r.itemName ?? r.itemGroupName ?? '—'}</td>
                  <td className="num">{r.minRemainingDays}</td>
                  <td>
                    {canShelfLife && (
                      <button
                        type="button"
                        className="btn ghost"
                        aria-label={t('common.delete')}
                        title={t('common.delete')}
                        onClick={() =>
                          void shelf({ partnerId: r.partnerId, itemId: r.itemId ?? null, itemGroupId: r.itemGroupId ?? null, minRemainingDays: null })
                        }
                      >
                        <Trash2 size={16} aria-hidden="true" />
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {canShelfLife && (
            <div className="chips-row">
              <PartnerPicker value={shelfPartner} onChange={setShelfPartner} placeholder={t('inv.cfg.customer')} />
              <VariantPicker value={shelfItem} onChange={setShelfItem} />
              <input
                className="cell-input num"
                aria-label={t('inv.cfg.minDays')}
                placeholder={t('inv.cfg.minDays')}
                value={shelfDays}
                aria-invalid={invalid(shelfDays)}
                onChange={(e) => setShelfDays(e.target.value)}
              />
              <button
                type="button"
                className="btn primary"
                disabled={shelfPartner === undefined || shelfItem?.itemId === undefined || optional(shelfDays) === null || invalid(shelfDays)}
                onClick={() => {
                  if (shelfPartner !== undefined && shelfItem?.itemId !== undefined)
                    void shelf({ partnerId: shelfPartner.id, itemId: shelfItem.itemId, itemGroupId: null, minRemainingDays: optional(shelfDays) });
                }}
              >
                {t('inv.cfg.addRule')}
              </button>
            </div>
          )}
        </div>
      </section>
      <section className="card">
        <div className="node-form">
          <h2 className="form-title">{t('inv.cfg.reservationRules')}</h2>
          <table className="inline-table">
            <thead>
              <tr>
                <th scope="col">{t('inv.cfg.customer')}</th>
                <th scope="col" className="num">
                  {t('inv.cfg.reservationExpiry')}
                </th>
                <th scope="col" className="num">
                  {t('inv.cfg.priority')}
                </th>
                <th scope="col" aria-label={t('common.delete')} />
              </tr>
            </thead>
            <tbody>
              {(configuration.data?.reservationRules ?? []).map((r) => (
                <tr key={r.id}>
                  <td>{r.partnerName}</td>
                  <td className="num">{r.expiryDays ?? '—'}</td>
                  <td className="num">{r.priority ?? '—'}</td>
                  <td>
                    <button
                      type="button"
                      className="btn ghost"
                      aria-label={t('common.delete')}
                      title={t('common.delete')}
                      onClick={() => void reservation({ partnerId: r.partnerId, expiryDays: null, priority: null })}
                    >
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="chips-row">
            <PartnerPicker value={resPartner} onChange={setResPartner} placeholder={t('inv.cfg.customer')} />
            <input
              className="cell-input num"
              aria-label={t('inv.cfg.reservationExpiry')}
              placeholder={t('inv.cfg.reservationExpiry')}
              value={resDays}
              aria-invalid={invalid(resDays)}
              onChange={(e) => setResDays(e.target.value)}
            />
            <input
              className="cell-input num"
              aria-label={t('inv.cfg.priority')}
              placeholder={t('inv.cfg.priority')}
              value={resPriority}
              aria-invalid={invalid(resPriority)}
              onChange={(e) => setResPriority(e.target.value)}
            />
            <button
              type="button"
              className="btn primary"
              disabled={resPartner === undefined || (optional(resDays) === null && optional(resPriority) === null) || invalid(resDays) || invalid(resPriority)}
              onClick={() => {
                if (resPartner !== undefined) void reservation({ partnerId: resPartner.id, expiryDays: optional(resDays), priority: optional(resPriority) });
              }}
            >
              {t('inv.cfg.addRule')}
            </button>
          </div>
          <ErrorBanner message={error} />
        </div>
      </section>
    </>
  );
}

/** Configurare › Stocuri › Inventar (S7 3.8): blocarea, numararea oarba, pragurile de renumarare si aprobare, inventarul la predare. */
export function StockCountTab() {
  return (
    <SettingsCard title="inv.cfg.count">
      {(d, set, x, setX) => (
        <fieldset>
          <Choice
            label="inv.cfg.freeze"
            value={d.countFreezeMode}
            options={[
              [1, 'inv.cfg.freeze.1'],
              [2, 'inv.cfg.freeze.2'],
            ]}
            onChange={(v) => set({ countFreezeMode: v })}
          />
          <Check label="inv.cfg.blind" checked={x.countBlind} onChange={(v) => setX({ countBlind: v })} />
          <NumberField label="inv.cfg.recountPct" value={x.countRecountPct} onChange={(v) => setX({ countRecountPct: v })} />
          <NumberField label="inv.cfg.recountValue" value={x.countRecountValue} onChange={(v) => setX({ countRecountValue: v })} />
          <NumberField
            label="inv.cfg.approvalThreshold"
            value={x.countApprovalThreshold ?? ''}
            onChange={(v) => setX({ countApprovalThreshold: v.trim() === '' ? null : v })}
          />
          <Check label="inv.cfg.countOnHandover" checked={d.requireCountOnHandover} onChange={(v) => set({ requireCountOnHandover: v })} />
          <p className="muted small">
            <Link to="/stocuri/inventar/norme">{t('inv.cfg.normsLink')}</Link>
          </p>
        </fieldset>
      )}
    </SettingsCard>
  );
}

/** Configurare › Stocuri › Rapoarte si declaratii (S7 3.8): intervalele de vechime, zilele fara miscare, ora concordantei. */
export function StockReportsTab() {
  const stopped = useErrorStop();
  const queryClient = useQueryClient();
  const { error, setError, run } = useServerAction();
  const buckets = useAgingBuckets();
  const [draft, setDraft] = useState<AgingBucketInput[] | undefined>();
  useUnsavedChanges(draft !== undefined);
  const rows: AgingBucketInput[] = draft ?? (buckets.data ?? []).map((b) => ({ fromDays: b.fromDays, depreciationPct: decimalText(b.depreciationPct) }));

  const saveBuckets = async () => {
    const invalid = bucketsError(rows);
    if (stopped(invalid !== undefined)) {
      setError(t(`inv.cfg.buckets.${invalid}` as TextKey));
      return;
    }
    const ordered = [...rows].sort((a, b) => a.fromDays - b.fromDays);
    const sent = ordered.map((r) => ({ ...r, depreciationPct: decimalForApi(r.depreciationPct) }));
    await run(
      () => withShownRows(async () => unwrap(await api.PUT('/api/inventory/aging-buckets', { body: { buckets: sent } })), ordered, positionIn(rows)),
      'inv.cfg.saved',
      (saved) => {
        queryClient.setQueryData(stockConfigKeys.buckets, saved);
        setDraft(undefined);
      },
    );
  };
  const edit = (i: number, patch: Partial<AgingBucketInput>) => setDraft(rows.map((r, j) => (j === i ? { ...r, ...patch } : r)));

  return (
    <>
      <SettingsCard title="inv.cfg.reports">
        {(_, __, x, setX) => (
          <fieldset>
            <NumberField label="inv.cfg.noMovementDays" value={x.noMovementDays} onChange={(v) => setX({ noMovementDays: int(v) })} />
            <label>
              {t('inv.cfg.reconciliationTime')}
              <input className="cell-input" type="time" value={x.reconciliationTime} onChange={(e) => setX({ reconciliationTime: e.target.value })} />
            </label>
          </fieldset>
        )}
      </SettingsCard>
      <section className="card settings-form">
        <h2>{t('inv.cfg.agingBuckets')}</h2>
        <p className="muted small">{t('inv.cfg.agingHelp')}</p>
        {buckets.isError && <LoadError message={buckets.error.message} onRetry={() => void buckets.refetch()} />}
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col" className="num">
                {t('inv.cfg.fromDays')}
              </th>
              <th scope="col" className="num">
                {t('inv.cfg.depreciationPct')}
              </th>
              <th scope="col" aria-label={t('common.delete')} />
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i}>
                <td className="num">
                  <input
                    className="cell-input num"
                    aria-label={t('inv.cfg.fromDays')}
                    value={r.fromDays}
                    onChange={(e) => edit(i, { fromDays: int(e.target.value) })}
                  />
                </td>
                <td className="num">
                  <input
                    className="cell-input num"
                    aria-label={t('inv.cfg.depreciationPct')}
                    value={r.depreciationPct}
                    onChange={(e) => edit(i, { depreciationPct: e.target.value })}
                  />
                </td>
                <td>
                  <button type="button" className="btn ghost" aria-label={t('common.delete')} onClick={() => setDraft(rows.filter((_, j) => j !== i))}>
                    <Trash2 size={16} aria-hidden="true" />
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <div className="actions">
          <button
            type="button"
            className="btn ghost"
            disabled={buckets.data === undefined || rows.length >= 10}
            onClick={() => setDraft([...rows, { fromDays: (rows.at(-1)?.fromDays ?? 0) + 30, depreciationPct: '0' }])}
          >
            {t('inv.cfg.addBucket')}
          </button>
          {/* Se trimite toata lista: fara cea citita, salvarea ar sterge intervalele de pe server. */}
          <button type="button" className="btn primary" disabled={buckets.data === undefined} onClick={() => void saveBuckets()}>
            {t('common.save')}
          </button>
        </div>
        <ErrorBanner message={error} />
      </section>
      <section className="card">
        <p className="muted small">{t('inv.cfg.declarationsPending')}</p>
      </section>
    </>
  );
}

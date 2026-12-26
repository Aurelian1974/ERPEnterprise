import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { openRecord } from '../components/openRecord';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { useExclusive } from '../components/useExclusive';
import { t, type TextKey } from '../i18n';
import {
  NomenclatureKind,
  PAYMENT_KINDS,
  REASON_KINDS,
  SHIPPING_KINDS,
  errorText,
  numberText,
  optionalNumber,
  salesApi,
  salesKeys,
  usePaymentMethods,
  useSalesNomenclature,
  type PaymentMethod,
  type SalesNomenclatureRow,
  type SaveSalesNomenclature,
} from './salesApi';

type Section = 'payment' | 1 | 2 | 3 | 4;
const SECTIONS: readonly (readonly [Section, TextKey])[] = [
  ['payment', 'sales.nom.payment'],
  [NomenclatureKind.customerGroup, 'sales.nom.kind.1'],
  [NomenclatureKind.salesChannel, 'sales.nom.kind.2'],
  [NomenclatureKind.shippingMethod, 'sales.nom.kind.3'],
  [NomenclatureKind.reasonCode, 'sales.nom.kind.4'],
];

/** Configurare › Vânzări › Nomenclatoare (02.03, V1 3.8; macheta v1-08). Valorile livrate se redenumesc sau se dezactivează; codul folosit nu se schimbă. */
export function SalesNomenclaturesTab({ user }: { readonly user: CurrentUser }) {
  const [section, setSection] = useState<Section>('payment');
  return (
    <section className="card sales-panel">
      <h2>{t('sales.nom.title')}</h2>
      <p className="muted small">{t('sales.nom.subtitle')}</p>
      <div className="chips-row" role="tablist" aria-label={t('sales.nom.title')}>
        {SECTIONS.map(([key, label]) => (
          <button
            key={key}
            type="button"
            role="tab"
            aria-selected={section === key}
            className={section === key ? 'chip on' : 'chip'}
            onClick={() => key !== section && unsavedChanges.whenDiscarded(() => setSection(key), 'form')}
          >
            {t(label)}
          </button>
        ))}
      </div>
      {section === 'payment' ? (
        <PaymentMethodsSection canManage={user.permissions.includes('Core.Nomenclature.Manage')} />
      ) : (
        <NomenclatureSection key={section} kind={section} canManage={user.permissions.includes('Sales.Nomenclature.Manage')} />
      )}
      <p className="muted small">{t('sales.nom.seedNote')}</p>
    </section>
  );
}

const origin = (isSystem: boolean) => t(isSystem ? 'sales.nom.system' : 'sales.nom.company');

function NomenclatureSection({ kind, canManage }: { readonly kind: 1 | 2 | 3 | 4; readonly canManage: boolean }) {
  const rows = useSalesNomenclature(kind);
  const methods = usePaymentMethods();
  const [selected, setSelected] = useState<SalesNomenclatureRow | 'new' | undefined>();
  const open = (next: SalesNomenclatureRow | 'new') => openRecord(selected === 'new' ? {} : selected, next === 'new' ? {} : next, () => setSelected(next));
  const methodName = (id: number | null | undefined) => methods.data?.methods.find((m) => m.id === id)?.code ?? '—';
  const extra = (row: SalesNomenclatureRow): string => {
    if (kind === NomenclatureKind.customerGroup) {
      const parts = [
        row.paymentTermDays === null || row.paymentTermDays === undefined ? null : t('sales.nom.termDays', { days: row.paymentTermDays }),
        row.creditCheckMode === null || row.creditCheckMode === undefined ? null : t(`sales.mode.${row.creditCheckMode}` as TextKey),
        row.paymentMethodId === null || row.paymentMethodId === undefined ? null : methodName(row.paymentMethodId),
      ];
      return parts.filter((p) => p !== null).join(' · ') || '—';
    }
    if (kind === NomenclatureKind.shippingMethod) {
      return (
        [
          row.shippingKind === null || row.shippingKind === undefined ? null : t(`sales.shipping.${row.shippingKind}` as TextKey),
          row.requiresVehicle === true ? t('sales.nom.vehicle') : null,
        ]
          .filter((p) => p !== null)
          .join(' · ') || '—'
      );
    }
    if (kind === NomenclatureKind.reasonCode) {
      return (
        [
          row.reasonKind === null || row.reasonKind === undefined ? null : t(`sales.reason.${row.reasonKind}` as TextKey),
          row.requiresNote === true ? t('sales.nom.note') : null,
        ]
          .filter((p) => p !== null)
          .join(' · ') || '—'
      );
    }
    return '—';
  };

  return (
    <div className="split">
      <div>
        <div className="toolbar">
          <span className="muted">{t(`sales.nom.hint.${kind}` as TextKey)}</span>
          {canManage && (
            <button type="button" className="btn ghost" onClick={() => open('new')}>
              {t('sales.nom.add')}
            </button>
          )}
        </div>
        {rows.isError ? (
          <LoadError message={errorText(rows.error)} onRetry={() => void rows.refetch()} />
        ) : (
          <table className="simple pick-list">
            <thead>
              <tr>
                <th scope="col">{t('field.code')}</th>
                <th scope="col">{t('field.name')}</th>
                <th scope="col">{t('sales.nom.details')}</th>
                <th scope="col">{t('sales.nom.origin')}</th>
                <th scope="col">{t('common.active')}</th>
              </tr>
            </thead>
            <tbody>
              {(rows.data ?? []).map((row) => (
                <tr key={row.id} className={selected !== 'new' && selected?.id === row.id ? 'current' : ''} onClick={() => canManage && open(row)}>
                  <td>
                    <code>{row.code}</code>
                  </td>
                  <td>{row.name}</td>
                  <td className="muted">{extra(row)}</td>
                  <td>
                    {origin(row.isSystem)}
                    {row.isUsed && <span className="pill">{t('sales.nom.used')}</span>}
                  </td>
                  <td>{t(row.isActive ? 'common.yes' : 'common.no')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {rows.data !== undefined && rows.data.length === 0 && <p className="muted">{t('sales.nom.empty')}</p>}
      </div>
      {selected !== undefined && (
        <NomenclatureForm
          key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
          kind={kind}
          row={selected === 'new' ? undefined : selected}
          methods={methods.data?.methods ?? []}
          onDone={() => setSelected(undefined)}
        />
      )}
    </div>
  );
}

interface NomenclatureDraft {
  code: string;
  name: string;
  isActive: boolean;
  reasonKind: number | null;
  requiresNote: boolean;
  shippingKind: number | null;
  requiresVehicle: boolean;
  paymentTermDays: string;
  creditCheckMode: number | null;
  paymentMethodId: number | null;
}

/** Corpul cererii: campurile altor feluri de nomenclator raman null. */
export function toSaveNomenclature(kind: number, id: number | null, d: NomenclatureDraft, rowVersion: string | null): SaveSalesNomenclature {
  const group = kind === NomenclatureKind.customerGroup;
  return {
    kind,
    id,
    code: d.code.trim().toUpperCase(),
    name: d.name.trim(),
    isActive: d.isActive,
    rowVersion,
    reasonKind: kind === NomenclatureKind.reasonCode ? d.reasonKind : null,
    requiresNote: kind === NomenclatureKind.reasonCode ? d.requiresNote : null,
    shippingKind: kind === NomenclatureKind.shippingMethod ? d.shippingKind : null,
    requiresVehicle: kind === NomenclatureKind.shippingMethod ? d.requiresVehicle : null,
    paymentTermDays: group ? optionalNumber(d.paymentTermDays) : null,
    creditCheckMode: group ? d.creditCheckMode : null,
    paymentMethodId: group ? d.paymentMethodId : null,
  };
}

function NomenclatureForm({
  kind,
  row,
  methods,
  onDone,
}: {
  readonly kind: number;
  readonly row: SalesNomenclatureRow | undefined;
  readonly methods: readonly PaymentMethod[];
  readonly onDone: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const initial: NomenclatureDraft = {
    code: row?.code ?? '',
    name: row?.name ?? '',
    isActive: row?.isActive ?? true,
    reasonKind: row?.reasonKind ?? (kind === NomenclatureKind.reasonCode ? 1 : null),
    requiresNote: row?.requiresNote ?? false,
    shippingKind: row?.shippingKind ?? (kind === NomenclatureKind.shippingMethod ? 1 : null),
    requiresVehicle: row?.requiresVehicle ?? false,
    paymentTermDays: numberText(row?.paymentTermDays),
    creditCheckMode: row?.creditCheckMode ?? null,
    paymentMethodId: row?.paymentMethodId ?? null,
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  const set = (patch: Partial<NomenclatureDraft>) => setD({ ...d, ...patch });
  const termInvalid = kind === NomenclatureKind.customerGroup && Number.isNaN(optionalNumber(d.paymentTermDays) ?? 0);

  const save = exclusive(async () => {
    setError(undefined);
    try {
      await salesApi.saveNomenclature(toSaveNomenclature(kind, row?.id ?? null, d, row?.rowVersion ?? null));
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.nomenclature(kind) });
      notify(t('common.saved'));
      onDone();
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="card detail-card node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h3 className="form-title">{row === undefined ? t('sales.nom.add') : row.name}</h3>
      <ErrorBanner message={error} />
      <div className="grid g2">
        <label className="stacked">
          {t('field.code')}
          <input className="cell-input" value={d.code} maxLength={20} disabled={row?.isUsed === true} onChange={(e) => set({ code: e.target.value })} />
          {row?.isUsed === true && <span className="muted small">{t('sales.nom.codeLocked')}</span>}
        </label>
        <label className="stacked">
          {t('field.name')}
          <input className="cell-input" value={d.name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
        </label>
        {kind === NomenclatureKind.customerGroup && (
          <>
            <label className="stacked">
              {t('sales.terms.paymentTerm')}
              <input
                className="cell-input num"
                inputMode="numeric"
                value={d.paymentTermDays}
                aria-invalid={termInvalid}
                onChange={(e) => set({ paymentTermDays: e.target.value })}
              />
            </label>
            <label className="stacked">
              {t('sales.terms.creditMode')}
              <select
                className="cell-input"
                value={d.creditCheckMode ?? ''}
                onChange={(e) => set({ creditCheckMode: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('sales.nom.fromCompany')}</option>
                {[0, 1, 2].map((m) => (
                  <option key={m} value={m}>
                    {t(`sales.mode.${m}` as TextKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('sales.terms.paymentMethod')}
              <select
                className="cell-input"
                value={d.paymentMethodId ?? ''}
                onChange={(e) => set({ paymentMethodId: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('sales.nom.fromCompany')}</option>
                {methods
                  .filter((m) => m.isActive || m.id === d.paymentMethodId)
                  .map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.code} · {m.name}
                    </option>
                  ))}
              </select>
            </label>
          </>
        )}
        {kind === NomenclatureKind.shippingMethod && (
          <label className="stacked">
            {t('sales.nom.shippingKind')}
            <select className="cell-input" value={d.shippingKind ?? 1} onChange={(e) => set({ shippingKind: Number(e.target.value) })}>
              {SHIPPING_KINDS.map((k) => (
                <option key={k} value={k}>
                  {t(`sales.shipping.${k}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        )}
        {kind === NomenclatureKind.reasonCode && (
          <label className="stacked">
            {t('sales.nom.reasonKind')}
            <select
              className="cell-input"
              value={d.reasonKind ?? 1}
              disabled={row?.isUsed === true}
              onChange={(e) => set({ reasonKind: Number(e.target.value) })}
            >
              {REASON_KINDS.map((k) => (
                <option key={k} value={k}>
                  {t(`sales.reason.${k}` as TextKey)}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      {kind === NomenclatureKind.shippingMethod && (
        <label className="check">
          <input type="checkbox" checked={d.requiresVehicle} onChange={(e) => set({ requiresVehicle: e.target.checked })} />
          {t('sales.nom.vehicle')}
        </label>
      )}
      {kind === NomenclatureKind.reasonCode && (
        <label className="check">
          <input type="checkbox" checked={d.requiresNote} onChange={(e) => set({ requiresNote: e.target.checked })} />
          {t('sales.nom.note')}
        </label>
      )}
      <label className="check">
        <input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={!dirty || termInvalid || d.code.trim() === '' || d.name.trim() === ''}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}

function PaymentMethodsSection({ canManage }: { readonly canManage: boolean }) {
  const data = usePaymentMethods();
  const [selected, setSelected] = useState<PaymentMethod | 'new' | undefined>();
  const open = (next: PaymentMethod | 'new') => openRecord(selected === 'new' ? {} : selected, next === 'new' ? {} : next, () => setSelected(next));
  return (
    <div className="split">
      <div>
        <div className="toolbar">
          <span className="muted">{t('sales.nom.paymentHint')}</span>
          {canManage && (
            <button type="button" className="btn ghost" onClick={() => open('new')}>
              {t('sales.nom.addPayment')}
            </button>
          )}
        </div>
        {data.isError ? (
          <LoadError message={errorText(data.error)} onRetry={() => void data.refetch()} />
        ) : (
          <table className="simple pick-list">
            <thead>
              <tr>
                <th scope="col">{t('field.code')}</th>
                <th scope="col">{t('field.name')}</th>
                <th scope="col">{t('sales.nom.meansCode')}</th>
                <th scope="col">{t('sales.nom.paymentKind')}</th>
                <th scope="col">{t('sales.nom.immediate')}</th>
                <th scope="col">{t('sales.nom.origin')}</th>
                <th scope="col">{t('common.active')}</th>
              </tr>
            </thead>
            <tbody>
              {(data.data?.methods ?? []).map((m) => (
                <tr key={m.id} className={selected !== 'new' && selected?.id === m.id ? 'current' : ''} onClick={() => canManage && open(m)}>
                  <td>
                    <code>{m.code}</code>
                  </td>
                  <td>{m.name}</td>
                  <td>
                    {m.paymentMeansCode} · {m.paymentMeansName}
                  </td>
                  <td>{t(`sales.payKind.${m.kind}` as TextKey)}</td>
                  <td>{t(m.requiresImmediatePayment ? 'common.yes' : 'common.no')}</td>
                  <td>{origin(m.isSystem)}</td>
                  <td>{t(m.isActive ? 'common.yes' : 'common.no')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      {selected !== undefined && data.data !== undefined && (
        <PaymentMethodForm
          key={selected === 'new' ? 'new' : `${selected.id}-${selected.rowVersion}`}
          method={selected === 'new' ? undefined : selected}
          meansCodes={data.data.meansCodes}
          onDone={() => setSelected(undefined)}
        />
      )}
    </div>
  );
}

function PaymentMethodForm({
  method,
  meansCodes,
  onDone,
}: {
  readonly method: PaymentMethod | undefined;
  readonly meansCodes: readonly { code: string; nameRo: string }[];
  readonly onDone: () => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const exclusive = useExclusive();
  const initial = {
    code: method?.code ?? '',
    name: method?.name ?? '',
    paymentMeansCode: method?.paymentMeansCode ?? meansCodes[0]?.code ?? '',
    kind: method?.kind ?? 1,
    requiresImmediatePayment: method?.requiresImmediatePayment ?? false,
    isActive: method?.isActive ?? true,
    sortOrder: numberText(method?.sortOrder ?? 100),
  };
  const [d, setD] = useState(initial);
  const [error, setError] = useState<string | undefined>();
  const dirty = JSON.stringify(d) !== JSON.stringify(initial);
  const guard = useUnsavedChanges(dirty);
  const set = (patch: Partial<typeof initial>) => setD({ ...d, ...patch });
  const sortOrder = optionalNumber(d.sortOrder) ?? Number.NaN;
  const invalid = !Number.isInteger(sortOrder) || d.code.trim() === '' || d.name.trim() === '';

  const save = exclusive(async () => {
    setError(undefined);
    try {
      await salesApi.savePaymentMethod({
        id: method?.id ?? null,
        code: d.code.trim().toUpperCase(),
        name: d.name.trim(),
        paymentMeansCode: d.paymentMeansCode,
        kind: d.kind,
        requiresImmediatePayment: d.requiresImmediatePayment,
        isActive: d.isActive,
        sortOrder,
        rowVersion: method?.rowVersion ?? null,
      });
      guard.markClean();
      await queryClient.invalidateQueries({ queryKey: salesKeys.paymentMethods });
      notify(t('common.saved'));
      onDone();
    } catch (e) {
      const message = errorText(e);
      setError(message);
      notify(message, 'error');
    }
  });

  return (
    <form
      className="card detail-card node-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <h3 className="form-title">{method === undefined ? t('sales.nom.addPayment') : method.name}</h3>
      <ErrorBanner message={error} />
      <div className="grid g2">
        <label className="stacked">
          {t('field.code')}
          <input className="cell-input" value={d.code} maxLength={20} disabled={method?.isSystem === true} onChange={(e) => set({ code: e.target.value })} />
        </label>
        <label className="stacked">
          {t('field.name')}
          <input className="cell-input" value={d.name} maxLength={100} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="stacked">
          {t('sales.nom.meansCode')}
          <select className="cell-input" value={d.paymentMeansCode} onChange={(e) => set({ paymentMeansCode: e.target.value })}>
            {meansCodes.map((c) => (
              <option key={c.code} value={c.code}>
                {c.code} · {c.nameRo}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('sales.nom.paymentKind')}
          <select className="cell-input" value={d.kind} onChange={(e) => set({ kind: Number(e.target.value) })}>
            {PAYMENT_KINDS.map((k) => (
              <option key={k} value={k}>
                {t(`sales.payKind.${k}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('addressType.order')}
          <input className="cell-input num" inputMode="numeric" value={d.sortOrder} onChange={(e) => set({ sortOrder: e.target.value })} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={d.requiresImmediatePayment} onChange={(e) => set({ requiresImmediatePayment: e.target.checked })} />
        {t('sales.nom.immediateHelp')}
      </label>
      <label className="check">
        <input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('field.isActive')}
      </label>
      <div className="actions end">
        <button type="button" className="btn ghost" onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="submit" className="btn primary" disabled={!dirty || invalid}>
          {t('common.save')}
        </button>
      </div>
    </form>
  );
}

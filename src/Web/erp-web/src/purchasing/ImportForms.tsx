import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { withShownRows } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useErrorStop } from '../components/useErrorStop';
import { LoadError } from '../components/LoadError';
import { openRecord } from '../components/openRecord';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useServerAction } from '../components/useServerAction';
import { PartnerPicker } from '../inventory/LotPickers';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { invoiceKeys } from './invoicesApi';
import {
  COMPONENT_LABEL,
  SHIPMENT_STATUS_LABEL,
  importApi,
  importKeys,
  useCountryGroups,
  useDutyRates,
  useImportShipment,
  useTradeNomenclatures,
  type CustomsDetail,
  type ImportShipment,
  type InvoiceTrade,
} from './importApi';
import {
  countryGroupPayload,
  countryGroupProblems,
  customsDraft,
  customsPayload,
  customsProblems,
  dutyRateDraft,
  dutyRatePayload,
  dutyRateProblems,
  emptyCustomsLine,
  emptyExpectedCost,
  shipmentDraft,
  shipmentPayload,
  shipmentProblems,
  tradeDraft,
  tradePayload,
  tradeProblems,
  type CountryGroup,
  type CountryGroupDraft,
  type CustomsDraft,
  type CustomsLineDraft,
  type DutyRate,
  type DutyRateDraft,
  type ShipmentDraft,
  type TradeDraft,
} from './importFormModel';
import { problemText } from './purchasingApi';
import { trailKeys } from './trailApi';
import { ambiguousNumberMessage } from '../format/typedNumber';

// Formularele de editare ale importului (02.04 A6): liniile DVI-ului (a6-01), comerțul exterior al facturii (a6-04), ratele vamale cu
// grupurile de țări și fișa dosarului de import. Serverul recalculează taxele; formularul doar validează forma înainte de trimitere.

/** O scriere din formularele importului: recitește datele importului, facturile și drumul documentelor. */
const useImportSave = () => useServerAction(importKeys.all, invoiceKeys.all, trailKeys.all);

/** Textul erorii unui câmp; la un număr scris ambiguu, cele două scrieri. */
const problemOf = (problem: TextKey | undefined, value: string, isNumber = false): string | undefined =>
  problem === undefined ? undefined : ((isNumber ? ambiguousNumberMessage(value) : undefined) ?? t(problem));

function FieldError({ problem, value = '', num }: { readonly problem: TextKey | undefined; readonly value?: string; readonly num?: boolean | undefined }) {
  return problem === undefined ? null : (
    <span className="field-error" role="alert">
      {problemOf(problem, value, num)}
    </span>
  );
}

/** Celulă de text dintr-un tabel editabil, cu eticheta accesibilă și marcajul de eroare. */
function Cell({
  value,
  onChange,
  label,
  problem,
  num,
  upper,
  size,
}: {
  readonly value: string;
  readonly onChange: (value: string) => void;
  readonly label: string;
  readonly problem?: TextKey | undefined;
  readonly num?: boolean | undefined;
  readonly upper?: boolean | undefined;
  readonly size?: number | undefined;
}) {
  return (
    <input
      className={num === true ? 'cell-input num' : 'cell-input'}
      inputMode={num === true ? 'decimal' : undefined}
      aria-label={label}
      title={problemOf(problem, value, num) ?? label}
      aria-invalid={problem !== undefined}
      value={value}
      size={size}
      onChange={(e) => onChange(upper === true ? e.target.value.toUpperCase() : e.target.value)}
    />
  );
}

function LabeledInput({
  label,
  value,
  onChange,
  problem,
  type,
  num,
  upper,
  maxLength,
}: {
  readonly label: string;
  readonly value: string;
  readonly onChange: (value: string) => void;
  readonly problem?: TextKey | undefined;
  readonly type?: string;
  readonly num?: boolean;
  readonly upper?: boolean;
  readonly maxLength?: number;
}) {
  return (
    <label className="field">
      <span>{label}</span>
      <input
        type={type ?? 'text'}
        inputMode={num === true ? 'decimal' : undefined}
        value={value}
        maxLength={maxLength}
        aria-invalid={problem !== undefined}
        onChange={(e) => onChange(upper === true ? e.target.value.toUpperCase() : e.target.value)}
      />
      <FieldError problem={problem} value={value} num={num} />
    </label>
  );
}

const CUSTOMS_LINE_FIELDS: readonly { key: keyof CustomsLineDraft; label: TextKey; num?: boolean; upper?: boolean; size?: number }[] = [
  { key: 'ncCode', label: 'purch.customs.cn', size: 10 },
  { key: 'originCountryCode', label: 'purch.customs.origin', upper: true, size: 3 },
  { key: 'preferenceCode', label: 'purch.customs.preference', size: 4 },
  { key: 'netMassKg', label: 'purch.customs.mass', num: true, size: 8 },
  { key: 'supplementaryQty', label: 'purch.imp.supplementary', num: true, size: 7 },
  { key: 'invoiceValueCurrency', label: 'purch.imp.invoiceValue', num: true, size: 9 },
  { key: 'customsValueRon', label: 'purch.customs.value', num: true, size: 9 },
  { key: 'dutyRatePct', label: 'purch.imp.dutyRate', num: true, size: 5 },
  { key: 'dutyRon', label: 'purch.customs.duty', num: true, size: 8 },
  { key: 'additionalDutyRatePct', label: 'purch.imp.additionalRate', num: true, size: 5 },
  { key: 'additionalDutyRon', label: 'purch.imp.additional', num: true, size: 8 },
  { key: 'exciseRon', label: 'purch.imp.excise', num: true, size: 7 },
  { key: 'otherTaxesRon', label: 'purch.imp.otherTaxes', num: true, size: 7 },
  { key: 'vatRatePct', label: 'purch.imp.vatRate', num: true, size: 4 },
  { key: 'vatRon', label: 'purch.customs.vat', num: true, size: 8 },
];

/** a6-01: editarea DVI-ului în ciornă: antetul și liniile; taxa sau TVA-ul lăsate goale se calculează pe server din rate. */
export function CustomsEditForm({ detail, onSaved, onClose }: { readonly detail: CustomsDetail; readonly onSaved: () => void; readonly onClose: () => void }) {
  const stopped = useErrorStop();
  const { rowVersion, ...read } = customsDraft(detail);
  const form = useMergedDraft<Omit<CustomsDraft, 'rowVersion'>>(read, rowVersion);
  const { set, version, draft: fields } = form;
  const draft = useMemo<CustomsDraft>(() => ({ ...fields, rowVersion: version ?? rowVersion }), [fields, version, rowVersion]);
  const [touched, setTouched] = useState(false);
  const [warnings, setWarnings] = useState<readonly string[]>([]);
  const { error, busy, run } = useImportSave();
  const problems = useMemo(() => customsProblems(draft), [draft]);
  const shown = touched ? problems : {};
  const setLine = (index: number, patch: Partial<CustomsLineDraft>) => set({ lines: draft.lines.map((l, i) => (i === index ? { ...l, ...patch } : l)) });
  const submit = () => {
    setTouched(true);
    if (stopped(Object.keys(problems).length > 0)) return;
    void run(
      () => importApi.saveCustoms(customsPayload(detail.header.id, draft)),
      'purch.imp.customsSaved',
      (r) => {
        form.saved(fields, r.rowVersion);
        setWarnings(r.warnings);
        onSaved();
        if (r.warnings.length === 0) onClose();
      },
    );
  };
  return (
    <section className="card" aria-label={t('purch.imp.customsEdit')}>
      <h2>{t('purch.imp.customsEdit')}</h2>
      {error !== undefined && <ErrorBanner message={error} />}
      {warnings.length > 0 && (
        <div className="banner warn" role="status">
          {warnings.map((w) => (
            <div key={w}>{w}</div>
          ))}
        </div>
      )}
      <div className="form-grid">
        <LabeledInput label="MRN" value={draft.mrn} upper maxLength={18} onChange={(mrn) => set({ mrn })} problem={shown.mrn} />
        <LabeledInput
          label={t('purch.customs.date')}
          type="date"
          value={draft.declarationDate}
          onChange={(declarationDate) => set({ declarationDate })}
          problem={shown.declarationDate}
        />
        <LabeledInput
          label={t('purch.customs.rate')}
          num
          value={draft.customsExchangeRate}
          onChange={(customsExchangeRate) => set({ customsExchangeRate })}
          problem={shown.customsExchangeRate}
        />
        <LabeledInput
          label={t('purch.imp.office')}
          value={draft.customsOfficeCode}
          upper
          maxLength={8}
          onChange={(customsOfficeCode) => set({ customsOfficeCode })}
        />
        <LabeledInput
          label={t('purch.imp.dispatch')}
          value={draft.dispatchCountryCode}
          upper
          maxLength={2}
          onChange={(dispatchCountryCode) => set({ dispatchCountryCode })}
          problem={shown.dispatchCountryCode}
        />
        <LabeledInput
          label={t('purch.customs.origin')}
          value={draft.originCountryCode}
          upper
          maxLength={2}
          onChange={(originCountryCode) => set({ originCountryCode })}
          problem={shown.originCountryCode}
        />
        <LabeledInput label={t('purch.customs.preference')} value={draft.preferenceCode} maxLength={3} onChange={(preferenceCode) => set({ preferenceCode })} />
        <LabeledInput
          label={t('purch.imp.proofType')}
          value={draft.proofOfOriginType}
          maxLength={20}
          onChange={(proofOfOriginType) => set({ proofOfOriginType })}
        />
        <LabeledInput label={t('purch.imp.proofNo')} value={draft.proofOfOriginNo} maxLength={40} onChange={(proofOfOriginNo) => set({ proofOfOriginNo })} />
        <LabeledInput label={t('purch.imp.regime')} value={draft.customsRegime} maxLength={4} onChange={(customsRegime) => set({ customsRegime })} />
        <label className="field">
          <span>{t('purch.customs.vatMode')}</span>
          <select value={draft.vatPaymentMode} onChange={(e) => set({ vatPaymentMode: Number(e.target.value) })}>
            <option value={1}>{t('purch.customs.vatMode.1')}</option>
            <option value={2}>{t('purch.customs.vatMode.2')}</option>
          </select>
        </label>
        <LabeledInput label={t('purch.imp.notes')} value={draft.notes} maxLength={500} onChange={(notes) => set({ notes })} />
      </div>
      <p className="muted small">{t('purch.imp.customsHint')}</p>
      <div className="table-scroll">
        <table className="simple compact">
          <thead>
            <tr>
              <th>#</th>
              {CUSTOMS_LINE_FIELDS.map((f) => (
                <th key={f.key} className={f.num === true ? 'num' : undefined}>
                  {t(f.label)}
                </th>
              ))}
              <th />
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((l, i) => (
              <tr key={l.key}>
                <td>
                  {i + 1}
                  {l.invoiceLineIds.length > 0 && (
                    <span className="muted small" title={t('purch.imp.linkedLines')}>
                      {' '}
                      ↔{l.invoiceLineIds.length}
                    </span>
                  )}
                </td>
                {CUSTOMS_LINE_FIELDS.map((f) => (
                  <td key={f.key}>
                    <Cell
                      value={l[f.key] as string}
                      label={`${t(f.label)} ${String(i + 1)}`}
                      num={f.num}
                      upper={f.upper}
                      size={f.size}
                      problem={shown[`lines.${String(i)}.${f.key}`]}
                      onChange={(value) => setLine(i, { [f.key]: value })}
                    />
                  </td>
                ))}
                <td>
                  <button
                    type="button"
                    className="btn ghost small"
                    aria-label={t('purch.imp.removeLine', { n: String(i + 1) })}
                    onClick={() => set({ lines: draft.lines.filter((_, x) => x !== i) })}
                  >
                    ✕
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <FieldError problem={shown.lines} />
      <div className="actions">
        <button type="button" className="btn" onClick={() => set({ lines: [...draft.lines, emptyCustomsLine()] })}>
          {t('purch.imp.addLine')}
        </button>
        <span className="spacer" />
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('purch.imp.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={submit}>
          {t('purch.imp.save')}
        </button>
      </div>
    </section>
  );
}

/** a6-04: editarea datelor de comerț exterior ale facturii în ciornă (livrarea, transportul, natura tranzacției, NC8, originea și masa pe linii). */
export function InvoiceTradeForm({ invoiceId, trade, onClose }: { readonly invoiceId: number; readonly trade: InvoiceTrade; readonly onClose: () => void }) {
  const stopped = useErrorStop();
  const form = useMergedDraft<TradeDraft>(tradeDraft(trade), null, 'card:trade');
  const { draft, set } = form;
  const [touched, setTouched] = useState(false);
  const nomenclatures = useTradeNomenclatures();
  const { error, setError, busy, run } = useImportSave();
  useConflictError(form.isChanged, setError);
  const problems = useMemo(() => tradeProblems(draft), [draft]);
  const shown = touched ? problems : {};
  const setLine = (index: number, patch: Partial<TradeDraft['lines'][number]>) =>
    set({ lines: draft.lines.map((l, i) => (i === index ? { ...l, ...patch } : l)) });
  const n = nomenclatures.data;
  const submit = () => {
    setTouched(true);
    if (stopped(Object.keys(problems).length > 0)) return;
    if (form.isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () => withShownRows(importApi.saveTrade(invoiceId, tradePayload(draft)), draft.lines, (l) => l.lineNumber),
      'purch.imp.tradeSaved',
      () => {
        form.saved(draft);
        onClose();
      },
    );
  };
  return (
    <div aria-label={t('purch.imp.tradeEdit')}>
      {error !== undefined && <ErrorBanner message={error} />}
      {nomenclatures.isLoadingError && <LoadError message={problemText(nomenclatures.error)} onRetry={() => void nomenclatures.refetch()} />}
      <div className="form-grid">
        <label className="field">
          <span>Incoterm</span>
          <select value={draft.incoterm} onChange={(e) => set({ incoterm: e.target.value })}>
            <option value="">—</option>
            {(n?.deliveryTerms ?? [])
              .filter((d) => d.isActive || d.code === draft.incoterm)
              .map((d) => (
                <option key={d.code} value={d.code}>
                  {d.code} · {d.nameRo}
                </option>
              ))}
          </select>
        </label>
        <LabeledInput label={t('purch.imp.incotermPlace')} value={draft.incotermPlace} maxLength={100} onChange={(incotermPlace) => set({ incotermPlace })} />
        <label className="field">
          <span>{t('purch.imp.transport')}</span>
          <select value={draft.transportModeCode} onChange={(e) => set({ transportModeCode: e.target.value })}>
            <option value="">—</option>
            {(n?.transportModes ?? [])
              .filter((m) => m.isActive || m.code === draft.transportModeCode)
              .map((m) => (
                <option key={m.code} value={m.code}>
                  {m.code} · {m.nameRo}
                </option>
              ))}
          </select>
        </label>
        <label className="field">
          <span>{t('purch.imp.nature')}</span>
          <select value={draft.transactionNatureCode} onChange={(e) => set({ transactionNatureCode: e.target.value })}>
            <option value="">—</option>
            {(n?.transactionNatures ?? [])
              .filter((m) => m.isActive || m.code === draft.transactionNatureCode)
              .map((m) => (
                <option key={m.code} value={m.code}>
                  {m.code} · {m.nameRo}
                </option>
              ))}
          </select>
        </label>
        <LabeledInput
          label={t('purch.shipment.container')}
          value={draft.containerOrVehicleNo}
          maxLength={40}
          onChange={(containerOrVehicleNo) => set({ containerOrVehicleNo })}
        />
        <LabeledInput
          label={t('purch.imp.dispatch')}
          value={draft.dispatchCountryCode}
          upper
          maxLength={2}
          onChange={(dispatchCountryCode) => set({ dispatchCountryCode })}
          problem={shown.dispatchCountryCode}
        />
        <LabeledInput label={t('purch.imp.supplyDate')} type="date" value={draft.supplyDate} onChange={(supplyDate) => set({ supplyDate })} />
      </div>
      <table className="simple compact">
        <thead>
          <tr>
            <th>#</th>
            <th>{t('purch.customs.cn')}</th>
            <th>{t('purch.customs.origin')}</th>
            <th className="num">{t('purch.customs.mass')}</th>
            <th className="num">{t('purch.imp.supplementary')}</th>
          </tr>
        </thead>
        <tbody>
          {draft.lines.map((l, i) => (
            <tr key={l.lineId}>
              <td>{l.lineNumber}</td>
              <td>
                <Cell
                  value={l.cnCode}
                  size={10}
                  label={`${t('purch.customs.cn')} ${String(l.lineNumber)}`}
                  problem={shown[`lines.${String(i)}.cnCode`]}
                  onChange={(cnCode) => setLine(i, { cnCode })}
                />
              </td>
              <td>
                <Cell
                  value={l.originCountryCode}
                  size={3}
                  upper
                  label={`${t('purch.customs.origin')} ${String(l.lineNumber)}`}
                  problem={shown[`lines.${String(i)}.originCountryCode`]}
                  onChange={(originCountryCode) => setLine(i, { originCountryCode })}
                />
              </td>
              <td>
                <Cell
                  value={l.netMassKg}
                  num
                  size={8}
                  label={`${t('purch.customs.mass')} ${String(l.lineNumber)}`}
                  problem={shown[`lines.${String(i)}.netMassKg`]}
                  onChange={(netMassKg) => setLine(i, { netMassKg })}
                />
              </td>
              <td>
                <Cell
                  value={l.supplementaryQty}
                  num
                  size={8}
                  label={`${t('purch.imp.supplementary')} ${String(l.lineNumber)}`}
                  problem={shown[`lines.${String(i)}.supplementaryQty`]}
                  onChange={(supplementaryQty) => setLine(i, { supplementaryQty })}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="actions">
        <span className="spacer" />
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('purch.imp.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={submit}>
          {t('purch.imp.save')}
        </button>
      </div>
    </div>
  );
}

const MEASURE_LABEL: Record<number, TextKey> = { 1: 'purch.imp.measure.1', 2: 'purch.imp.measure.2', 3: 'purch.imp.measure.3' };
const todayIso = () => new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Bucharest' });

// Rata și grupul de țări au fiecare formularul lui: deschiderea altui rând întreabă numai de formularul pe care îl înlocuiește (UI-18).
const RATE_FORM = 'card:rate';
const GROUP_FORM = 'card:group';
/** Rândul deschis în formular, pentru comparația cu cel ales; rata și grupul nu au versiune. */
const opened = (row: { readonly id: number } | 'new') => ({ id: row === 'new' ? null : row.id });

/** Formularul unei rate vamale (nouă sau existentă). */
function DutyRateForm({
  rate,
  groups,
  onClose,
}: {
  readonly rate: DutyRate | undefined;
  readonly groups: readonly CountryGroup[];
  readonly onClose: () => void;
}) {
  const stopped = useErrorStop();
  const form = useMergedDraft<DutyRateDraft>(dutyRateDraft(rate, todayIso()), null, RATE_FORM);
  const { draft, set } = form;
  const [touched, setTouched] = useState(false);
  const { error, setError, busy, run } = useImportSave();
  useConflictError(form.isChanged, setError);
  const problems = useMemo(() => dutyRateProblems(draft), [draft]);
  const shown = touched ? problems : {};
  const submit = () => {
    setTouched(true);
    if (stopped(Object.keys(problems).length > 0)) return;
    if (form.isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () => importApi.saveDutyRate(dutyRatePayload(draft)),
      'purch.imp.rateSaved',
      () => {
        form.saved(draft);
        onClose();
      },
    );
  };
  return (
    <div className="card" aria-label={t(rate === undefined ? 'purch.imp.rateNew' : 'purch.imp.rateEdit')}>
      <h3>{t(rate === undefined ? 'purch.imp.rateNew' : 'purch.imp.rateEdit')}</h3>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="form-grid">
        <LabeledInput label={t('purch.customs.cn')} value={draft.cnCode} maxLength={13} onChange={(cnCode) => set({ cnCode })} problem={shown.cnCode} />
        <label className="field">
          <span>{t('purch.imp.measure')}</span>
          <select value={draft.measureType} onChange={(e) => set({ measureType: Number(e.target.value) })}>
            {[1, 2, 3].map((m) => (
              <option key={m} value={m}>
                {t(MEASURE_LABEL[m] ?? 'purch.imp.measure.1')}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('purch.imp.scope')}</span>
          <select value={draft.scope} onChange={(e) => set({ scope: e.target.value as DutyRateDraft['scope'] })}>
            <option value="all">{t('purch.imp.scope.all')}</option>
            <option value="country">{t('purch.imp.scope.country')}</option>
            <option value="group">{t('purch.imp.scope.group')}</option>
          </select>
        </label>
        {draft.scope === 'country' && (
          <LabeledInput
            label={t('purch.customs.origin')}
            value={draft.countryCode}
            upper
            maxLength={2}
            onChange={(countryCode) => set({ countryCode })}
            problem={shown.countryCode}
          />
        )}
        {draft.scope === 'group' && (
          <label className="field">
            <span>{t('purch.imp.group')}</span>
            <select
              value={draft.countryGroupId ?? ''}
              aria-invalid={shown.countryGroupId !== undefined}
              onChange={(e) => set({ countryGroupId: e.target.value === '' ? null : Number(e.target.value) })}
            >
              <option value="">—</option>
              {groups.map((g) => (
                <option key={g.id} value={g.id}>
                  {g.code} · {g.name}
                </option>
              ))}
            </select>
            <FieldError problem={shown.countryGroupId} />
          </label>
        )}
        <LabeledInput label={t('purch.customs.preference')} value={draft.preferenceCode} maxLength={3} onChange={(preferenceCode) => set({ preferenceCode })} />
        <LabeledInput label={t('purch.imp.ratePct')} num value={draft.ratePct} onChange={(ratePct) => set({ ratePct })} problem={shown.ratePct} />
        <LabeledInput
          label={t('purch.imp.proofType')}
          value={draft.proofOfOriginType}
          maxLength={20}
          onChange={(proofOfOriginType) => set({ proofOfOriginType })}
        />
        <LabeledInput
          label={t('purch.imp.validFrom')}
          type="date"
          value={draft.validFrom}
          onChange={(validFrom) => set({ validFrom })}
          problem={shown.validFrom}
        />
        <LabeledInput label={t('purch.imp.validTo')} type="date" value={draft.validTo} onChange={(validTo) => set({ validTo })} problem={shown.validTo} />
      </div>
      <div className="actions">
        <span className="spacer" />
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('purch.imp.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={submit}>
          {t('purch.imp.save')}
        </button>
      </div>
    </div>
  );
}

function CountryGroupForm({ group, onClose }: { readonly group: CountryGroup | undefined; readonly onClose: () => void }) {
  const stopped = useErrorStop();
  const form = useMergedDraft<CountryGroupDraft>(
    group === undefined
      ? { id: null, code: '', name: '', isActive: true, countries: '' }
      : { id: group.id, code: group.code, name: group.name, isActive: group.isActive, countries: group.countries.join(', ') },
    null,
    GROUP_FORM,
  );
  const { draft, set } = form;
  const [touched, setTouched] = useState(false);
  const { error, setError, busy, run } = useImportSave();
  useConflictError(form.isChanged, setError);
  const problems = useMemo(() => countryGroupProblems(draft), [draft]);
  const shown = touched ? problems : {};
  const submit = () => {
    setTouched(true);
    if (stopped(Object.keys(problems).length > 0)) return;
    if (form.isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void run(
      () => importApi.saveCountryGroup(countryGroupPayload(draft)),
      'purch.imp.groupSaved',
      () => {
        form.saved(draft);
        onClose();
      },
    );
  };
  return (
    <div className="card" aria-label={t(group === undefined ? 'purch.imp.groupNew' : 'purch.imp.groupEdit')}>
      <h3>{t(group === undefined ? 'purch.imp.groupNew' : 'purch.imp.groupEdit')}</h3>
      {error !== undefined && <ErrorBanner message={error} />}
      <div className="form-grid">
        <LabeledInput label={t('purch.imp.groupCode')} value={draft.code} upper maxLength={20} onChange={(code) => set({ code })} problem={shown.code} />
        <LabeledInput label={t('purch.imp.groupName')} value={draft.name} maxLength={100} onChange={(name) => set({ name })} problem={shown.name} />
        <LabeledInput label={t('purch.imp.countries')} value={draft.countries} upper onChange={(countries) => set({ countries })} problem={shown.countries} />
        <label className="check">
          <input type="checkbox" checked={draft.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> {t('purch.imp.active')}
        </label>
      </div>
      <div className="actions">
        <span className="spacer" />
        <button type="button" className="btn" disabled={busy} onClick={onClose}>
          {t('purch.imp.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy} onClick={submit}>
          {t('purch.imp.save')}
        </button>
      </div>
    </div>
  );
}

/** Ratele vamale (fără machetă proprie; pe cod, țară sau grup, cu valabilitate) și grupurile de țări ale acordurilor. */
export function CustomsTariffPage() {
  const [cnFilter, setCnFilter] = useState('');
  const [query, setQuery] = useState('');
  const rates = useDutyRates(query);
  const groups = useCountryGroups();
  const canEdit = (useCurrentUser().data?.permissions ?? []).includes('Purch.CustomsTariff.Manage');
  const [editingRate, setEditingRate] = useState<DutyRate | 'new' | undefined>();
  const [editingGroup, setEditingGroup] = useState<CountryGroup | 'new' | undefined>();
  const groupList = groups.data ?? [];
  // Ajustare la randare (UI-19): formularul deschis urmează rândul recitit, ca salvarea să nu pornească de la valorile de la deschidere. Rata
  // care nu mai e în lista filtrată rămâne cea citită ultima dată.
  const readRate = editingRate === undefined || editingRate === 'new' ? undefined : rates.data?.find((r) => r.id === editingRate.id);
  if (readRate !== undefined && readRate !== editingRate) setEditingRate(readRate);
  const readGroup = editingGroup === undefined || editingGroup === 'new' ? undefined : groupList.find((g) => g.id === editingGroup.id);
  if (readGroup !== undefined && readGroup !== editingGroup) setEditingGroup(readGroup);
  const openRate = (next: DutyRate | 'new') =>
    openRecord(editingRate === undefined ? undefined : opened(editingRate), opened(next), () => setEditingRate(next), RATE_FORM);
  const openGroup = (next: CountryGroup | 'new') =>
    openRecord(editingGroup === undefined ? undefined : opened(editingGroup), opened(next), () => setEditingGroup(next), GROUP_FORM);
  const groupName = (id: number | null | undefined) => groupList.find((g) => g.id === id)?.code ?? '';
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › {t('menu.customsTariff')}
      </div>
      <div className="head">
        <h1>{t('menu.customsTariff')}</h1>
      </div>
      <section className="card">
        <div className="actions">
          <h2>{t('purch.imp.rates')}</h2>
          <span className="spacer" />
          <form
            className="actions"
            onSubmit={(e) => {
              e.preventDefault();
              setQuery(cnFilter.replaceAll(' ', ''));
            }}
          >
            <input aria-label={t('purch.imp.cnFilter')} placeholder={t('purch.imp.cnFilter')} value={cnFilter} onChange={(e) => setCnFilter(e.target.value)} />
            <button type="submit" className="btn">
              {t('purch.imp.search')}
            </button>
          </form>
          {canEdit && (
            <button type="button" className="btn primary" onClick={() => openRate('new')}>
              {t('purch.imp.rateNew')}
            </button>
          )}
        </div>
        {editingRate !== undefined && (
          <DutyRateForm
            key={editingRate === 'new' ? 'new' : editingRate.id}
            rate={editingRate === 'new' ? undefined : editingRate}
            groups={groupList}
            onClose={() => setEditingRate(undefined)}
          />
        )}
        {rates.isError && <LoadError message={problemText(rates.error)} onRetry={() => void rates.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.customs.cn')}</th>
              <th>{t('purch.imp.measure')}</th>
              <th>{t('purch.imp.scope')}</th>
              <th>{t('purch.customs.preference')}</th>
              <th className="num">{t('purch.imp.ratePct')}</th>
              <th>{t('purch.imp.proofType')}</th>
              <th>{t('purch.imp.validFrom')}</th>
              <th>{t('purch.imp.validTo')}</th>
              <th>{t('purch.imp.source')}</th>
              {canEdit && <th />}
            </tr>
          </thead>
          <tbody>
            {(rates.data ?? []).map((r) => (
              <tr key={r.id}>
                <td className="mono">{r.cnCode}</td>
                <td>{t(MEASURE_LABEL[r.measureType] ?? 'purch.imp.measure.1')}</td>
                <td>
                  {r.countryCode ?? (r.countryGroupId === null || r.countryGroupId === undefined ? t('purch.imp.scope.all') : groupName(r.countryGroupId))}
                </td>
                <td>{r.preferenceCode}</td>
                <td className="num">{r.ratePct.replace('.', ',')}%</td>
                <td>{r.proofOfOriginType ?? '—'}</td>
                <td>{isoToRo(r.validFrom)}</td>
                <td>{r.validTo === null || r.validTo === undefined ? '—' : isoToRo(r.validTo)}</td>
                <td>{t(r.source === 1 ? 'purch.imp.source.1' : 'purch.imp.source.2')}</td>
                {canEdit && (
                  <td>
                    <button type="button" className="btn ghost small" onClick={() => openRate(r)}>
                      {t('purch.imp.edit')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
            {rates.data?.length === 0 && (
              <tr>
                <td colSpan={canEdit ? 10 : 9} className="muted">
                  {t('purch.imp.ratesEmpty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
      <section className="card">
        <div className="actions">
          <h2>{t('purch.imp.groups')}</h2>
          <span className="spacer" />
          {canEdit && (
            <button type="button" className="btn" onClick={() => openGroup('new')}>
              {t('purch.imp.groupNew')}
            </button>
          )}
        </div>
        {editingGroup !== undefined && (
          <CountryGroupForm
            key={editingGroup === 'new' ? 'new' : editingGroup.id}
            group={editingGroup === 'new' ? undefined : editingGroup}
            onClose={() => setEditingGroup(undefined)}
          />
        )}
        {groups.isError && <LoadError message={problemText(groups.error)} onRetry={() => void groups.refetch()} />}
        <table className="simple">
          <thead>
            <tr>
              <th>{t('purch.imp.groupCode')}</th>
              <th>{t('purch.imp.groupName')}</th>
              <th>{t('purch.imp.countries')}</th>
              <th>{t('purch.imp.active')}</th>
              {canEdit && <th />}
            </tr>
          </thead>
          <tbody>
            {groupList.map((g) => (
              <tr key={g.id} className={g.isActive ? undefined : 'muted'}>
                <td className="mono">{g.code}</td>
                <td>{g.name}</td>
                <td>{g.countries.join(', ')}</td>
                <td>{g.isActive ? '✓' : '—'}</td>
                {canEdit && (
                  <td>
                    <button type="button" className="btn ghost small" onClick={() => openGroup(g)}>
                      {t('purch.imp.edit')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
            {groups.data?.length === 0 && (
              <tr>
                <td colSpan={canEdit ? 5 : 4} className="muted">
                  {t('purch.imp.groupsEmpty')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </section>
    </div>
  );
}

const DOCUMENT_LINK: Record<string, (id: number) => string> = {
  'Purchasing.PurchaseOrder': (id) => `/achizitii/comenzi/${String(id)}`,
  'Purchasing.GoodsReceipt': (id) => `/achizitii/receptii/${String(id)}`,
  'Purchasing.SupplierInvoice': (id) => `/achizitii/facturi/${String(id)}`,
  'Purchasing.ImportCustomsDeclaration': (id) => `/achizitii/dvi/${String(id)}`,
};

/** Formularul dosarului, nou (`shipment` lipsă) sau existent; serverul întoarce la salvare numai id-ul, deci versiunea nouă vine din recitire. */
function ShipmentForm({ shipment }: { readonly shipment: ImportShipment | undefined }) {
  const stopped = useErrorStop();
  const navigate = useNavigate();
  const { rowVersion, ...read } = shipmentDraft(shipment);
  const form = useMergedDraft<Omit<ShipmentDraft, 'rowVersion'>>(read, rowVersion);
  const { set, version, draft: fields } = form;
  const draft = useMemo<ShipmentDraft>(() => ({ ...fields, rowVersion: version }), [fields, version]);
  const [touched, setTouched] = useState(false);
  const nomenclatures = useTradeNomenclatures();
  const { error, busy, run } = useImportSave();
  const problems = useMemo(() => shipmentProblems(draft), [draft]);
  const shown = touched ? problems : {};
  const setCost = (index: number, patch: Partial<ShipmentDraft['expectedCosts'][number]>) =>
    set({ expectedCosts: draft.expectedCosts.map((c, i) => (i === index ? { ...c, ...patch } : c)) });
  const n = nomenclatures.data;
  const submit = async () => {
    setTouched(true);
    if (stopped(Object.keys(problems).length > 0)) return;
    let id = 0;
    const done = await run(
      () => importApi.saveShipment(shipmentPayload(draft)),
      'purch.imp.shipmentSaved',
      (saved) => {
        id = saved;
        form.saved(fields);
      },
    );
    if (done === true && draft.id === null) void navigate(`/achizitii/importuri/${String(id)}`, { replace: true });
  };
  return (
    <>
      {error !== undefined && <ErrorBanner message={error} />}
      {nomenclatures.isLoadingError && <LoadError message={problemText(nomenclatures.error)} onRetry={() => void nomenclatures.refetch()} />}
      <section className="card">
        <div className="form-grid">
          <LabeledInput label={t('purch.shipment.number')} value={draft.number} maxLength={30} onChange={(number) => set({ number })} />
          <label className="field">
            <span>{t('purch.customs.partner')}</span>
            <PartnerPicker value={draft.partner} placeholder={t('purch.imp.partnerPick')} onChange={(partner) => set({ partner })} />
            <FieldError problem={shown.partner} />
          </label>
          <label className="field">
            <span>{t('purch.shipment.status')}</span>
            <select value={draft.status} onChange={(e) => set({ status: Number(e.target.value) })}>
              {[1, 2, 3, 4, 5, 6].map((s) => (
                <option key={s} value={s}>
                  {t(SHIPMENT_STATUS_LABEL[s] ?? 'purch.shipment.status.1')}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>Incoterm</span>
            <select value={draft.incoterm} onChange={(e) => set({ incoterm: e.target.value })}>
              <option value="">—</option>
              {(n?.deliveryTerms ?? [])
                .filter((d) => d.isActive || d.code === draft.incoterm)
                .map((d) => (
                  <option key={d.code} value={d.code}>
                    {d.code} · {d.nameRo}
                  </option>
                ))}
            </select>
          </label>
          <LabeledInput label={t('purch.imp.incotermPlace')} value={draft.incotermPlace} maxLength={100} onChange={(incotermPlace) => set({ incotermPlace })} />
          <label className="field">
            <span>{t('purch.imp.transport')}</span>
            <select value={draft.transportModeCode} onChange={(e) => set({ transportModeCode: e.target.value })}>
              <option value="">—</option>
              {(n?.transportModes ?? [])
                .filter((m) => m.isActive || m.code === draft.transportModeCode)
                .map((m) => (
                  <option key={m.code} value={m.code}>
                    {m.code} · {m.nameRo}
                  </option>
                ))}
            </select>
          </label>
          <LabeledInput
            label={t('purch.shipment.container')}
            value={draft.containerOrVehicleNo}
            maxLength={40}
            onChange={(containerOrVehicleNo) => set({ containerOrVehicleNo })}
          />
          <LabeledInput label="UIT" value={draft.uit} maxLength={20} onChange={(uit) => set({ uit })} />
          <LabeledInput label="ETD" type="date" value={draft.etd} onChange={(etd) => set({ etd })} />
          <LabeledInput label="ETA" type="date" value={draft.eta} onChange={(eta) => set({ eta })} problem={shown.eta} />
          <LabeledInput label={t('purch.imp.arrivedAt')} type="date" value={draft.arrivedAt} onChange={(arrivedAt) => set({ arrivedAt })} />
          <LabeledInput label={t('purch.imp.notes')} value={draft.notes} maxLength={500} onChange={(notes) => set({ notes })} />
        </div>
      </section>
      <section className="card">
        <h2>{t('purch.shipment.expected')}</h2>
        <table className="simple compact">
          <thead>
            <tr>
              <th>{t('purch.imp.component')}</th>
              <th>{t('purch.imp.description')}</th>
              <th className="num">{t('purch.imp.estimated')}</th>
              <th>{t('purch.imp.invoice')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {draft.expectedCosts.map((c, i) => (
              <tr key={c.key}>
                <td>
                  <select
                    className="cell-input"
                    aria-label={`${t('purch.imp.component')} ${String(i + 1)}`}
                    value={c.component}
                    onChange={(e) => setCost(i, { component: Number(e.target.value) })}
                  >
                    {Object.keys(COMPONENT_LABEL)
                      .map(Number)
                      .filter((k) => k !== 1)
                      .map((k) => (
                        <option key={k} value={k}>
                          {t(COMPONENT_LABEL[k] ?? 'purch.cost.component.2')}
                        </option>
                      ))}
                  </select>
                </td>
                <td>
                  <Cell
                    value={c.description}
                    size={30}
                    label={`${t('purch.imp.description')} ${String(i + 1)}`}
                    problem={shown[`expectedCosts.${String(i)}.description`]}
                    onChange={(description) => setCost(i, { description })}
                  />
                </td>
                <td>
                  <Cell
                    value={c.estimatedRon}
                    num
                    size={10}
                    label={`${t('purch.imp.estimated')} ${String(i + 1)}`}
                    problem={shown[`expectedCosts.${String(i)}.estimatedRon`]}
                    onChange={(estimatedRon) => setCost(i, { estimatedRon })}
                  />
                </td>
                <td>{c.invoiceId === null ? t('purch.imp.notInvoiced') : <Link to={`/achizitii/facturi/${String(c.invoiceId)}`}>#{c.invoiceId}</Link>}</td>
                <td>
                  {c.invoiceId === null && (
                    <button
                      type="button"
                      className="btn ghost small"
                      aria-label={t('purch.imp.removeCost', { n: String(i + 1) })}
                      onClick={() => set({ expectedCosts: draft.expectedCosts.filter((_, x) => x !== i) })}
                    >
                      ✕
                    </button>
                  )}
                </td>
              </tr>
            ))}
            {draft.expectedCosts.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  {t('purch.imp.noCosts')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
        <div className="actions">
          <button type="button" className="btn" onClick={() => set({ expectedCosts: [...draft.expectedCosts, emptyExpectedCost()] })}>
            {t('purch.imp.addCost')}
          </button>
        </div>
      </section>
      {draft.documents.length > 0 && (
        <section className="card">
          <h2>{t('purch.shipment.documents')}</h2>
          <ul className="plain-list">
            {draft.documents.map((d) => {
              const link = DOCUMENT_LINK[d.documentType];
              const label = d.number ?? `#${String(d.documentId)}`;
              return <li key={`${d.documentType}:${String(d.documentId)}`}>{link === undefined ? label : <Link to={link(d.documentId)}>{label}</Link>}</li>;
            })}
          </ul>
        </section>
      )}
      <div className="actions">
        <span className="spacer" />
        <Link className="btn" to="/achizitii/importuri">
          {t('purch.imp.back')}
        </Link>
        <button type="button" className="btn primary" disabled={busy} onClick={() => void submit()}>
          {t('purch.imp.save')}
        </button>
      </div>
    </>
  );
}

/** Fișa dosarului de import, nou sau existent (deschisă din a6-05): etapa, livrarea, containerul, datele și costurile așteptate; documentele vin din legături. */
export function ImportShipmentPage() {
  const { id } = useParams();
  const shipmentId = id === 'nou' ? undefined : Number(id);
  const valid = shipmentId === undefined || (Number.isInteger(shipmentId) && shipmentId > 0);
  const detail = useImportShipment(valid ? shipmentId : undefined);
  const title = shipmentId === undefined ? t('purch.imp.shipmentNew') : t('purch.imp.shipmentHeading', { number: detail.data?.number ?? '' });
  let body;
  if (shipmentId === undefined) body = <ShipmentForm key="new" shipment={undefined} />;
  else if (detail.data !== undefined) body = <ShipmentForm key={detail.data.id} shipment={detail.data} />;
  else
    body = detail.isError ? (
      <LoadError message={problemText(detail.error)} onRetry={() => void detail.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  return (
    <div className="page wide purchasing-page">
      <div className="crumb">
        {t('module.Purchasing')} › <Link to="/achizitii/importuri">{t('menu.importShipments')}</Link> › {title}
      </div>
      <div className="head">
        <h1>{title}</h1>
      </div>
      {body}
    </div>
  );
}

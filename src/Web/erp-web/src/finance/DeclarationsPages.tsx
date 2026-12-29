import { useState } from 'react';
import { Link, useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { t, type TextKey } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { formatAmount } from './cashApi';
import { downloadFile, fileToBase64 } from '../api/download';
import { useTreasuryAccounts } from './treasuryApi';
import { calendarSummary, d300Sections, deductedVatOf, monthRange, pairRows, previousMonth } from './taxModel';
import { todayIso } from '../format/date';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { useExclusive } from '../components/useExclusive';
import { useConflictError } from '../components/useConflictError';
import { useMergedDraft } from '../components/useMergedDraft';
import { useGuardedSelection } from '../components/useGuardedSelection';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { decimalForApi, optionalDecimalForApi } from '../format/typedNumber';
import { decimalText } from '../format/money';

type TaxReturn = components['schemas']['TaxReturnDto'];
type TaxLine = components['schemas']['TaxReturnLineDto'];
type TaxReturnValidation = components['schemas']['TaxReturnValidationDto'];

const today = () => todayIso();
const statusKey = (status: number | null | undefined) => `tax.status.${String(status ?? 0)}` as TextKey;
const statusClass = (status: number | null | undefined) => (status === 4 ? 'pill ok' : status === 3 ? 'pill info' : status === 2 ? 'pill info' : 'pill warn');

const isGenerating = (r: TaxReturn | undefined) => r?.generation?.status === 1 || r?.generation?.status === 2;

function useCan() {
  const user = useOutletContext<CurrentUser>();
  return (permission: string) => user.permissions.includes(permission);
}

/** Actiunile comune: mesajul de succes, eroarea si reimprospatarea datelor Finantelor. */
function useAct() {
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const perform = async (action: () => Promise<unknown>, message: TextKey) => {
    setError(undefined);
    try {
      await action();
      notify(t(message));
      await queryClient.invalidateQueries({ queryKey: ['finance'] });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  };
  const act = exclusive(perform);
  const read = reading(perform);
  return { act, read, error, setError };
}

function MonthInput({ value, onChange }: { readonly value: string; readonly onChange: (v: string) => void }) {
  return (
    <input
      type="month"
      className="cell-input"
      aria-label={t('tax.month')}
      value={value}
      onChange={(e) => {
        if (e.target.value !== '') onChange(e.target.value);
      }}
    />
  );
}

/** Randurile editabile de langa panoul declaratiei (decontul de TVA), cu modificarile lor nesalvate. */
interface DraftRows {
  /** Intreaba inaintea unei actiuni care porneste de la randurile salvate; true = se continua. */
  readonly confirm: () => Promise<boolean>;
  /** Numarul de inregistrare a fost scris (true) sau salvat (false). */
  readonly onNumber: (typed: boolean) => void;
}

/**
 * Panoul unei declaratii (machetele c4-01, c4-02): starea, fisierele (descarcare), verificarea, generarea (doar pe lunile inchise si cu
 * datele neschimbate) si inregistrarea depunerii cu numarul din recipisa.
 */
function ReturnPanel({ id, rows }: { readonly id: number; readonly rows?: DraftRows }) {
  const can = useCan();
  const { act, error } = useAct();
  const [registration, setRegistration] = useState('');
  const [receipt, setReceipt] = useState<File | undefined>();
  const [validation, setValidation] = useState<TaxReturnValidation>();
  const data = useQuery({
    queryKey: ['finance', 'tax-return', id],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-returns/{id}', { params: { path: { id } } })),
    // Generarea D406 in fundal (C4.5b): progresul se reimprospateaza cat timp cererea e in coada sau in lucru.
    refetchInterval: (query) => (isGenerating(query.state.data) ? 5000 : false),
  });
  const r = data.data;
  const canSubmit = r?.status === 3 && can('Fin.Tax.Submit');
  // Langa randuri editabile raza e `page`: actiunile panoului intreaba numai de randuri, nu de propriul numar.
  const guard = useUnsavedChanges(canSubmit && registration.trim() !== '', rows === undefined ? 'form' : 'page');
  const actOnSaved: typeof act = async (action, message) => {
    if (rows === undefined || (await rows.confirm())) await act(action, message);
  };
  if (r === undefined) {
    return (
      <section className="card">
        {data.isError ? (
          <LoadError message={data.error.message} onRetry={() => void data.refetch()} />
        ) : (
          <p role="status" className="muted">
            {t('app.loading')}
          </p>
        )}
      </section>
    );
  }
  const body = { id: r.id, rowVersion: r.rowVersion };
  return (
    <section className="card" aria-label={r.formCode}>
      {data.isError && <LoadError message={data.error.message} onRetry={() => void data.refetch()} />}
      <h2>
        {r.formCode} {isoToRo(r.periodFrom)}–{isoToRo(r.periodTo)} <span className={statusClass(r.status)}>{t(statusKey(r.status))}</span>
      </h2>
      <p className="muted small">
        {r.formName}
        {r.dueDate != null ? ` · ${t('tax.due', { date: isoToRo(r.dueDate) })}` : ''}
        {r.formVersion != null ? ` · ${t('tax.formVersion', { version: r.formVersion })}` : ''}
      </p>
      {r.kind === 2 && <p className="pill info">{t('tax.corrective', { number: r.correctsRegistrationNumber ?? '—' })}</p>}
      {r.needsReview && <p className="pill warn">{t('tax.needsReview')}</p>}
      <p>
        {t('tax.amountDue', { amount: formatAmount(r.amountDue) })}
        {r.amountRefundable !== '0.00' ? ` · ${t('tax.amountRefundable', { amount: formatAmount(r.amountRefundable) })}` : ''}
      </p>
      {r.formCode === 'D300' &&
        r.amountRefundable !== '0.00' &&
        (r.status < 4 && can('Fin.Tax.Prepare') ? (
          <label className="check">
            <input
              type="checkbox"
              checked={r.refundRequested}
              onChange={(e) => {
                const requestRefund = e.target.checked;
                void act(
                  async () =>
                    unwrap(await api.POST('/api/finance/tax-returns/{id}/refund-option', { params: { path: { id: r.id } }, body: { ...body, requestRefund } })),
                  'tax.refundOptionSaved',
                );
              }}
            />{' '}
            {t('tax.requestRefund')}
          </label>
        ) : (
          <p className="small">{r.refundRequested ? t('tax.refundRequested') : t('tax.refundCarried')}</p>
        ))}
      <h3>{t('tax.files')}</h3>
      {r.files.length === 0 ? (
        <p className="muted small">{t('tax.noFiles')}</p>
      ) : (
        <ul className="plain-list">
          {r.files.map((f) => (
            <li key={f.id}>
              {/* Descarcarea in flux (C4.5b): fisierele D406 mari nu trec prin JSON si nici prin memoria paginii. */}
              <a className="link" href={`/api/finance/tax-return-files/${String(f.id)}/content`} download={f.fileName}>
                {f.fileName}
              </a>
              <span className="muted small"> · {t(`tax.fileKind.${String(f.kind)}` as TextKey)}</span>
            </li>
          ))}
        </ul>
      )}
      {r.generation != null && r.generation.status !== 3 && (
        <p className="small" role="status">
          {isGenerating(r) ? (
            <>
              <progress max={100} value={r.generation.progress} aria-label={t('tax.generationProgress')} />{' '}
              {t('tax.generating', { progress: String(r.generation.progress), stage: r.generation.stage ?? '' })}
            </>
          ) : (
            <span className="pill bad">{t('tax.generationFailed', { error: r.generation.error ?? '' })}</span>
          )}
        </p>
      )}
      {r.registrationNumber != null && <p className="small">{t('tax.registration', { number: r.registrationNumber })}</p>}
      {(r.obligations ?? []).length > 0 && (
        <>
          <h3>{t('tax.obligations')}</h3>
          <ul className="plain-list">
            {(r.obligations ?? []).map((o) => (
              <li key={o.id} className="small">
                {t('tax.obligation', { amount: formatAmount(o.amount), date: isoToRo(o.dueDate) })}
                {' · '}
                {o.paidAt != null ? (
                  <span className="pill ok">{t('tax.obligationPaid', { date: isoToRo(o.paidAt) })}</span>
                ) : (
                  t('tax.obligationPaidAmount', { amount: formatAmount(o.paidAmount) })
                )}
                {o.paymentOrderId != null && <span className="muted"> · {t('tax.obligationOrder')}</span>}
              </li>
            ))}
          </ul>
        </>
      )}
      {(r.invoiceSeries ?? []).length > 0 && (
        <>
          <h3>{t('tax.invoiceSeries')}</h3>
          <table className="partner-list cash-list">
            <thead>
              <tr>
                <th>{t('tax.series')}</th>
                <th className="num">{t('tax.seriesRange')}</th>
                <th className="num">{t('tax.seriesIssued')}</th>
                <th>{t('tax.seriesCancelled')}</th>
                <th>{t('tax.seriesMissing')}</th>
              </tr>
            </thead>
            <tbody>
              {(r.invoiceSeries ?? []).map((x) => (
                <tr key={x.series}>
                  <td>{x.series}</td>
                  <td className="num">
                    {x.firstNumber} – {x.lastNumber}
                  </td>
                  <td className="num">{x.issued}</td>
                  <td>{x.cancelled > 0 ? `${String(x.cancelled)}: ${x.cancelledNumbers ?? ''}` : '—'}</td>
                  <td>{x.missing > 0 ? <span className="pill warn">{`${String(x.missing)}: ${x.missingNumbers ?? ''}`}</span> : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      <div className="row-between">
        {r.status === 1 && can('Fin.Tax.Prepare') && (
          <button
            type="button"
            className="btn"
            onClick={() =>
              void actOnSaved(
                async () => unwrap(await api.POST('/api/finance/tax-returns/{id}/verify', { params: { path: { id: r.id } }, body })),
                'tax.verified',
              )
            }
          >
            {t('tax.verify')}
          </button>
        )}
        {(r.status === 2 || r.status === 3) && can('Fin.Tax.Generate') && !isGenerating(r) && (
          <button
            type="button"
            className="btn primary"
            onClick={() =>
              void actOnSaved(
                async () => unwrap(await api.POST('/api/finance/tax-returns/{id}/generate', { params: { path: { id: r.id } }, body })),
                r.formCode.startsWith('D406') ? 'tax.generationQueued' : 'tax.generated',
              )
            }
          >
            {t('tax.generate')}
          </button>
        )}
        {r.status === 3 && can('Fin.Tax.Generate') && !isGenerating(r) && r.files.some((f) => f.kind === 1 && f.fileName.toLowerCase().endsWith('.xml')) && (
          <button
            type="button"
            className="btn"
            title={t('tax.validateHint')}
            onClick={() =>
              void act(async () => {
                setValidation(unwrap(await api.POST('/api/finance/tax-returns/{id}/validate', { params: { path: { id: r.id } } })));
              }, 'tax.validationDone')
            }
          >
            {t('tax.validate')}
          </button>
        )}
      </div>
      {validation !== undefined && (
        <div className="small" aria-live="polite">
          {validation.isValid ? (
            <p>
              <span className="pill ok">{t('tax.validationOk')}</span>
            </p>
          ) : (
            <>
              <p>
                <span className="pill bad">{t('tax.validationErrors', { count: String(validation.errors.length) })}</span>
              </p>
              <ul>
                {validation.errors.map((e, i) => (
                  <li key={i}>{e}</li>
                ))}
              </ul>
            </>
          )}
          {validation.warnings.length > 0 && (
            <>
              <p>{t('tax.validationWarnings')}</p>
              <ul>
                {validation.warnings.map((w, i) => (
                  <li key={i}>{w}</li>
                ))}
              </ul>
            </>
          )}
        </div>
      )}
      {r.status === 4 && can('Fin.Tax.Submit') && (
        <div className="row-between">
          <span className="muted small">{t('tax.correctiveHint')}</span>
          <button
            type="button"
            className="btn"
            onClick={() =>
              void act(
                async () => unwrap(await api.POST('/api/finance/tax-returns/{id}/corrective', { params: { path: { id: r.id } } })),
                'tax.correctiveCreated',
              )
            }
          >
            {t('tax.createCorrective')}
          </button>
        </div>
      )}
      {canSubmit && (
        <div className="row-between">
          <label>
            {t('tax.registrationNumber')}
            <input
              className="cell-input"
              maxLength={50}
              value={registration}
              onChange={(e) => {
                setRegistration(e.target.value);
                rows?.onNumber(e.target.value.trim() !== '');
              }}
            />
          </label>
          <label>
            {t('tax.receipt')}
            <input type="file" accept="application/pdf,.pdf" onChange={(e) => setReceipt(e.target.files?.[0])} />
          </label>
          <button
            type="button"
            className="btn primary"
            disabled={registration.trim() === ''}
            onClick={() =>
              void actOnSaved(async () => {
                const receiptBase64 = receipt === undefined ? null : await fileToBase64(receipt);
                unwrap(
                  await api.POST('/api/finance/tax-returns/{id}/submit', {
                    params: { path: { id: r.id } },
                    body: { ...body, registrationNumber: registration.trim(), receiptFileName: receipt?.name ?? null, receiptBase64 },
                  }),
                );
                guard.markClean();
                setRegistration('');
                rows?.onNumber(false);
                setReceipt(undefined);
              }, 'tax.submitted')
            }
          >
            {t('tax.submit')}
          </button>
        </div>
      )}
      <ErrorBanner message={error} />
    </section>
  );
}

/** Declaratia unui formular pentru luna aleasa: cautata fara recalculare; „Calculeaza” o creeaza sau o recalculeaza. */
function useMonthReturn(formCode: string, month: string) {
  const { from, to } = monthRange(month);
  const found = useQuery({
    queryKey: ['finance', 'tax-return-find', formCode, from],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-returns', { params: { query: { formCode, periodFrom: from } } })),
  });
  const id = found.data ?? null;
  const detail = useQuery({
    queryKey: ['finance', 'tax-return', id ?? 0],
    enabled: id !== null,
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-returns/{id}', { params: { path: { id: id ?? 0 } } })),
  });
  const calculate = async () => unwrap(await api.POST('/api/finance/tax-returns', { body: { formCode, periodFrom: from, periodTo: to } }));
  const loadError = found.isError && <LoadError message={found.error.message} onRetry={() => void found.refetch()} />;
  return { id, ret: id === null ? undefined : detail.data, calculate, from, to, loadError };
}

/** Declaratii › Calendar declaratii (02.02, C4 3.7; macheta c4-01): termenele lunii cu starea declaratiei si panoul celei alese. */
export function TaxCalendarPage() {
  const can = useCan();
  const { act, read, error } = useAct();
  const [month, setMonth] = useState(today().slice(0, 7));
  const [group, setGroup] = useState(false);
  const { from, to } = monthRange(month);
  const items = useQuery({
    queryKey: ['finance', 'tax-calendar', from],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-calendar', { params: { query: { from, to } } })),
  });
  const groupItems = useQuery({
    queryKey: ['finance', 'tax-calendar-group', from],
    enabled: group,
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-calendar/group', { params: { query: { from, to } } })),
  });
  const list = items.data ?? [];
  const key = (i: (typeof list)[number]) => `${i.formCode}|${i.periodFrom}`;
  const selection = useGuardedSelection(list.map(key));
  const current = list.find((i) => key(i) === selection.current) ?? list[0];
  const showMonth = (next: string) =>
    unsavedChanges.whenDiscarded(() => {
      setMonth(next);
      selection.set(undefined);
    }, 'form');
  const s = calendarSummary(list);
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.declarations')} › {t('menu.taxCalendar')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.taxCalendar')}</h1>
          <div className="sub2">{t('tax.calendarSubtitle')}</div>
        </div>
        <div className="row-between">
          <button
            type="button"
            className="btn"
            onClick={() =>
              void read(async () => downloadFile('/api/finance/tax-calendar/export', { from, to, group }, 'calendar-declaratii.xlsx'), 'tax.exported')
            }
          >
            {t('tax.exportExcel')}
          </button>
          {can('Fin.Tax.Prepare') && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                void act(
                  async () => unwrap(await api.POST('/api/finance/tax-calendar', { body: { year: Number(month.slice(0, 4)) } })),
                  'tax.calendarGenerated',
                )
              }
            >
              {t('tax.generateCalendar', { year: month.slice(0, 4) })}
            </button>
          )}
        </div>
      </div>
      <div className="kpi-row">
        <div className="kpi">
          <div className="kpi-label">{t('tax.toFile')}</div>
          <div className="kpi-value">{s.toFile}</div>
        </div>
        <div className={s.review > 0 ? 'kpi warn' : 'kpi'}>
          <div className="kpi-label">{t('tax.review')}</div>
          <div className="kpi-value">{s.review}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('tax.ready')}</div>
          <div className="kpi-value">{s.ready}</div>
        </div>
        <div className="kpi">
          <div className="kpi-label">{t('tax.filed')}</div>
          <div className="kpi-value ok">{s.filed}</div>
        </div>
      </div>
      <ErrorBanner message={error} />
      {items.isError && <LoadError message={items.error.message} onRetry={() => void items.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('menu.taxCalendar')}>
          <div className="chips-row">
            <MonthInput value={month} onChange={showMonth} />
            <button type="button" className={group ? 'chip' : 'chip on'} aria-pressed={!group} onClick={() => setGroup(false)}>
              {t('tax.currentCompany')}
            </button>
            <button type="button" className={group ? 'chip on' : 'chip'} aria-pressed={group} onClick={() => setGroup(true)}>
              {t('tax.allCompanies')}
            </button>
          </div>
          {group ? (
            <GroupCalendar
              items={groupItems.data}
              error={groupItems.isError ? groupItems.error.message : undefined}
              onRetry={() => void groupItems.refetch()}
            />
          ) : list.length === 0 ? (
            <p className="muted">{t('tax.noDeadlines')}</p>
          ) : (
            <table className="partner-list cash-list">
              <thead>
                <tr>
                  <th>{t('tax.form')}</th>
                  <th>{t('tax.period')}</th>
                  <th>{t('tax.deadline')}</th>
                  <th>{t('tax.state')}</th>
                  <th className="num">{t('tax.amount')}</th>
                </tr>
              </thead>
              <tbody>
                {list.map((i) => (
                  <tr
                    key={key(i)}
                    className={current !== undefined && key(i) === key(current) ? 'picked' : undefined}
                    onClick={() => void selection.select(key(i))}
                  >
                    <td>
                      <span className="strong">{i.formCode}</span>
                      <div className="muted small">{i.formName}</div>
                    </td>
                    <td>
                      {isoToRo(i.periodFrom)}–{isoToRo(i.periodTo)}
                    </td>
                    <td>{isoToRo(i.dueDate)}</td>
                    <td>
                      <span className={statusClass(i.status)}>{t(statusKey(i.status))}</span>
                      {i.needsReview && <span className="pill warn">{t('tax.needsReviewShort')}</span>}
                    </td>
                    <td className="num">{i.amountDue != null ? formatAmount(i.amountDue) : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        {current?.returnId != null ? (
          <ReturnPanel key={current.returnId} id={current.returnId} />
        ) : (
          current !== undefined && (
            <section className="card">
              <h2>
                {current.formCode} {isoToRo(current.periodFrom)}–{isoToRo(current.periodTo)}
              </h2>
              <p className="muted">{t('tax.notCalculated')}</p>
              {can('Fin.Tax.Prepare') && (
                <button
                  type="button"
                  className="btn primary"
                  onClick={() =>
                    void act(
                      async () =>
                        unwrap(
                          await api.POST('/api/finance/tax-returns', {
                            body: { formCode: current.formCode, periodFrom: current.periodFrom, periodTo: current.periodTo },
                          }),
                        ),
                      'tax.calculated',
                    )
                  }
                >
                  {t('tax.calculate')}
                </button>
              )}
            </section>
          )
        )}
      </div>
    </div>
  );
}

/** Declaratii › Decont TVA (02.02, C4 3.4, 4.1; macheta c4-02): randurile din registru, comparatia cu P300 si explicatiile, panoul declaratiei. */
export function VatReturnPage() {
  const can = useCan();
  const hasIntegrations = useOutletContext<CurrentUser>().modules.includes('Integrations');
  const { act, error } = useAct();
  const [month, setMonth] = useState(previousMonth(today()));
  const { id, ret, calculate, loadError } = useMonthReturn('D300', month);
  // Creste cand utilizatorul renunta la valorile si explicatiile scrise: randurile se refac din datele salvate.
  const [round, setRound] = useState(0);
  const [numberTyped, setNumberTyped] = useState(false);
  const rows: DraftRows = {
    confirm: async () => {
      const hadChanges = unsavedChanges.anyInForm();
      const discard = await unsavedChanges.confirmDiscard('form');
      if (discard && hadChanges) setRound((x) => x + 1);
      return discard;
    },
    onNumber: setNumberTyped,
  };
  // Setarile de TVA (raza `page`) raman pe ecran la alta luna, deci singure nu intreaba; numarul scris in panou se pierde.
  const showMonth = (next: string) =>
    unsavedChanges.whenDiscarded(
      () => {
        setMonth(next);
        setNumberTyped(false);
      },
      numberTyped ? undefined : 'form',
    );
  const recalculate = async () => {
    if (await rows.confirm()) await act(calculate, 'tax.calculated');
  };
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.declarations')} › {t('menu.vatReturn')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.vatReturn')}</h1>
          <div className="sub2">{t('tax.vatSubtitle')}</div>
        </div>
        {can('Fin.Tax.Prepare') && (
          <button type="button" className="btn" onClick={() => void recalculate()}>
            {id === null ? t('tax.calculate') : t('tax.recalculate')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {loadError}
      <div className="split">
        <section className="card" aria-label={t('menu.vatReturn')}>
          <div className="chips-row">
            <MonthInput value={month} onChange={showMonth} />
          </div>
          <WaitingDocuments month={month} />
          {ret === undefined ? (
            <p className="muted">{t('tax.notCalculated')}</p>
          ) : (
            <D300Lines key={`${String(ret.id)}|${String(round)}`} ret={ret} canEdit={ret.status < 4 && can('Fin.Tax.Prepare')} />
          )}
          <p className="muted small">{t('tax.readOnlyRows')}</p>
        </section>
        <div>
          {id !== null && <ReturnPanel key={id} id={id} rows={rows} />}
          {ret !== undefined && ret.comparison.length > 0 && <Comparison key={`${String(ret.id)}|${String(round)}`} ret={ret} />}
          {ret !== undefined && ret.comparison.length > 0 && hasIntegrations && <SpvInvoices returnId={ret.id} />}
          <VatSettingsCard canEdit={can('Fin.Tax.Prepare')} />
        </div>
      </div>
    </div>
  );
}

/**
 * Setarile de TVA ale firmei (C4.3b): pro-rata provizorie aplicata achizitiilor marcate Pro-rata; contul platitor si IBAN-ul contului unic al
 * Trezoreriei pentru propunerea de OP a obligatiilor fiscale (C4.2b); persoana de contact din antetul SAF-T (D406 active, 02.15 M7.6); declarantul si
 * codul CAEN din D101 (validarea DUKIntegrator, 02.15 plan 5.4).
 */
function VatSettingsCard({ canEdit }: { readonly canEdit: boolean }) {
  const { act, error, setError } = useAct();
  const data = useQuery({ queryKey: ['finance', 'vat-settings'], queryFn: async () => unwrap(await api.GET('/api/finance/vat-settings')) });
  const accounts = useTreasuryAccounts('');
  // Campurile neatinse urmeaza setarile recitite: salvarea le trimite pe toate.
  const { draft, isChanged, set, saved } = useMergedDraft(
    {
      prorata: decimalText(data.data?.prorataPercent ?? ''),
      account: data.data?.taxPaymentAccountId == null ? '' : String(data.data.taxPaymentAccountId),
      iban: data.data?.budgetIban ?? '',
      contact: data.data?.saftContactPerson ?? '',
      lastName: data.data?.declarantLastName ?? '',
      firstName: data.data?.declarantFirstName ?? '',
      declarantFunction: data.data?.declarantFunction ?? '',
      caen: data.data?.caen ?? '',
    },
    null,
    'page',
    canEdit,
    data.dataUpdatedAt,
  );
  useConflictError(isChanged, setError);
  const loadErrors = [data, accounts].map((q, i) => q.isError && <LoadError key={i} message={q.error.message} onRetry={() => void q.refetch()} />);
  if (data.data === undefined) {
    return <>{loadErrors}</>;
  }
  const banks = (accounts.data?.accounts ?? []).filter((a) => a.kind === 1 && a.isActive);
  const save = () => {
    if (isChanged) {
      setError(t('app.changedByOther'));
      return;
    }
    void act(async () => {
      unwrap(
        await api.PUT('/api/finance/vat-settings', {
          body: {
            prorataPercent: optionalDecimalForApi(draft.prorata),
            taxPaymentAccountId: draft.account === '' ? null : Number(draft.account),
            budgetIban: draft.iban.trim() === '' ? null : draft.iban.trim(),
            saftContactPerson: draft.contact.trim(),
            declarantLastName: draft.lastName.trim(),
            declarantFirstName: draft.firstName.trim(),
            declarantFunction: draft.declarantFunction.trim(),
            caen: draft.caen.trim(),
          },
        }),
      );
      saved(draft);
    }, 'tax.vatSettingsSaved');
  };
  return (
    <section className="card" aria-label={t('tax.vatSettings')}>
      <h3>{t('tax.vatSettings')}</h3>
      {loadErrors}
      <div className="row-between">
        <label>
          {t('tax.prorata')}
          <input
            className="cell-input num"
            inputMode="decimal"
            maxLength={6}
            value={draft.prorata}
            disabled={!canEdit}
            onChange={(e) => set({ prorata: e.target.value })}
          />
        </label>
      </div>
      <p className="muted small">{t('tax.prorataHint')}</p>
      <div className="row-between">
        <label>
          {t('tax.paymentAccount')}
          <select className="cell-input" value={draft.account} disabled={!canEdit} onChange={(e) => set({ account: e.target.value })}>
            <option value="">{t('tax.noPaymentAccount')}</option>
            {banks.map((a) => (
              <option key={a.id} value={String(a.id)}>
                {a.code} · {a.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('tax.budgetIban')}
          <input className="cell-input" maxLength={34} value={draft.iban} disabled={!canEdit} onChange={(e) => set({ iban: e.target.value })} />
        </label>
      </div>
      <p className="muted small">{t('tax.paymentHint')}</p>
      <div className="row-between">
        <label>
          {t('tax.saftContact')}
          <input className="cell-input" maxLength={200} value={draft.contact} disabled={!canEdit} onChange={(e) => set({ contact: e.target.value })} />
        </label>
      </div>
      <p className="muted small">{t('tax.saftContactHint')}</p>
      <div className="row-between">
        <label>
          {t('tax.declarantLastName')}
          <input className="cell-input" maxLength={75} value={draft.lastName} disabled={!canEdit} onChange={(e) => set({ lastName: e.target.value })} />
        </label>
        <label>
          {t('tax.declarantFirstName')}
          <input className="cell-input" maxLength={75} value={draft.firstName} disabled={!canEdit} onChange={(e) => set({ firstName: e.target.value })} />
        </label>
      </div>
      <div className="row-between">
        <label>
          {t('tax.declarantFunction')}
          <input
            className="cell-input"
            maxLength={50}
            value={draft.declarantFunction}
            disabled={!canEdit}
            onChange={(e) => set({ declarantFunction: e.target.value })}
          />
        </label>
        <label>
          {t('tax.caen')}
          <input
            className="cell-input"
            inputMode="numeric"
            maxLength={4}
            value={draft.caen}
            disabled={!canEdit}
            onChange={(e) => set({ caen: e.target.value })}
          />
        </label>
      </div>
      <p className="muted small">{t('tax.declarantHint')}</p>
      {canEdit && (
        <button type="button" className="btn" onClick={save}>
          {t('common.save')}
        </button>
      )}
      <ErrorBanner message={error} />
    </section>
  );
}

/**
 * Un rand pur declarativ (C4 regula 5, C4.2b): valoarea si motivul, editabile pana la depunere; fara valoare, ramane propunerea calculata.
 */
function ManualRow({ ret, line, canEdit }: { readonly ret: TaxReturn; readonly line: TaxLine; readonly canEdit: boolean }) {
  const { act, error } = useAct();
  // Randul ramane pe ecran la reincarcarea declaratiei: neatins, ia valoarea noua, ca sa nu o readuca pe cea veche cu versiunea noua.
  const { draft, set, version, saved } = useMergedDraft({ value: decimalText(line.manualValue ?? ''), reason: line.manualReason ?? '' }, ret.rowVersion);
  const { value, reason } = draft;
  const effective = line.manualValue ?? line.calculatedValue;
  return (
    <tr>
      <td>
        {line.label}
        <div className="muted small">
          {line.manualValue != null
            ? t('tax.manualReasonShown', { reason: line.manualReason ?? '' })
            : t('tax.manualProposed', { amount: formatAmount(line.calculatedValue) })}
        </div>
        {line.originalValue != null && <div className="muted small">{t('tax.originalValue', { amount: formatAmount(line.originalValue) })}</div>}
        {canEdit && (
          <div className="row-between">
            <input
              className="cell-input num"
              inputMode="decimal"
              aria-label={t('tax.manualValue')}
              placeholder={t('tax.manualValue')}
              maxLength={20}
              value={value}
              onChange={(e) => set({ value: e.target.value })}
            />
            <input
              className="cell-input"
              aria-label={t('tax.manualReason')}
              placeholder={t('tax.manualReason')}
              maxLength={500}
              value={reason}
              onChange={(e) => set({ reason: e.target.value })}
            />
            <button
              type="button"
              className="btn"
              onClick={() =>
                void act(async () => {
                  const newVersion = unwrap(
                    await api.POST('/api/finance/tax-returns/{id}/manual-value', {
                      params: { path: { id: ret.id } },
                      body: {
                        id: ret.id,
                        rowVersion: version ?? ret.rowVersion,
                        rowCode: line.rowCode,
                        columnCode: line.columnCode,
                        value: optionalDecimalForApi(value),
                        reason: reason.trim() === '' ? null : reason.trim(),
                      },
                    }),
                  );
                  saved(draft, newVersion);
                }, 'tax.manualSaved')
              }
            >
              {t('common.save')}
            </button>
          </div>
        )}
        <ErrorBanner message={error} />
      </td>
      <td />
      <td className="num">{formatAmount(effective)}</td>
    </tr>
  );
}

function D300Lines({ ret, canEdit }: { readonly ret: TaxReturn; readonly canEdit: boolean }) {
  const s = d300Sections(ret.lines);
  const [open, setOpen] = useState<string | undefined>();
  const section = (title: TextKey, rows: ReturnType<typeof pairRows>) => (
    <>
      <tr>
        <th colSpan={3}>{t(title)}</th>
      </tr>
      {rows.map((r) => (
        <tr key={r.rowCode}>
          <td>
            {r.label}
            <div className="muted small">
              {r.rowCode}{' '}
              <button type="button" className="link" aria-expanded={open === r.rowCode} onClick={() => setOpen(open === r.rowCode ? undefined : r.rowCode)}>
                {open === r.rowCode ? t('tax.hideDocuments') : t('tax.showDocuments')}
              </button>
            </div>
            {open === r.rowCode && <RowDocuments returnId={ret.id} rowCode={r.rowCode} />}
          </td>
          <td className="num">{formatAmount(r.base)}</td>
          <td className="num">{formatAmount(r.vat)}</td>
        </tr>
      ))}
    </>
  );
  return (
    <table className="partner-list cash-list">
      <thead>
        <tr>
          <th>{t('tax.row')}</th>
          <th className="num">{t('tax.base')}</th>
          <th className="num">{t('tax.vat')}</th>
        </tr>
      </thead>
      <tbody>
        {section('tax.collected', pairRows(s.sales))}
        {section('tax.deductible', pairRows(s.purchases))}
        {s.adjustments.length > 0 && (
          <tr>
            <th colSpan={3}>{t('tax.adjustments')}</th>
          </tr>
        )}
        {s.adjustments.map((l) => (
          <tr key={l.rowCode}>
            <td>
              {l.label}
              {l.rowCode === 'PRORATA' && s.prorataPercent !== undefined && (
                <div className="muted small">{t('tax.prorataPercent', { percent: formatAmount(s.prorataPercent) })}</div>
              )}
            </td>
            <td />
            <td className="num">{formatAmount(l.manualValue ?? l.calculatedValue)}</td>
          </tr>
        ))}
        {s.manual.length > 0 && (
          <tr>
            <th colSpan={3}>{t('tax.manualRows')}</th>
          </tr>
        )}
        {s.manual.map((l) => (
          <ManualRow key={`${l.rowCode}|${l.columnCode}|${String(ret.id)}|${String(canEdit)}`} ret={ret} line={l} canEdit={canEdit} />
        ))}
        {s.totals.map((l) => (
          <tr key={l.columnCode} className="strong">
            <td>
              {l.label}
              {l.originalValue != null && <div className="muted small">{t('tax.originalValue', { amount: formatAmount(l.originalValue) })}</div>}
            </td>
            <td />
            <td className="num">{formatAmount(l.calculatedValue)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Comparatia cu P300 (decizia 5): diferentele peste prag cer explicatie inainte de verificare. */
function Comparison({ ret }: { readonly ret: TaxReturn }) {
  const can = useCan();
  const { act, error } = useAct();
  const [texts, setTexts] = useState<Record<string, string>>({});
  // Fiecare rand se salveaza singur: explicatia salvata a unuia nu incheie modificarile celorlalte.
  const [saved, setSaved] = useState<Record<string, string>>({});
  const canExplain = can('Fin.Tax.Prepare') && ret.status < 4;
  useUnsavedChanges(
    canExplain &&
      ret.comparison.some((c) => {
        const k = `${c.rowCode}|${c.columnCode}`;
        return c.isOverThreshold && texts[k] !== undefined && texts[k] !== (saved[k] ?? c.explanation ?? '');
      }),
  );
  const [open, setOpen] = useState<string | undefined>();
  return (
    <section className="card" aria-label={t('tax.p300')}>
      <h2>{t('tax.p300')}</h2>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th>{t('tax.row')}</th>
            <th className="num">{t('tax.declared')}</th>
            <th className="num">{t('tax.precompleted')}</th>
            <th className="num">{t('tax.difference')}</th>
          </tr>
        </thead>
        <tbody>
          {ret.comparison.map((c) => {
            const k = `${c.rowCode}|${c.columnCode}`;
            return (
              <tr key={k}>
                <td>
                  {c.rowCode} {c.columnCode}
                  {c.isOverThreshold && <span className="pill bad">{t('tax.overThreshold')}</span>}
                  {c.isOverThreshold && canExplain && (
                    <div className="row-between">
                      <input
                        className="cell-input wide-input"
                        aria-label={t('tax.explanation')}
                        maxLength={1000}
                        value={texts[k] ?? c.explanation ?? ''}
                        onChange={(e) => setTexts({ ...texts, [k]: e.target.value })}
                      />
                      <button
                        type="button"
                        className="btn"
                        disabled={(texts[k] ?? '').trim() === ''}
                        onClick={() =>
                          void act(async () => {
                            const text = texts[k] ?? '';
                            unwrap(
                              await api.POST('/api/finance/tax-returns/{id}/explain', {
                                params: { path: { id: ret.id } },
                                body: { id: ret.id, rowCode: c.rowCode, columnCode: c.columnCode, explanation: text.trim() },
                              }),
                            );
                            setSaved((all) => ({ ...all, [k]: text }));
                          }, 'tax.explained')
                        }
                      >
                        {t('tax.explain')}
                      </button>
                    </div>
                  )}
                  {c.explanation != null && <div className="muted small">{c.explanation}</div>}
                  {c.isOverThreshold && (
                    <button
                      type="button"
                      className="link"
                      aria-expanded={open === c.rowCode}
                      onClick={() => setOpen(open === c.rowCode ? undefined : c.rowCode)}
                    >
                      {open === c.rowCode ? t('tax.hideDocuments') : t('tax.explainingDocuments')}
                    </button>
                  )}
                  {open === c.rowCode && <RowDocuments returnId={ret.id} rowCode={c.rowCode} />}
                </td>
                <td className="num">{formatAmount(c.declared)}</td>
                <td className="num">{formatAmount(c.precompleted)}</td>
                <td className="num">{formatAmount(c.difference)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <ErrorBanner message={error} />
    </section>
  );
}

/**
 * Facturile din SPV care explica diferentele P300 (C4 3.4, decizia 5; 02.14 I5): primite in SPV si neinregistrate, emise fara raspuns valid. Se incarca
 * la cerere (serverul citeste arhivele SPV ale perioadei).
 */
export function SpvInvoices({ returnId }: { readonly returnId: number }) {
  const [shown, setShown] = useState(false);
  const spv = useQuery({
    queryKey: ['finance', 'tax-return', returnId, 'spv-invoices'],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-returns/{id}/spv-invoices', { params: { path: { id: returnId } } })),
    enabled: shown,
  });
  const data = spv.data;
  return (
    <section className="card" aria-label={t('tax.spv.title')}>
      <div className="row-between">
        <h2>{t('tax.spv.title')}</h2>
        <button type="button" className="btn" onClick={() => (shown ? void spv.refetch() : setShown(true))}>
          {shown ? t('tax.spv.refresh') : t('tax.spv.show')}
        </button>
      </div>
      {spv.isError && <LoadError message={spv.error.message} onRetry={() => void spv.refetch()} />}
      {data !== undefined && (
        <>
          <p className="muted small">{t('tax.spv.counts', { received: data.receivedCount, sent: data.sentCount })}</p>
          <h3>{t('tax.spv.receivedNotRegistered')}</h3>
          {data.receivedNotRegistered.length === 0 ? (
            <p className="muted small">{t('tax.spv.none')}</p>
          ) : (
            <table className="partner-list small">
              <thead>
                <tr>
                  <th>{t('tax.spv.invoice')}</th>
                  <th className="num">{t('tax.spv.total')}</th>
                  <th className="num">{t('tax.spv.vat')}</th>
                </tr>
              </thead>
              <tbody>
                {data.receivedNotRegistered.map((i) => (
                  <tr key={i.messageId}>
                    <td>
                      {i.invoiceNumber} · {isoToRo(i.issueDate)}
                      {i.isCreditNote && <span className="pill info">{t('tax.spv.creditNote')}</span>}
                      <div className="muted small">
                        {i.partnerName ?? '—'} · {i.partnerFiscalCode ?? '—'}
                      </div>
                    </td>
                    <td className="num">
                      {formatAmount(i.totalAmount)} {i.currencyCode}
                    </td>
                    <td className="num">{formatAmount(i.vatAmount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <h3>{t('tax.spv.issuedNotInSpv')}</h3>
          {data.issuedNotInSpv.length === 0 ? (
            <p className="muted small">{t('tax.spv.none')}</p>
          ) : (
            <table className="partner-list small">
              <thead>
                <tr>
                  <th>{t('tax.spv.invoice')}</th>
                  <th className="num">{t('tax.spv.base')}</th>
                  <th className="num">{t('tax.spv.vat')}</th>
                </tr>
              </thead>
              <tbody>
                {data.issuedNotInSpv.map((i) => (
                  <tr key={i.sourceDocumentId}>
                    <td>
                      {i.documentNumber} · {isoToRo(i.documentDate)}
                      <div className="muted small">
                        {i.partnerName ?? '—'} · {i.partnerFiscalCode ?? '—'}
                      </div>
                    </td>
                    <td className="num">{formatAmount(i.baseRon)}</td>
                    <td className="num">{formatAmount(i.vatRon)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </>
      )}
    </section>
  );
}

/** Declaratii › Jurnale de TVA (02.02, C4 3.1; macheta c4-03): jurnalul de vanzari sau de cumparari al lunii, cu totalurile pe tip de operatiune. */
export function VatJournalPage() {
  const [month, setMonth] = useState(previousMonth(today()));
  const [direction, setDirection] = useState(1);
  const year = Number(month.slice(0, 4));
  const m = Number(month.slice(5, 7));
  const data = useQuery({
    queryKey: ['finance', 'vat-journal', month, direction],
    queryFn: async () => unwrap(await api.GET('/api/finance/vat-journal', { params: { query: { year, month: m, direction } } })),
  });
  const j = data.data;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.declarations')} › {t('menu.vatJournal')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.vatJournal')}</h1>
          <div className="sub2">{t('tax.journalSubtitle')}</div>
        </div>
      </div>
      {data.isError && <LoadError message={data.error.message} onRetry={() => void data.refetch()} />}
      <section className="card" aria-label={t('menu.vatJournal')}>
        <div className="chips-row">
          <MonthInput value={month} onChange={setMonth} />
          {[1, 2].map((d) => (
            <button key={d} type="button" className={direction === d ? 'chip on' : 'chip'} aria-pressed={direction === d} onClick={() => setDirection(d)}>
              {t(d === 1 ? 'tax.salesJournal' : 'tax.purchaseJournal')}
            </button>
          ))}
        </div>
        <WaitingDocuments month={month} />
        {j !== undefined && (
          <>
            <div className="kpi-row">
              {j.totals.map((x) => (
                <div key={x.operationTypeCode} className="kpi">
                  <div className="kpi-label">
                    {x.operationTypeCode} · {x.name}
                  </div>
                  <div className="kpi-value">{formatAmount(x.vatRon)}</div>
                  <div className="muted small">{t('tax.baseOf', { amount: formatAmount(x.baseRon), rows: x.rows })}</div>
                </div>
              ))}
            </div>
            {j.rows.length === 0 ? (
              <p className="muted">{t('tax.noRows')}</p>
            ) : (
              <table className="partner-list cash-list">
                <thead>
                  <tr>
                    <th>{t('tax.document')}</th>
                    <th>{t('tax.partner')}</th>
                    <th>{t('tax.operation')}</th>
                    <th className="num">{t('tax.base')}</th>
                    <th className="num">{t('tax.vat')}</th>
                    <th>{t('tax.eInvoice')}</th>
                  </tr>
                </thead>
                <tbody>
                  {j.rows.map((r) => (
                    <tr key={r.id}>
                      <td>
                        <span className="strong">{r.documentNumber}</span>
                        <div className="muted small">
                          {isoToRo(r.documentDate)}
                          {r.isVatOnCollection ? ` · ${t('tax.onCollection')}` : ''}
                        </div>
                      </td>
                      <td>
                        {r.partnerName ?? '—'}
                        <div className="muted small">{r.partnerFiscalCode ?? ''}</div>
                      </td>
                      <td>
                        {r.operationTypeCode}
                        <div className="muted small">
                          {r.vatRateCode}
                          {r.deductionPercent !== '100.00' ? ` · ${t('tax.deductionPercent', { percent: formatAmount(r.deductionPercent) })}` : ''}
                        </div>
                      </td>
                      <td className="num">{formatAmount(r.baseRon)}</td>
                      <td className="num">
                        {formatAmount(r.vatRon)}
                        {deductedVatOf(r) !== undefined && (
                          <div className="muted small">{t('tax.deductedVat', { amount: formatAmount(deductedVatOf(r)) })}</div>
                        )}
                      </td>
                      <td>
                        {r.eInvoiceStatus == null ? (
                          '—'
                        ) : (
                          <span className={r.eInvoiceStatus === 1 ? 'pill ok' : 'pill warn'}>{t(`tax.eInvoice.${String(r.eInvoiceStatus)}` as TextKey)}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </>
        )}
      </section>
    </div>
  );
}

/** Declaratii › SAF-T (D406) (02.02, C4 3.5, 4.3; macheta c4-04): verificarile pe categorii, rezumatul lunii si panoul declaratiei. */
export function SaftPage() {
  const can = useCan();
  const { act, error } = useAct();
  const [month, setMonth] = useState(previousMonth(today()));
  const { id, ret, calculate, from, to, loadError } = useMonthReturn('D406', month);
  const showMonth = (next: string) => unsavedChanges.whenDiscarded(() => setMonth(next), 'form');
  const checks = useQuery({
    queryKey: ['finance', 'saft-checks', from],
    queryFn: async () => unwrap(await api.GET('/api/finance/saft-checks', { params: { query: { from, to } } })),
  });
  const issues = checks.data ?? [];
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.declarations')} › {t('menu.saft')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.saft')}</h1>
          <div className="sub2">{t('tax.saftSubtitle')}</div>
        </div>
        {can('Fin.Tax.Prepare') && (
          <button type="button" className="btn" onClick={() => void act(calculate, 'tax.calculated')}>
            {id === null ? t('tax.calculate') : t('tax.recalculate')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {loadError}
      {checks.isError && <LoadError message={checks.error.message} onRetry={() => void checks.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('menu.saft')}>
          <div className="chips-row">
            <MonthInput value={month} onChange={showMonth} />
          </div>
          <div className="kpi-row">
            {[1, 2, 3].map((c) => {
              const count = issues.filter((i) => i.category === c).length;
              return (
                <div key={c} className={count > 0 ? (c === 3 ? 'kpi warn' : 'kpi bad') : 'kpi'}>
                  <div className="kpi-label">{t(`tax.saftCategory.${String(c)}` as TextKey)}</div>
                  <div className="kpi-value">{count}</div>
                </div>
              );
            })}
          </div>
          {issues.length === 0 ? (
            <p className="check-ok">{t('tax.saftClean')}</p>
          ) : (
            <ul className="plain-list">
              {issues.map((i) => (
                <li key={`${i.code}|${i.reference}`} className={i.category === 3 ? 'small' : 'small check-bad'}>
                  {i.message}
                </li>
              ))}
            </ul>
          )}
          {ret !== undefined && (
            <table className="partner-list cash-list">
              <tbody>
                {ret.lines.map((l) => (
                  <tr key={`${l.rowCode}|${l.columnCode}`}>
                    <td>{l.label}</td>
                    <td className="num">
                      {l.rowCode === 'DEBIT' || l.rowCode === 'CREDIT' ? formatAmount(l.calculatedValue) : l.calculatedValue.split('.')[0]}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        {id !== null && <ReturnPanel key={id} id={id} />}
      </div>
    </div>
  );
}

/** Declaratii › Impozit pe profit (02.02, C4 3.6, 4.4; macheta c4-05): fisa cumulata pe trimestru, randurile manuale cu motiv, contarea. */
export function ProfitTaxPage() {
  const can = useCan();
  const { act, error } = useAct();
  const [year, setYear] = useState(Number(today().slice(0, 4)));
  const [quarter, setQuarter] = useState(Math.max(1, Math.ceil(Number(today().slice(5, 7)) / 3) - 1));
  const [edit, setEdit] = useState<{ row: string; amount: string; reason: string } | undefined>();
  const guard = useDraftGuard(edit);
  const [open, setOpen] = useState<string | undefined>();
  const sheet = useQuery({
    queryKey: ['finance', 'profit-tax', year, quarter],
    queryFn: async () => unwrap(await api.GET('/api/finance/profit-tax/{year}/{quarter}', { params: { path: { year, quarter } } })),
  });
  const s = sheet.data ?? null;
  const path = { params: { path: { year, quarter } } };
  const manage = can('Fin.ProfitTax.Manage');
  /** Randul deschis se inlocuieste sau se inchide numai cu acord; ce se incarca in el e punctul de pornire al modificarilor. */
  const loadEdit = (next: typeof edit) => {
    setEdit(next);
    guard.markClean();
  };
  const replaceEdit = async (next: typeof edit): Promise<boolean> => {
    const discard = await unsavedChanges.confirmDiscard('form');
    if (discard) loadEdit(next);
    return discard;
  };
  // Randul deschis e al trimestrului afisat: la alta perioada se inchide, ca sa nu se salveze pe ea.
  const show = (nextYear: number, nextQuarter: number) => {
    if (nextYear === year && nextQuarter === quarter) return;
    unsavedChanges.whenDiscarded(() => {
      loadEdit(undefined);
      setYear(nextYear);
      setQuarter(nextQuarter);
    }, 'form');
  };
  /** Calculul si contarea pornesc de la randurile salvate. */
  const actOnSaved: typeof act = async (action, message) => {
    if (await replaceEdit(undefined)) await act(action, message);
  };
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.declarations')} › {t('menu.profitTax')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.profitTax')}</h1>
          <div className="sub2">{t('tax.profitSubtitle')}</div>
        </div>
        {manage && (
          <button
            type="button"
            className="btn"
            onClick={() => void actOnSaved(async () => unwrap(await api.POST('/api/finance/profit-tax/{year}/{quarter}/calculate', path)), 'tax.calculated')}
          >
            {t('tax.recalculate')}
          </button>
        )}
      </div>
      <ErrorBanner message={error} />
      {sheet.isError && <LoadError message={sheet.error.message} onRetry={() => void sheet.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('menu.profitTax')}>
          <div className="chips-row">
            <input type="number" className="cell-input num" aria-label={t('tax.year')} value={year} onChange={(e) => show(Number(e.target.value), quarter)} />
            {[1, 2, 3, 4].map((q) => (
              <button key={q} type="button" className={quarter === q ? 'chip on' : 'chip'} aria-pressed={quarter === q} onClick={() => show(year, q)}>
                {q === 4 ? t('tax.annual') : t('tax.quarter', { q })}
              </button>
            ))}
          </div>
          {s === null ? (
            <p className="muted">{t('tax.notCalculated')}</p>
          ) : (
            <table className="partner-list cash-list">
              <tbody>
                {s.lines.map((l) => (
                  <tr key={l.rowCode} className={l.rowCode === 'DUE' || l.rowCode === 'TAXABLE' || l.rowCode === 'RESULT' ? 'strong' : undefined}>
                    <td>
                      {l.rowCode === 'MICRO_EXCEEDED' ? <span className="pill warn">{l.label}</span> : l.label}
                      {l.isManual && <span className="pill small">{t('tax.manual')}</span>}
                      {l.reason != null && <div className="muted small">{l.reason}</div>}
                      {detailRows.has(l.rowCode) && (
                        <button
                          type="button"
                          className="link"
                          aria-expanded={open === l.rowCode}
                          onClick={() => setOpen(open === l.rowCode ? undefined : l.rowCode)}
                        >
                          {open === l.rowCode ? t('tax.hideAccounts') : t('tax.showAccounts')}
                        </button>
                      )}
                      {open === l.rowCode && <RowAccounts year={year} quarter={quarter} rowCode={l.rowCode} />}
                      {l.isManual &&
                        manage &&
                        (edit?.row === l.rowCode ? (
                          <div className="row-between">
                            <input
                              className="cell-input num"
                              aria-label={t('tax.amount')}
                              value={edit.amount}
                              onChange={(e) => setEdit({ ...edit, amount: e.target.value })}
                            />
                            <input
                              className="cell-input wide-input"
                              aria-label={t('period.reason')}
                              maxLength={300}
                              value={edit.reason}
                              onChange={(e) => setEdit({ ...edit, reason: e.target.value })}
                            />
                            <button
                              type="button"
                              className="btn"
                              disabled={edit.reason.trim() === ''}
                              onClick={() =>
                                void act(async () => {
                                  unwrap(
                                    await api.POST('/api/finance/profit-tax/{year}/{quarter}/manual-row', {
                                      ...path,
                                      body: { year, quarter, rowCode: l.rowCode, amount: decimalForApi(edit.amount), reason: edit.reason.trim() },
                                    }),
                                  );
                                  loadEdit(undefined);
                                }, 'tax.saved')
                              }
                            >
                              {t('tax.save')}
                            </button>
                          </div>
                        ) : (
                          <button
                            type="button"
                            className="link"
                            onClick={() => void replaceEdit({ row: l.rowCode, amount: decimalText(l.amount), reason: l.reason ?? '' })}
                          >
                            {t('tax.edit')}
                          </button>
                        ))}
                    </td>
                    <td className="num">{formatAmount(l.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
        <section className="card" aria-label={t('tax.quarter', { q: quarter })}>
          <h2>
            {quarter === 4 ? t('tax.annual') : t('tax.quarter', { q: quarter })} {year}
          </h2>
          {s !== null && <p>{t('tax.taxDue', { amount: formatAmount(s.taxDue), rate: s.taxRate })}</p>}
          {s?.entryNumber != null ? (
            <p className="check-ok">{t('tax.posted', { number: s.entryNumber, amount: formatAmount(s.postedAmount ?? '0.00') })}</p>
          ) : (
            <p className="muted small">{t('tax.postHint')}</p>
          )}
          {manage && s !== null && (
            <button
              type="button"
              className="btn primary"
              onClick={() => void actOnSaved(async () => unwrap(await api.POST('/api/finance/profit-tax/{year}/{quarter}/post', path)), 'tax.postedOk')}
            >
              {t('tax.post')}
            </button>
          )}
          {s?.lines.some((l) => l.rowCode === 'MICRO_EXCEEDED') === true && <p className="pill warn">{t('tax.microExceeded')}</p>}
          <p className="muted small">{t('tax.treatmentHint')}</p>
        </section>
        <ProfitTaxRegimeCard manage={manage} />
        <TaxTreatmentCard canEdit={can('Fin.Account.Manage')} />
      </div>
    </div>
  );
}

/** Randurile fisei care se detaliaza pe conturi (C4.6b). */
const detailRows = new Set(['REVENUES', 'EXPENSES', 'NON_DEDUCTIBLE', 'PROTOCOL_OVER', 'SOCIAL_OVER', 'NON_TAXABLE', 'SPONSORSHIP']);

/** Conturile care au contribuit la un rand al fisei (C4.6b), cu legatura spre fisa contului in ultima luna a trimestrului. */
function RowAccounts({ year, quarter, rowCode }: { readonly year: number; readonly quarter: number; readonly rowCode: string }) {
  const accounts = useQuery({
    queryKey: ['finance', 'profit-tax', year, quarter, 'rows', rowCode],
    queryFn: async () =>
      unwrap(await api.GET('/api/finance/profit-tax/{year}/{quarter}/rows/{rowCode}/accounts', { params: { path: { year, quarter, rowCode } } })),
  });
  const month = `${String(year)}-${String(quarter * 3).padStart(2, '0')}`;
  if (accounts.isError) return <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />;
  const rows = accounts.data ?? [];
  return (
    <table className="partner-list small">
      <tbody>
        {rows.length === 0 && accounts.data !== undefined ? (
          <tr>
            <td className="muted">{t('tax.noAccounts')}</td>
          </tr>
        ) : (
          rows.map((r) => (
            <tr key={r.accountCode}>
              <td>
                <Link className="mono" to={`/finante/rapoarte/fisa-contului?cont=${encodeURIComponent(r.accountCode)}&luna=${month}`}>
                  {r.accountCode}
                </Link>{' '}
                {r.accountName}
              </td>
              <td className="num">{formatAmount(r.amount)}</td>
            </tr>
          ))
        )}
      </tbody>
    </table>
  );
}

/** Regimul impozitului pe profit pe perioade si regulile versionate in vigoare (C4.6b). */
function ProfitTaxRegimeCard({ manage }: { readonly manage: boolean }) {
  const { act, error } = useAct();
  const [form, setForm] = useState({ validFrom: today().slice(0, 7), regime: 1, rate: '', note: '' });
  // Raza `page`: cardul ramane pe ecran la alt trimestru sau la alt rand al fisei.
  const guard = useDraftGuard(form, 'page');
  const settings = useQuery({
    queryKey: ['finance', 'profit-tax', 'settings'],
    queryFn: async () => unwrap(await api.GET('/api/finance/profit-tax/settings')),
  });
  const data = settings.data;
  return (
    <section className="card" aria-label={t('tax.regimeTitle')}>
      <h2>{t('tax.regimeTitle')}</h2>
      <ErrorBanner message={error} />
      {settings.isError && <LoadError message={settings.error.message} onRetry={() => void settings.refetch()} />}
      {data !== undefined &&
        (data.regimes.length === 0 ? (
          <p className="muted small">{t('tax.regimeNone')}</p>
        ) : (
          <table className="partner-list small">
            <tbody>
              {data.regimes.map((r) => (
                <tr key={r.id}>
                  <td>{isoToRo(r.validFrom)}</td>
                  <td>{t(r.regime === 2 ? 'tax.regimeMicro' : 'tax.regimeProfit')}</td>
                  <td className="num">{r.rate == null ? t('tax.regimeLegalRate') : `${r.rate}%`}</td>
                  <td className="muted">{r.note ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
      {manage && (
        <div className="row-between">
          <input
            type="month"
            className="cell-input"
            aria-label={t('tax.regimeFrom')}
            value={form.validFrom}
            onChange={(e) => {
              if (e.target.value !== '') setForm({ ...form, validFrom: e.target.value });
            }}
          />
          <select
            className="cell-input"
            aria-label={t('tax.regime')}
            value={form.regime}
            onChange={(e) => setForm({ ...form, regime: Number(e.target.value) })}
          >
            <option value={1}>{t('tax.regimeProfit')}</option>
            <option value={2}>{t('tax.regimeMicro')}</option>
          </select>
          <input
            className="cell-input num"
            aria-label={t('tax.regimeRate')}
            placeholder={t('tax.regimeLegalRate')}
            value={form.rate}
            onChange={(e) => setForm({ ...form, rate: e.target.value })}
          />
          <input
            className="cell-input wide-input"
            aria-label={t('tax.regimeNote')}
            maxLength={300}
            value={form.note}
            onChange={(e) => setForm({ ...form, note: e.target.value })}
          />
          <button
            type="button"
            className="btn"
            onClick={() =>
              void act(async () => {
                unwrap(
                  await api.POST('/api/finance/profit-tax/regimes', {
                    body: {
                      validFrom: `${form.validFrom}-01`,
                      regime: form.regime,
                      rate: optionalDecimalForApi(form.rate),
                      note: form.note.trim() === '' ? null : form.note.trim(),
                    },
                  }),
                );
                guard.markClean();
              }, 'tax.saved')
            }
          >
            {t('tax.save')}
          </button>
        </div>
      )}
      {data !== undefined && (
        <details>
          <summary className="small">{t('tax.rulesTitle')}</summary>
          <table className="partner-list small">
            <tbody>
              {data.rules.map((r) => (
                <tr key={r.code}>
                  <td>{r.description}</td>
                  <td className="num">{r.value}</td>
                  <td className="muted">{isoToRo(r.validFrom)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </details>
      )}
    </section>
  );
}

/** Calendarul pe firmele grupului (macheta c4-01, C4.7b): termenele firmelor la care utilizatorul are dreptul; panoul ramane pe firma curenta. */
function GroupCalendar({
  items,
  error,
  onRetry,
}: {
  readonly items: readonly components['schemas']['GroupTaxCalendarItemDto'][] | undefined;
  readonly error: string | undefined;
  readonly onRetry: () => void;
}) {
  if (error !== undefined) return <LoadError message={error} onRetry={onRetry} />;
  if (items === undefined) return null;
  if (items.length === 0) return <p className="muted">{t('tax.noDeadlines')}</p>;
  return (
    <table className="partner-list cash-list">
      <thead>
        <tr>
          <th>{t('tax.company')}</th>
          <th>{t('tax.form')}</th>
          <th>{t('tax.period')}</th>
          <th>{t('tax.deadline')}</th>
          <th>{t('tax.state')}</th>
          <th className="num">{t('tax.amount')}</th>
        </tr>
      </thead>
      <tbody>
        {items.map((i) => (
          <tr key={`${String(i.companyId)}|${i.formCode}|${i.periodFrom}`}>
            <td>
              {i.companyName}
              <div className="muted small">{i.companyCode}</div>
            </td>
            <td>
              <span className="strong">{i.formCode}</span>
              <div className="muted small">{i.formName}</div>
            </td>
            <td>
              {isoToRo(i.periodFrom)}–{isoToRo(i.periodTo)}
            </td>
            <td>{isoToRo(i.dueDate)}</td>
            <td>
              <span className={statusClass(i.status)}>{t(statusKey(i.status))}</span>
              {i.needsReview && <span className="pill warn">{t('tax.needsReviewShort')}</span>}
            </td>
            <td className="num">{i.amountDue != null ? formatAmount(i.amountDue) : '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/**
 * Documentele unui rand al decontului (C4.7b), cu legatura spre nota contabila; cele mai mari intai, pentru explicarea diferentelor P300. Declaratia
 * vamala scutita si fara taxe nu are nota (R211).
 */
function RowDocuments({ returnId, rowCode }: { readonly returnId: number; readonly rowCode: string }) {
  const docs = useQuery({
    queryKey: ['finance', 'tax-return', returnId, 'rows', rowCode],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-returns/{id}/rows/{rowCode}/documents', { params: { path: { id: returnId, rowCode } } })),
  });
  if (docs.isError) return <LoadError message={docs.error.message} onRetry={() => void docs.refetch()} />;
  if (docs.data === undefined) return null;
  if (docs.data.length === 0) return <p className="muted small">{t('tax.noDocuments')}</p>;
  return (
    <table className="partner-list small">
      <tbody>
        {docs.data.map((d) => (
          <tr key={[d.entryId, d.sourceDocumentType, d.documentNumber, d.documentDate, d.operationTypeCode, d.partnerName, d.partnerFiscalCode].join('|')}>
            <td>
              {d.entryId != null && (
                <>
                  <Link to={`/finante/contabilitate/note/${String(d.entryId)}`}>{d.entryNumber}</Link> ·{' '}
                </>
              )}
              {d.documentNumber}
              <div className="muted small">
                {isoToRo(d.documentDate)} · {d.partnerName ?? '—'}
              </div>
            </td>
            <td className="num">{formatAmount(d.baseRon)}</td>
            <td className="num">{formatAmount(d.vatRon)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Avertismentul documentelor care asteapta in „De contat” redeschiderea lunii (macheta c4-03, C4.7b): nu sunt inca in registrul de TVA. */
function WaitingDocuments({ month }: { readonly month: string }) {
  const { from, to } = monthRange(month);
  const waiting = useQuery({
    queryKey: ['finance', 'tax-waiting', from],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-waiting-documents', { params: { query: { from, to } } })),
  });
  const list = waiting.data ?? [];
  // Fără răspuns nu se știe dacă așteaptă documente: lipsa avertismentului ar spune că nu.
  const loadError = waiting.isError && <LoadError message={waiting.error.message} onRetry={() => void waiting.refetch()} />;
  if (list.length === 0) return loadError;
  return (
    <>
      {loadError}
      <div className="pill warn" role="status">
        {t('tax.waitingDocuments', { count: list.length })}
        <ul className="plain-list small">
          {list.map((w) => (
            <li key={w.queueId}>
              {w.sourceDocumentNumber ?? w.eventType} · {isoToRo(w.accountingDate)}
            </li>
          ))}
        </ul>
        <Link to="/finante/contabilitate/de-contat">{t('tax.waitingOpenQueue')}</Link>
      </div>
    </>
  );
}

/** Conturile cu tratament fiscal special (macheta c4-05, C4.7b), cu schimbarea tratamentului pentru cine administreaza planul de conturi. */
function TaxTreatmentCard({ canEdit }: { readonly canEdit: boolean }) {
  const { act, error } = useAct();
  const accounts = useQuery({
    queryKey: ['finance', 'tax-treatment-accounts'],
    queryFn: async () => unwrap(await api.GET('/api/finance/tax-treatment-accounts')),
  });
  return (
    <section className="card" aria-label={t('tax.treatmentAccounts')}>
      <h2>{t('tax.treatmentAccounts')}</h2>
      <ErrorBanner message={error} />
      {accounts.isError && <LoadError message={accounts.error.message} onRetry={() => void accounts.refetch()} />}
      {accounts.data !== undefined && (
        <table className="partner-list small">
          <tbody>
            {accounts.data.map((a) => (
              <tr key={a.id}>
                <td>
                  <Link className="mono" to={`/finante/rapoarte/fisa-contului?cont=${encodeURIComponent(a.code)}`}>
                    {a.code}
                  </Link>{' '}
                  {a.name}
                </td>
                <td>
                  {canEdit ? (
                    <select
                      className="cell-input"
                      aria-label={t('tax.treatment')}
                      value={a.taxTreatment}
                      onChange={(e) => {
                        const taxTreatment = Number(e.target.value);
                        void act(
                          async () =>
                            unwrap(
                              await api.PUT('/api/finance/tax-treatment-accounts/{id}', {
                                params: { path: { id: a.id } },
                                body: { accountId: a.id, taxTreatment, rowVersion: a.rowVersion },
                              }),
                            ),
                          'tax.saved',
                        );
                      }}
                    >
                      {[1, 2, 3, 4, 5, 6].map((x) => (
                        <option key={x} value={x}>
                          {t(`tax.treatmentKind.${String(x)}` as TextKey)}
                        </option>
                      ))}
                    </select>
                  ) : (
                    t(`tax.treatmentKind.${String(a.taxTreatment)}` as TextKey)
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="muted small">{t('tax.treatmentAccountsHint')}</p>
    </section>
  );
}

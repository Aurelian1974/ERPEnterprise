import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { PdfButton } from './PdfButton';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { money, ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { OPERATION_STATUSES, operationPill, operationStatusKey, transferApi } from './transfersApi';
import { nextMonth } from './valueChangesApi';
import {
  CONSERVATION_DOCUMENT_TYPE,
  CONSERVATION_END,
  CONSERVATION_START,
  CONSERVATION_START_BEHAVIOR,
  conservationApi,
  conservationErrors,
  conservationKeys,
  monthsSince,
  settingsMask,
  suspendedBooks,
  useConservation,
  useConservations,
  type Conservation,
  type ConservationDraft,
  type ConservationLine,
} from './conservationsApi';

const idOf = (value: string) => (value === '' ? null : Number(value));
const monthText = (iso: string | null | undefined) => (iso != null && iso.length >= 7 ? `${iso.slice(5, 7)}.${iso.slice(0, 4)}` : '—');
const kindKey = (kind: string): TextKey => (kind === CONSERVATION_END ? 'fa.cns.kind.end' : 'fa.cns.kind.start');
const PERMISSION = 'FixedAssets.Conservation.Manage';

/**
 * Mijloace fixe › Conservare (m4-06, pasul M4.7): punerea în conservare (CNS-PUN) suspendă regimurile din setările firmei de la luna următoare;
 * repunerea în funcțiune (CNS-REP), generată din punere, le reia și prelungește durata cu lunile suspendate. Fără notă contabilă.
 */
export function ConservationsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const creating = params.get('nou') === '1';
  const [status, setStatus] = useState<number | undefined>(undefined);
  const list = useConservations(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const permissions = user.data?.permissions ?? [];
  const canManage = permissions.includes(PERMISSION);

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faConservations')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faConservations')}</h1>
          <div className="sub2">{t('fa.cns.subtitle')}</div>
        </div>
        {canManage && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setParams({ nou: '1' })}>
              {t('fa.cns.new')}
            </button>
          </div>
        )}
      </div>
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faConservations')}>
          <div className="chips-row">
            {[undefined, ...OPERATION_STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(operationStatusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.cns.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                </tr>
              </thead>
              <tbody>
                {list.data.map((x) => {
                  const current = x.id === selected;
                  return (
                    <tr key={x.id} className={current ? 'current' : undefined} onClick={() => setParams({ id: String(x.id) })}>
                      <td>
                        <button
                          type="button"
                          className="row-link"
                          aria-current={current ? 'true' : undefined}
                          onClick={(e) => {
                            e.stopPropagation();
                            setParams({ id: String(x.id) });
                          }}
                        >
                          {x.transactionCode} {x.number ?? t('fa.doc.draftNumber')}
                        </button>
                        <div className="muted small">
                          {t(kindKey(x.conservationKind))} · {dateText(x.documentDate)} · {t('fa.cns.from', { month: monthText(x.effectiveMonth) })} ·{' '}
                          {t('fa.pif.assets', { count: x.assetCount })}
                          {x.status === 3 && x.openCount > 0 ? ` · ${t('fa.cns.open', { count: x.openCount })}` : ''}
                          {x.reasonName == null ? '' : ` · ${x.reasonName}`}
                        </div>
                      </td>
                      <td>
                        <span className={operationPill(x.status)}>{t(operationStatusKey(x.status))}</span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {options.data === undefined ? (
            options.isError ? (
              <LoadError message={t('app.loadError')} onRetry={options.refetch} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : creating && canManage ? (
            <ConservationForm key="new" options={options.data} canSave onSaved={(id) => setParams({ id: String(id) })} />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.mvm.select')}</p>
          ) : (
            <ConservationPanel
              key={selected}
              id={selected}
              options={options.data}
              permissions={permissions}
              onCreated={(id) => setParams({ id: String(id) })}
            />
          )}
        </section>
      </div>
    </div>
  );
}

function ConservationPanel({
  id,
  options,
  permissions,
  onCreated,
}: {
  readonly id: number;
  readonly options: DocumentOptions;
  readonly permissions: readonly string[];
  readonly onCreated: (id: number) => void;
}) {
  const doc = useConservation(id);
  if (doc.data === undefined) {
    return doc.isError ? (
      <LoadError message={doc.error.message} onRetry={() => void doc.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = doc.data;
  const canManage = permissions.includes(PERMISSION);
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')}{' '}
            <span className={operationPill(data.status)}>{t(operationStatusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {t(kindKey(data.conservationKind))} · {dateText(data.documentDate)} · {t('fa.cns.from', { month: monthText(data.effectiveMonth) })}
            {data.reasonName == null ? '' : ` · ${data.reasonName}`}
            {data.sourceNumber == null ? '' : ` · ${t('fa.cns.source', { number: data.sourceNumber })}`}
          </div>
          {data.expectedEndDate != null && (
            <div className="muted small">
              {t('fa.cns.expectedEnd')}: {dateText(data.expectedEndDate)}
            </div>
          )}
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      <SuspendedBooksNote document={data} />
      {data.status === 1 ? (
        <ConservationForm key={data.rowVersion} document={data} options={options} canSave={canManage} onSaved={() => undefined} />
      ) : (
        <ConservationLines document={data} />
      )}
      <ConservationActions document={data} canManage={canManage} canReverse={permissions.includes('FixedAssets.Operation.Reverse')} onCreated={onCreated} />
    </div>
  );
}

/** Regimurile suspendate: la ciornă cele din setările firmei, după validare cele fixate pe document. */
function SuspendedBooksNote({ document }: { readonly document: Conservation }) {
  const mask = document.status === 1 ? settingsMask(document.settingsSuspendBook, document.settingsSuspendTax) : (document.lines[0]?.suspendedBooks ?? 0);
  const books = suspendedBooks(mask);
  return (
    <p className="muted small">
      {t('fa.cns.suspended')}: {books.length === 0 ? t('fa.cns.none') : books.map((b) => t(`fa.book.${b}` as TextKey)).join(', ')}
      {document.status === 1 ? ` (${t('fa.cns.fromSettings')})` : ''}
    </p>
  );
}

function bookCell(line: ConservationLine, book: string, mask: number) {
  return suspendedBooks(mask).includes(book) ? t('fa.cns.suspendedFrom', { month: monthText(line.suspendedFrom) }) : t('fa.cns.continues');
}

/** Liniile documentului validat: fișa, valoarea BOOK, BOOK și TAX (suspendat sau continuă), lunile suspendate. */
function ConservationLines({ document }: { readonly document: Conservation }) {
  const now = `${todayIso().slice(0, 7)}-01`;
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col" className="num">
            {t('fa.mvm.gross')}
          </th>
          <th scope="col">{t('fa.book.BOOK')}</th>
          <th scope="col">{t('fa.book.TAX')}</th>
          <th scope="col" className="num">
            {t('fa.cns.months')}
          </th>
        </tr>
      </thead>
      <tbody>
        {document.lines.map((l) => {
          const mask = l.suspendedBooks ?? 0;
          const months = document.conservationKind === CONSERVATION_END ? (l.suspendedMonths ?? 0) : l.isOpen ? monthsSince(l.suspendedFrom, now) : null;
          return (
            <tr key={l.id}>
              <td>
                <Link to={`/mijloace-fixe/fise?id=${l.assetId}`}>
                  <span className="mono">{l.inventoryNumber}</span> {l.assetName}
                </Link>
              </td>
              <td className="num">{money(l.grossValue)}</td>
              <td>{bookCell(l, 'BOOK', mask)}</td>
              <td>{bookCell(l, 'TAX', mask)}</td>
              <td className="num">{months ?? '—'}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

const draftOf = (document: Conservation | undefined): ConservationDraft => ({
  transactionTypeId: document?.transactionTypeId ?? null,
  date: document?.documentDate ?? todayIso(),
  effectiveMonth: document?.effectiveMonth ?? '',
  reasonId: document?.reasonId ?? null,
  expectedEnd: document?.expectedEndDate ?? '',
  notes: document?.notes ?? '',
  assets: (document?.lines ?? []).map((l) => ({ id: l.assetId, inventoryNumber: l.inventoryNumber, name: l.assetName })),
});

/** Ciorna punerii (fișele după numărul de inventar) sau a repunerii (fișele punerii; se pot scoate cele care rămân în conservare). */
function ConservationForm({
  document,
  options,
  canSave,
  onSaved,
}: {
  readonly document?: Conservation;
  readonly options: DocumentOptions;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const transaction = useMemo(
    () => options.lookups.transactions.find((x) => x.documentType === CONSERVATION_DOCUMENT_TYPE && x.behavior === CONSERVATION_START_BEHAVIOR),
    [options],
  );
  const reasons = useMemo(
    () => options.reasons.filter((r) => r.kind === 'REASON' && r.reasonKind === 2 && (r.isActive || r.id === document?.reasonId)),
    [options, document],
  );
  const baseline = useMemo(() => draftOf(document), [document]);
  const [draft, setDraft] = useState(baseline);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const end = document?.conservationKind === CONSERVATION_END;
  const errors = conservationErrors(draft);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);

  const guarded = async (work: () => Promise<void>) => {
    setError(undefined);
    setBusy(true);
    try {
      await work();
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const addAsset = () =>
    guarded(async () => {
      const page = await transferApi.findAsset(search.trim());
      const exact =
        page.items.find((a) => a.inventoryNumber.toUpperCase() === search.trim().toUpperCase()) ?? (page.items.length === 1 ? page.items[0] : undefined);
      if (exact === undefined) {
        setError(t('fa.bmf.assetNotFound'));
        return;
      }
      if (!draft.assets.some((a) => a.id === exact.id)) {
        setDraft({ ...draft, assets: [...draft.assets, { id: exact.id, inventoryNumber: exact.inventoryNumber, name: exact.name }] });
      }
      setSearch('');
    });

  const save = () =>
    guarded(async () => {
      const saved =
        document === undefined
          ? await conservationApi.create({ ...draft, transactionTypeId: transaction?.id ?? null })
          : await conservationApi.save(document.id, draft, document.rowVersion);
      await queryClient.invalidateQueries({ queryKey: conservationKeys.all });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    });

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.mvm.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.mvm.date')} />
          </label>
          <label className="stacked">
            {t(end ? 'fa.cns.resumeMonth' : 'fa.cns.suspendMonth')}
            <input
              className="cell-input"
              type="month"
              value={(draft.effectiveMonth || nextMonth(draft.date)).slice(0, 7)}
              onChange={(e) => setDraft({ ...draft, effectiveMonth: e.target.value === '' ? '' : `${e.target.value}-01` })}
            />
          </label>
          {!end && (
            <label className="stacked">
              {t('fa.mvm.reason')}
              <select className="cell-input" value={draft.reasonId ?? ''} onChange={(e) => setDraft({ ...draft, reasonId: idOf(e.target.value) })}>
                <option value="">—</option>
                {reasons.map((r) => (
                  <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>
                ))}
              </select>
            </label>
          )}
          {!end && (
            <label className="stacked">
              {t('fa.cns.expectedEnd')}
              <DateInput value={draft.expectedEnd} onChange={(value) => setDraft({ ...draft, expectedEnd: value })} aria-label={t('fa.cns.expectedEnd')} />
            </label>
          )}
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.est.lines')}</legend>
        {canSave && !end && (
          <div className="cols3">
            <label className="stacked">
              {t('fa.bmf.byNumber')}
              <input
                className="cell-input mono"
                value={search}
                maxLength={30}
                onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && search.trim() !== '') {
                    e.preventDefault();
                    void addAsset();
                  }
                }}
              />
            </label>
            <div className="stacked">
              <button type="button" className="btn ghost" disabled={busy || search.trim() === ''} onClick={() => void addAsset()}>
                {t('fa.bmf.addAsset')}
              </button>
            </div>
          </div>
        )}
        {draft.assets.length === 0 && <p className="muted small">{t('fa.dep.noLines')}</p>}
        {draft.assets.length > 0 && (
          <table className="simple">
            <tbody>
              {draft.assets.map((a) => (
                <tr key={a.id}>
                  <td>
                    <span className="mono">{a.inventoryNumber}</span> {a.name}
                  </td>
                  <td>
                    <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, assets: draft.assets.filter((x) => x.id !== a.id) })}>
                      {t('fa.bmf.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted small">{t(end ? 'fa.cns.endHint' : 'fa.cns.startHint')}</p>
      </fieldset>
      {canSave && (
        <>
          {transaction === undefined && document === undefined && (
            <p className="field-error" role="alert">
              {t('fa.cns.noTransaction')}
            </p>
          )}
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn primary"
              disabled={!dirty || busy || errors.length > 0 || (transaction === undefined && document === undefined)}
              onClick={() => void save()}
            >
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function ConservationActions({
  document,
  canManage,
  canReverse,
  onCreated,
}: {
  readonly document: Conservation;
  readonly canManage: boolean;
  readonly canReverse: boolean;
  readonly onCreated: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | undefined>();
  const run = async (action: () => Promise<unknown>, done: TextKey) => {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: ['fixed-assets'] });
      notify(t(done));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const open = document.conservationKind === CONSERVATION_START && document.status === 3 && document.lines.some((l) => l.isOpen);
  return (
    <>
      <ErrorBanner message={error} />
      {document.status === 3 && <p className="muted small">{t(document.conservationKind === CONSERVATION_START ? 'fa.cns.startDone' : 'fa.cns.endDone')}</p>}
      <div className="actions">
        {document.status === 1 && canManage && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => conservationApi.cancel(document.id, document.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        {document.status === 1 && canManage && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => conservationApi.validate(document.id, document.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {open && canManage && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() =>
              void run(async () => {
                const saved = await conservationApi.end(document.id, todayIso(), null);
                onCreated(saved.id);
              }, 'fa.doc.saved')
            }
          >
            {t('fa.cns.startEnd')}
          </button>
        )}
        {document.status !== 9 && (
          <PdfButton path={`/api/fixed-assets/conservations/${String(document.id)}/pdf`} fileName="pv-conservare.pdf" label={t('fa.form.record')} />
        )}
        {document.status === 3 && canReverse && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => conservationApi.reverse(document.id, document.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}

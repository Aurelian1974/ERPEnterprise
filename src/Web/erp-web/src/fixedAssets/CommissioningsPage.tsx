import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { GenerationWizard } from '../transactions/GenerationWizard';
import { ReversePanel, useDocumentOptions, type DocumentOptions } from './DocumentParts';
import { documentPill, DocumentTypes, faDocumentApi, faDocumentKeys, useCommissioning, useCommissionings, type Commissioning } from './documentsApi';

const STATUSES = [1, 2, 3, 4] as const;
const statusKey = (status: number) => `fa.doc.status.${status}` as TextKey;

interface MemberDraft {
  readonly employeeId: number | null;
  readonly isChairman: boolean;
  readonly role: string;
}

interface FindingDraft {
  readonly assetId: number;
  readonly finding: number;
  readonly observations: string;
  /** Gestiunea fisei (M4.1c): completeaza locul fisei la validare, daca nu are inca gestiune. */
  readonly custodyId: number | null;
}

export interface CommissioningDraft {
  readonly date: string;
  readonly notes: string;
  readonly members: readonly MemberDraft[];
  readonly findings: readonly FindingDraft[];
}

export type CommissioningErrorKey =
  'fa.pif.memberRequired' | 'fa.pif.oneChairman' | 'fa.pif.duplicateMember' | 'fa.pif.observationsRequired' | 'fa.pif.dateRequired';

/** Erorile de forma (comisia: un singur presedinte, fara membri repetati; observatiile la constatarea „cu observatii”). Presedintele se cere la validare. */
export function commissioningErrors(draft: CommissioningDraft): CommissioningErrorKey[] {
  const errors: CommissioningErrorKey[] = [];
  if (draft.date === '') {
    errors.push('fa.pif.dateRequired');
  }
  if (draft.members.some((m) => m.employeeId === null)) {
    errors.push('fa.pif.memberRequired');
  }
  if (draft.members.filter((m) => m.isChairman).length > 1) {
    errors.push('fa.pif.oneChairman');
  }
  const ids = draft.members.map((m) => m.employeeId).filter((id) => id !== null);
  if (new Set(ids).size !== ids.length) {
    errors.push('fa.pif.duplicateMember');
  }
  if (draft.findings.some((f) => f.finding === 2 && f.observations.trim() === '')) {
    errors.push('fa.pif.observationsRequired');
  }
  return errors;
}

/** Mijloace fixe › Puneri în funcțiune (m2-06): lista PIF-urilor, generarea din intrarile validate (asistentul comun) si procesul-verbal ales. */
export function CommissioningsPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const [status, setStatus] = useState<number | undefined>(1);
  const [wizard, setWizard] = useState(false);
  const list = useCommissionings(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const canManage = user.data?.permissions.includes('FixedAssets.Commissioning.Manage') ?? false;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faCommissionings')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.faCommissionings')}</h1>
          <div className="sub2">{t('fa.pif.subtitle')}</div>
        </div>
        {canManage && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setWizard(true)}>
              {t('fa.pif.new')}
            </button>
          </div>
        )}
      </div>
      {wizard && (
        <GenerationWizard
          documentType={DocumentTypes.commissioning}
          onManual={() => setWizard(false)}
          onGenerate={async (transaction, picks) => {
            const saved = await faDocumentApi.generateCommissioning({
              transactionTypeId: transaction.id,
              picks: [...picks],
              commissioningDate: todayIso(),
              notes: null,
              members: [],
              findings: null,
            });
            await queryClient.invalidateQueries({ queryKey: faDocumentKeys.commissionings });
            notify(t('fa.pif.generated'));
            setWizard(false);
            setParams({ id: String(saved.id) });
          }}
          onClose={() => setWizard(false)}
        />
      )}
      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faCommissionings')}>
          <div className="chips-row">
            {[undefined, ...STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(statusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.pif.empty')}</p>}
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
                          {dateText(x.commissioningDate)} · {t('fa.pif.assets', { count: x.assetCount })}
                          {x.chairmanName == null ? '' : ` · ${x.chairmanName}`}
                          {x.isAutomatic ? ` · ${t('fa.pif.automatic')}` : ''}
                        </div>
                      </td>
                      <td>
                        <span className={documentPill(x.status)}>{t(statusKey(x.status))}</span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
        <section className="card detail-card">
          {selected === undefined ? (
            <p className="muted empty-detail">{t('fa.pif.select')}</p>
          ) : options.data === undefined ? (
            options.isError ? (
              <LoadError message={t('app.loadError')} onRetry={options.refetch} />
            ) : (
              <p className="muted" role="status">
                {t('app.loading')}
              </p>
            )
          ) : (
            <CommissioningPanel key={selected} id={selected} options={options.data} canManage={canManage} />
          )}
        </section>
      </div>
    </div>
  );
}

function CommissioningPanel({ id, options, canManage }: { readonly id: number; readonly options: DocumentOptions; readonly canManage: boolean }) {
  const pif = useCommissioning(id);
  if (pif.data === undefined) {
    return pif.isError ? (
      <LoadError message={pif.error.message} onRetry={() => void pif.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = pif.data;
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')} <span className={documentPill(data.status)}>{t(statusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {dateText(data.commissioningDate)}
            {data.isAutomatic ? ` · ${t('fa.pif.automatic')}` : ''}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      <CommissioningForm key={data.rowVersion} pif={data} options={options} canSave={canManage && data.status === 1} />
      {canManage && <CommissioningActions pif={data} />}
    </div>
  );
}

function CommissioningForm({ pif, options, canSave }: { readonly pif: Commissioning; readonly options: DocumentOptions; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const baseline = useMemo<CommissioningDraft>(
    () => ({
      date: pif.commissioningDate,
      notes: pif.notes ?? '',
      members: pif.members.map((m) => ({ employeeId: m.employeeId, isChairman: m.isChairman, role: m.role ?? '' })),
      findings: pif.lines.map((l) => ({ assetId: l.assetId, finding: l.finding, observations: l.observations ?? '', custodyId: l.custodyId ?? null })),
    }),
    [pif],
  );
  const [draft, setDraft] = useState(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = commissioningErrors(draft);
  const custodies = useMemo(() => options.reasons.filter((r) => r.kind === 'CUSTODY' && r.isActive), [options]);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty && canSave);
  const setMember = (index: number, patch: Partial<MemberDraft>) =>
    setDraft({
      ...draft,
      members: draft.members.map((m, i) => (i === index ? { ...m, ...patch } : patch.isChairman === true ? { ...m, isChairman: false } : m)),
    });
  const setFinding = (index: number, patch: Partial<FindingDraft>) =>
    setDraft({ ...draft, findings: draft.findings.map((f, i) => (i === index ? { ...f, ...patch } : f)) });

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      await faDocumentApi.saveCommissioning(pif.id, {
        commissioningDate: draft.date,
        notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
        rowVersion: pif.rowVersion,
        members: draft.members.map((m) => ({ employeeId: m.employeeId ?? 0, isChairman: m.isChairman, role: m.role.trim() === '' ? null : m.role.trim() })),
        findings: draft.findings.map((f) => ({
          assetId: f.assetId,
          finding: f.finding,
          observations: f.observations.trim() === '' ? null : f.observations.trim(),
          custodyId: f.custodyId,
        })),
      });
      await queryClient.invalidateQueries({ queryKey: faDocumentKeys.commissionings });
      notify(t('fa.doc.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.pif.date')}
            <DateInput value={draft.date} required onChange={(value) => setDraft({ ...draft, date: value })} aria-label={t('fa.pif.date')} />
          </label>
        </div>
        <label className="stacked">
          {t('fa.pif.notes')}
          <textarea className="cell-input" rows={3} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.pif.assetsTitle')}</legend>
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.asset.col.asset')}</th>
              <th scope="col">{t('fa.pif.finding')}</th>
              <th scope="col">{t('fa.pif.observations')}</th>
              {custodies.length > 0 && <th scope="col">{t('fa.bmf.custody')}</th>}
              <th scope="col">{t('fa.pif.depreciationStart')}</th>
            </tr>
          </thead>
          <tbody>
            {pif.lines.map((l, i) => {
              const f = draft.findings[i];
              return (
                <tr key={l.id}>
                  <td>
                    <Link to={`/mijloace-fixe/fise?id=${l.assetId}`}>
                      <span className="mono">{l.inventoryNumber ?? '—'}</span> {l.assetName}
                    </Link>
                    <div className="muted small">{l.intakeNumber ?? ''}</div>
                  </td>
                  <td>
                    <select
                      className="cell-input"
                      value={f?.finding ?? 1}
                      aria-label={t('fa.pif.finding')}
                      onChange={(e) => setFinding(i, { finding: Number(e.target.value) })}
                    >
                      <option value={1}>{t('fa.pif.finding.1')}</option>
                      <option value={2}>{t('fa.pif.finding.2')}</option>
                    </select>
                  </td>
                  <td>
                    <input
                      className="cell-input"
                      value={f?.observations ?? ''}
                      maxLength={500}
                      aria-label={t('fa.pif.observations')}
                      onChange={(e) => setFinding(i, { observations: e.target.value })}
                    />
                  </td>
                  {custodies.length > 0 && (
                    <td>
                      <select
                        className="cell-input"
                        value={f?.custodyId ?? ''}
                        aria-label={t('fa.bmf.custody')}
                        onChange={(e) => setFinding(i, { custodyId: e.target.value === '' ? null : Number(e.target.value) })}
                      >
                        <option value="">—</option>
                        {custodies.map((c) => (
                          <option key={c.id} value={c.id ?? ''}>{`${c.code} · ${c.name}`}</option>
                        ))}
                      </select>
                    </td>
                  )}
                  <td className="small">
                    {l.books.map((b) => `${b.bookCode} ${b.depreciationStart == null ? '—' : dateText(b.depreciationStart)}`).join(' · ')}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </fieldset>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.pif.committee')}</legend>
        {draft.members.length === 0 && <p className="muted small">{t('fa.pif.noMembers')}</p>}
        {draft.members.map((m, i) => (
          <div key={i} className="cols3">
            <label className="stacked">
              {t('fa.pif.member')}
              <select
                className="cell-input"
                value={m.employeeId ?? ''}
                onChange={(e) => setMember(i, { employeeId: e.target.value === '' ? null : Number(e.target.value) })}
              >
                <option value="">{t('common.select')}</option>
                {options.lookups.employees.map((e) => (
                  <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
                ))}
              </select>
            </label>
            <label className="stacked">
              {t('fa.pif.role')}
              <input className="cell-input" value={m.role} maxLength={100} onChange={(e) => setMember(i, { role: e.target.value })} />
            </label>
            <div className="stacked">
              <label className="check inline">
                <input type="radio" name="fa-pif-chairman" checked={m.isChairman} onChange={() => setMember(i, { isChairman: true })} />
                {t('fa.pif.chairman')}
              </label>
              <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, members: draft.members.filter((_, j) => j !== i) })}>
                {t('fa.pif.removeMember')}
              </button>
            </div>
          </div>
        ))}
        {canSave && (
          <button
            type="button"
            className="btn ghost"
            onClick={() => setDraft({ ...draft, members: [...draft.members, { employeeId: null, isChairman: draft.members.length === 0, role: '' }] })}
          >
            {t('fa.pif.addMember')}
          </button>
        )}
      </fieldset>
      {canSave && (
        <>
          {errors.map((key) => (
            <p key={key} className="field-error" role="alert">
              {t(key)}
            </p>
          ))}
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={!dirty || saving || errors.length > 0} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

function CommissioningActions({ pif }: { readonly pif: Commissioning }) {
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
  return (
    <>
      <ErrorBanner message={error} />
      <div className="actions">
        {pif.status === 1 && (
          <>
            <button
              type="button"
              className="btn ghost"
              disabled={busy}
              onClick={() => {
                if (window.confirm(t('fa.doc.cancelConfirm'))) {
                  void run(() => faDocumentApi.cancelCommissioning(pif.id, pif.rowVersion), 'fa.doc.cancelled');
                }
              }}
            >
              {t('fa.doc.cancelDraft')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={busy}
              onClick={() => void run(() => faDocumentApi.validateCommissioning(pif.id, pif.rowVersion), 'fa.doc.validated')}
            >
              {t('fa.doc.validate')}
            </button>
          </>
        )}
        {pif.status === 2 && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => faDocumentApi.reverseCommissioning(pif.id, pif.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}

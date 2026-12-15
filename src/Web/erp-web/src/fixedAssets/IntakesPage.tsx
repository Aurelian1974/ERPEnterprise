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
import { requestNumberOrNull } from '../format/money';
import { t, type TextKey } from '../i18n';
import { dateText } from '../sales/salesApi';
import { bookDraftsOf, bookErrors, bookInputs, BooksEditor, type BookDraft } from './BookParts';
import {
  AssetLineFields,
  emptyLine,
  lineDraftOf,
  lineErrors,
  lineFields,
  money,
  ReversePanel,
  useDocumentOptions,
  type AssetLineDraft,
  type DocumentOptions,
} from './DocumentParts';
import {
  detailsOf,
  documentPill,
  DocumentTypes,
  faDocumentApi,
  faDocumentKeys,
  GENERATED_INTAKE_BEHAVIORS,
  MANUAL_INTAKE_BEHAVIORS,
  useIntake,
  useIntakes,
  type Intake,
  applyGroupLives,
  INTRA_GROUP_BEHAVIOR,
  useGroupTransferLives,
} from './documentsApi';
import { parseAmount } from './fixedAssetsApi';
import { GroupTransferOrigin } from './GroupTransferPanels';

const STATUSES = [1, 2, 3, 4] as const;
const statusKey = (status: number) => `fa.doc.status.${status}` as TextKey;

/** Mijloace fixe › Intrări (m2-04): lista intrarilor in stanga, documentul ales (?id=) sau intrarea manuala noua (?nou=tranzactia) in dreapta. */
export function IntakesPage() {
  const [params, setParams] = useSearchParams();
  const selected = Number(params.get('id')) || undefined;
  const newTransaction = Number(params.get('nou')) || undefined;
  const [status, setStatus] = useState<number | undefined>(1);
  const list = useIntakes(status);
  const options = useDocumentOptions();
  const user = useCurrentUser();
  const can = (permission: string) => user.data?.permissions.includes(permission) ?? false;
  const manual =
    options.data?.lookups.transactions.filter((x) => x.documentType === DocumentTypes.intake && MANUAL_INTAKE_BEHAVIORS.includes(x.behavior)) ?? [];

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('menu.faIntakes')}
      </div>
      <div className="head">
        <div>
          <h1>{t('fa.intake.title')}</h1>
          <div className="sub2">{t('fa.intake.subtitle')}</div>
        </div>
        <div className="actions">
          <Link to="/mijloace-fixe/de-preluat" className="btn ghost">
            {t('menu.faPending')}
          </Link>
          {can('FixedAssets.Intake.Create') && manual.length > 0 && (
            <select
              className="btn primary"
              aria-label={t('fa.intake.new')}
              value=""
              onChange={(e) => e.target.value !== '' && setParams({ nou: e.target.value })}
            >
              <option value="">{t('fa.intake.new')}</option>
              {manual.map((x) => (
                <option key={x.id} value={x.id}>{`${x.code} · ${x.name}`}</option>
              ))}
            </select>
          )}
        </div>
      </div>

      <div className="split partners">
        <section className="card list-card" aria-label={t('menu.faIntakes')}>
          <div className="chips-row">
            {[undefined, ...STATUSES].map((s) => (
              <button key={s ?? 0} type="button" className={status === s ? 'chip on' : 'chip'} aria-pressed={status === s} onClick={() => setStatus(s)}>
                {s === undefined ? t('fa.asset.scope.all') : t(statusKey(s))}
              </button>
            ))}
          </div>
          {list.isError && list.data === undefined && <LoadError message={list.error.message} onRetry={() => void list.refetch()} />}
          {list.data !== undefined && list.data.length === 0 && <p className="muted">{t('fa.intake.empty')}</p>}
          {list.data !== undefined && list.data.length > 0 && (
            <table className="partner-list" aria-busy={list.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('fa.asset.document')}</th>
                  <th scope="col">{t('fa.asset.col.status')}</th>
                  <th scope="col" className="num">
                    {t('fa.intake.total')}
                  </th>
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
                          {dateText(x.documentDate)}
                          {x.partnerName == null ? '' : ` · ${x.partnerName}`} · {t('fa.intake.lines', { count: x.lineCount })}
                        </div>
                      </td>
                      <td>
                        <span className={documentPill(x.status)}>{t(statusKey(x.status))}</span>
                      </td>
                      <td className="num">{money(x.totalValue)}</td>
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
          ) : newTransaction !== undefined ? (
            <ManualIntakeForm
              key={`new-${newTransaction}`}
              options={options.data}
              intake={undefined}
              transactionId={newTransaction}
              canSave={can('FixedAssets.Intake.Create')}
              onSaved={(id) => setParams({ id: String(id) })}
            />
          ) : selected === undefined ? (
            <p className="muted empty-detail">{t('fa.intake.select')}</p>
          ) : (
            <IntakePanel
              key={selected}
              id={selected}
              options={options.data}
              can={can}
              onSelect={(id) => setParams(id === undefined ? {} : { id: String(id) })}
            />
          )}
        </section>
      </div>
    </div>
  );
}

function IntakePanel({
  id,
  options,
  can,
  onSelect,
}: {
  readonly id: number;
  readonly options: DocumentOptions;
  readonly can: (permission: string) => boolean;
  readonly onSelect: (id: number | undefined) => void;
}) {
  const intake = useIntake(id);
  if (intake.data === undefined) {
    return intake.isError ? (
      <LoadError message={intake.error.message} onRetry={() => void intake.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  const data = intake.data;
  const draft = data.status === 1;
  const canSave = draft && can('FixedAssets.Intake.Create');
  return (
    <div className="company-panel">
      <div className="panel-head">
        <div>
          <h2>
            {data.transactionCode} {data.number ?? t('fa.doc.draftNumber')} <span className={documentPill(data.status)}>{t(statusKey(data.status))}</span>
          </h2>
          <div className="muted">
            {dateText(data.documentDate)}
            {data.partnerName == null ? '' : ` · ${data.partnerName}`}
            {data.sourceDocumentRef == null ? '' : ` · ${data.sourceDocumentRef}`}
          </div>
          {data.reversalReason != null && (
            <div className="muted small">{t('fa.doc.reversedOn', { date: dateText(data.reversalDate), reason: data.reversalReason })}</div>
          )}
        </div>
      </div>
      {draft && MANUAL_INTAKE_BEHAVIORS.includes(data.behavior) ? (
        <ManualIntakeForm key={data.rowVersion} options={options} intake={data} transactionId={data.transactionTypeId} canSave={canSave} onSaved={onSelect} />
      ) : draft && GENERATED_INTAKE_BEHAVIORS.includes(data.behavior) ? (
        <GeneratedIntakeForm key={data.rowVersion} options={options} intake={data} canSave={canSave} />
      ) : (
        <IntakeLinesView intake={data} options={options} />
      )}
      {data.behavior === INTRA_GROUP_BEHAVIOR && <GroupTransferOrigin intakeId={data.id} />}
      <IntakeActions intake={data} can={can} />
    </div>
  );
}

/** Actiunile dupa stare si drepturi: validarea si anularea ciornei, stornarea intrarii validate. */
function IntakeActions({ intake, can }: { readonly intake: Intake; readonly can: (permission: string) => boolean }) {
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
        {intake.status === 1 && can('FixedAssets.Intake.Create') && (
          <button
            type="button"
            className="btn ghost"
            disabled={busy}
            onClick={() => {
              if (window.confirm(t('fa.doc.cancelConfirm'))) {
                void run(() => faDocumentApi.cancelIntake(intake.id, intake.rowVersion), 'fa.doc.cancelled');
              }
            }}
          >
            {t('fa.doc.cancelDraft')}
          </button>
        )}
        {intake.status === 1 && can('FixedAssets.Intake.Validate') && (
          <button
            type="button"
            className="btn primary"
            disabled={busy}
            onClick={() => void run(() => faDocumentApi.validateIntake(intake.id, intake.rowVersion), 'fa.doc.validated')}
          >
            {t('fa.doc.validate')}
          </button>
        )}
        {intake.status === 2 && can('FixedAssets.Intake.Reverse') && (
          <ReversePanel
            busy={busy}
            onReverse={(reason, date) => void run(() => faDocumentApi.reverseIntake(intake.id, intake.rowVersion, reason, date), 'fa.doc.reversed')}
          />
        )}
      </div>
    </>
  );
}

interface ManualLine {
  readonly line: AssetLineDraft;
  readonly value: string;
  readonly pieces: string;
  /** Numarul (de la 1) liniei principale, pentru o componentă; gol = fisa principala. */
  readonly parent?: string;
  /** Regimurile salvate si grupa din care vin; lipsind sau cu grupa schimbata, serverul le propune din grupa. */
  readonly books?: readonly BookDraft[] | null;
  readonly booksGroupId?: number | null;
}

/** Elimina linia si renumeroteaza componentele: cele ale liniei eliminate devin fise principale, cele de dupa coboara cu una. */
export function removeManualLine(lines: readonly ManualLine[], index: number): ManualLine[] {
  const removed = index + 1;
  return lines
    .filter((_, i) => i !== index)
    .map((l) => {
      const parent = Number(l.parent ?? '');
      if (l.parent === undefined || l.parent === '' || parent < removed) {
        return l;
      }
      return { ...l, parent: parent === removed ? '' : String(parent - 1) };
    });
}

/** Regimurile liniei pentru server: cele editate daca grupa e tot cea din care vin, altfel null (propuse din grupa). */
export const manualBooks = (l: ManualLine) => (l.books != null && l.books.length > 0 && l.booksGroupId === l.line.assetGroupId ? bookInputs(l.books) : null);

// Valoarea liniei vine ca text cu doua zecimale (plan 5.1, E19h); in formular cu virgula.
const valueText = (value: string) => value.replace('.', ',');

/** Erorile de forma ale intrarii manuale; cheia „lines.N.camp” pe linie. */
export function manualErrors(lines: readonly ManualLine[], options: DocumentOptions): Record<string, TextKey> {
  const errors: Record<string, TextKey> = {};
  if (lines.length === 0) {
    errors.lines = 'fa.intake.noLines';
  }
  lines.forEach((l, i) => {
    for (const [key, message] of Object.entries(lineErrors(l.line, options.classifications))) {
      errors[`lines.${i}.${key}`] = message;
    }
    const value = parseAmount(l.value);
    if (value === undefined || value <= 0) {
      errors[`lines.${i}.value`] = 'fa.intake.valueInvalid';
    }
    if (!/^\d+$/.test(l.pieces.trim()) || Number(l.pieces) < 1 || Number(l.pieces) > 999) {
      errors[`lines.${i}.pieces`] = 'fa.intake.piecesInvalid';
    }
    if (l.parent !== undefined && l.parent !== '') {
      const parent = Number(l.parent);
      const main = lines[parent - 1];
      if (!Number.isInteger(parent) || parent < 1 || parent > i || main === undefined || (main.parent ?? '') !== '' || main.pieces.trim() !== '1') {
        errors[`lines.${i}.parent`] = 'fa.intake.parentInvalid';
      }
    }
    if (l.books != null && l.booksGroupId === l.line.assetGroupId && Object.keys(bookErrors(l.books)).length > 0) {
      errors[`lines.${i}.books`] = 'fa.intake.lifeInvalid';
    }
  });
  return errors;
}

/** Intrarea fara sursa (MFI-PRD, MFI-APT, MFI-DON, MFI-LSG): antetul si liniile, salvate ca ciorna; bucatile se desfac in fise la salvare. */
function ManualIntakeForm({
  options,
  intake,
  transactionId,
  canSave,
  onSaved,
}: {
  readonly options: DocumentOptions;
  readonly intake: Intake | undefined;
  readonly transactionId: number;
  readonly canSave: boolean;
  readonly onSaved: (id: number) => void;
}) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const codeOf = (id: number | null) => (id == null ? '' : (options.classifications.find((c) => c.id === id)?.code ?? ''));
  const baseline = useMemo(
    () => ({
      documentDate: intake?.documentDate ?? todayIso(),
      accountingDate: intake?.accountingDate ?? '',
      sourceDocumentRef: intake?.sourceDocumentRef ?? '',
      notes: intake?.notes ?? '',
      commission: intake?.commissionImmediately ?? false,
      lines:
        intake === undefined
          ? [{ line: emptyLine(), value: '', pieces: '1' }]
          : intake.lines.map((l): ManualLine => ({
              line: lineDraftOf({ ...l, classificationCode: codeOf(l.classificationId) }),
              value: valueText(l.intakeValue),
              pieces: '1',
              parent: l.parentLineNumber == null ? '' : String(l.parentLineNumber),
              books: bookDraftsOf(l.books),
              booksGroupId: l.assetGroupId,
            })),
    }),
    // eslint-disable-next-line react-hooks/exhaustive-deps -- formularul porneste o data pe versiunea documentului
    [intake],
  );
  const [draft, setDraft] = useState(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const errors = manualErrors(draft.lines, options);
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  const { markClean } = useUnsavedChanges(dirty && canSave);
  const transaction = options.lookups.transactions.find((x) => x.id === transactionId);
  const fieldError = (key: string) => {
    const message = errors[key];
    return message === undefined ? null : (
      <span className="field-error" role="alert">
        {t(message)}
      </span>
    );
  };
  const setLine = (index: number, patch: Partial<ManualLine>) =>
    setDraft({ ...draft, lines: draft.lines.map((l, i) => (i === index ? { ...l, ...patch } : l)) });

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      const saved = await faDocumentApi.saveIntake({
        id: intake?.id ?? null,
        transactionTypeId: transactionId,
        documentDate: draft.documentDate,
        accountingDate: draft.accountingDate === '' ? null : draft.accountingDate,
        partnerId: intake?.partnerId ?? null,
        sourceDocumentRef: draft.sourceDocumentRef.trim() === '' ? null : draft.sourceDocumentRef.trim(),
        currencyCode: intake?.currencyCode ?? null,
        exchangeRate: requestNumberOrNull(intake?.exchangeRate),
        commissionImmediately: draft.commission,
        notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
        rowVersion: intake?.rowVersion ?? null,
        lines: draft.lines.map((l) => ({
          ...lineFields(l.line, options.classifications),
          intakeValue: parseAmount(l.value) ?? 0,
          pieces: Number(l.pieces),
          nonDeductibleVat: 0,
          additionalCost: 0,
          itemId: null,
          itemVariantId: null,
          departmentId: null,
          parentLineNumber: l.parent === undefined || l.parent === '' ? null : Number(l.parent),
          supplierPartnerId: null,
          books: manualBooks(l),
        })),
      });
      await queryClient.invalidateQueries({ queryKey: faDocumentKeys.intakes });
      notify(t('fa.doc.saved'));
      markClean();
      onSaved(saved.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      {intake === undefined && <h2>{t('fa.intake.newTitle', { code: transaction?.code ?? '', name: transaction?.name ?? '' })}</h2>}
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.doc.documentDate')}
            <DateInput
              value={draft.documentDate}
              required
              onChange={(value) => setDraft({ ...draft, documentDate: value })}
              aria-label={t('fa.doc.documentDate')}
            />
          </label>
          <label className="stacked">
            {t('fa.doc.accountingDate')}
            <DateInput
              value={draft.accountingDate}
              onChange={(value) => setDraft({ ...draft, accountingDate: value })}
              aria-label={t('fa.doc.accountingDate')}
            />
          </label>
          <label className="stacked">
            {t('fa.intake.sourceRef')}
            <input
              className="cell-input"
              value={draft.sourceDocumentRef}
              maxLength={100}
              onChange={(e) => setDraft({ ...draft, sourceDocumentRef: e.target.value })}
            />
          </label>
        </div>
        <label className="check inline">
          <input type="checkbox" checked={draft.commission} onChange={(e) => setDraft({ ...draft, commission: e.target.checked })} />
          {t('fa.intake.commission')}
        </label>
        <label className="stacked">
          {t('fa.asset.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
      </fieldset>
      {draft.lines.map((l, i) => (
        <fieldset key={i} disabled={!canSave}>
          <legend>{t('fa.intake.lineTitle', { number: i + 1 })}</legend>
          <AssetLineFields
            draft={l.line}
            options={options}
            disabled={!canSave}
            idPrefix={`fa-intake-${i}`}
            onChange={(line) => setLine(i, { line })}
            extra={
              <>
                <label className="stacked">
                  {t('fa.intake.value')}
                  <input
                    className="cell-input num"
                    inputMode="decimal"
                    value={l.value}
                    aria-invalid={errors[`lines.${i}.value`] !== undefined}
                    onChange={(e) => setLine(i, { value: e.target.value })}
                  />
                  {fieldError(`lines.${i}.value`)}
                </label>
                <label className="stacked">
                  {t('fa.intake.pieces')}
                  <input
                    className="cell-input num"
                    inputMode="numeric"
                    value={l.pieces}
                    aria-invalid={errors[`lines.${i}.pieces`] !== undefined}
                    onChange={(e) => setLine(i, { pieces: e.target.value })}
                  />
                  {fieldError(`lines.${i}.pieces`)}
                </label>
                <label className="stacked">
                  {t('fa.intake.parent')}
                  <select
                    className="cell-input"
                    value={l.parent ?? ''}
                    aria-invalid={errors[`lines.${i}.parent`] !== undefined}
                    onChange={(e) => setLine(i, { parent: e.target.value })}
                  >
                    <option value="">{t('fa.intake.mainAsset')}</option>
                    {draft.lines.slice(0, i).map((m, j) =>
                      (m.parent ?? '') === '' && m.pieces.trim() === '1' ? (
                        <option key={j} value={String(j + 1)}>
                          {t('fa.intake.componentOf', { number: j + 1, name: m.line.name })}
                        </option>
                      ) : null,
                    )}
                  </select>
                  {fieldError(`lines.${i}.parent`)}
                </label>
              </>
            }
          />
          {l.books != null && l.books.length > 0 && l.booksGroupId === l.line.assetGroupId ? (
            <BooksEditor
              drafts={l.books}
              profiles={options.profiles}
              reasons={options.reasons}
              disabled={!canSave}
              label={t('fa.intake.booksOf', { number: i + 1 })}
              onChange={(books) => setLine(i, { books })}
            />
          ) : (
            <p className="muted small">{t('fa.intake.booksAfterSave')}</p>
          )}
          {draft.lines.length > 1 && (
            <button type="button" className="btn ghost" onClick={() => setDraft({ ...draft, lines: removeManualLine(draft.lines, i) })}>
              {t('fa.intake.removeLine')}
            </button>
          )}
        </fieldset>
      ))}
      {canSave && (
        <>
          <p className="muted small">{t('fa.intake.booksFromGroup')}</p>
          <ErrorBanner message={error} />
          <div className="actions">
            <button
              type="button"
              className="btn ghost"
              onClick={() => setDraft({ ...draft, lines: [...draft.lines, { line: emptyLine(), value: '', pieces: '1' }] })}
            >
              {t('fa.intake.addLine')}
            </button>
            <button
              type="button"
              className="btn primary"
              disabled={(!dirty && intake !== undefined) || saving || Object.keys(errors).length > 0}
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

/** Ciorna generata din sursa (coada, decontarea): se completeaza pe loc fiecare fisa; valorile si bucatile raman cele generate. */
function GeneratedIntakeForm({ options, intake, canSave }: { readonly options: DocumentOptions; readonly intake: Intake; readonly canSave: boolean }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const codeOf = (id: number | null) => (id == null ? '' : (options.classifications.find((c) => c.id === id)?.code ?? ''));
  const baseline = useMemo(
    () => ({
      accountingDate: intake.accountingDate,
      commission: intake.commissionImmediately,
      notes: intake.notes ?? '',
      lines: intake.lines.map((l) => lineDraftOf({ ...l, classificationCode: codeOf(l.classificationId) })),
      books: intake.lines.map((l) => bookDraftsOf(l.books)),
    }),
    // eslint-disable-next-line react-hooks/exhaustive-deps -- formularul porneste o data pe versiunea documentului
    [intake],
  );
  const [draft, setDraft] = useState(baseline);
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  const sameGroup = (i: number) => intake.lines[i]?.assetGroupId === draft.lines[i]?.assetGroupId;
  const intraGroup = intake.behavior === INTRA_GROUP_BEHAVIOR;
  const lives = useGroupTransferLives(intake.id, intraGroup && canSave);
  const applyLives = (fromSeller: boolean) => {
    if (lives.data === undefined) return;
    setDraft({
      ...draft,
      books: applyGroupLives(
        draft.books,
        intake.lines.map((l) => l.lineNumber),
        lives.data,
        fromSeller,
      ),
    });
  };
  const invalid = draft.lines.some(
    (l, i) => Object.keys(lineErrors(l, options.classifications)).length > 0 || (sameGroup(i) && Object.keys(bookErrors(draft.books[i] ?? [])).length > 0),
  );
  const dirty = JSON.stringify(draft) !== JSON.stringify(baseline);
  useUnsavedChanges(dirty && canSave);

  const save = async () => {
    setError(undefined);
    setSaving(true);
    try {
      const original = detailsOf(intake);
      await faDocumentApi.saveIntakeDetails(intake.id, {
        accountingDate: draft.accountingDate,
        commissionImmediately: draft.commission,
        notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
        rowVersion: intake.rowVersion,
        lines: draft.lines.map((l, i) => {
          const before = original[i];
          const fields = lineFields(l, options.classifications);
          // Grupa schimbata: regimurile propuse din nou de grupa noua; altfel cele din formular (profilul, durata, motivul).
          const books = draft.books[i];
          return {
            ...fields,
            lineNumber: before?.lineNumber ?? i + 1,
            departmentId: before?.departmentId ?? null,
            books: before !== undefined && before.assetGroupId === fields.assetGroupId && books !== undefined && books.length > 0 ? bookInputs(books) : null,
          };
        }),
      });
      await queryClient.invalidateQueries({ queryKey: faDocumentKeys.intakes });
      notify(t('fa.doc.saved'));
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <p className="muted small">{t('fa.intake.generatedHelp')}</p>
      <fieldset disabled={!canSave}>
        <legend>{t('fa.doc.header')}</legend>
        <div className="cols3">
          <label className="stacked">
            {t('fa.doc.accountingDate')}
            <DateInput
              value={draft.accountingDate}
              required
              onChange={(value) => setDraft({ ...draft, accountingDate: value })}
              aria-label={t('fa.doc.accountingDate')}
            />
          </label>
        </div>
        <label className="check inline">
          <input type="checkbox" checked={draft.commission} onChange={(e) => setDraft({ ...draft, commission: e.target.checked })} />
          {t('fa.intake.commission')}
        </label>
        <label className="stacked">
          {t('fa.asset.notes')}
          <textarea className="cell-input" rows={2} maxLength={1000} value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} />
        </label>
        {intraGroup && canSave && (
          <div className="actions">
            <span className="muted small">{t('fa.intake.groupLives')}</span>
            <button type="button" className="btn" disabled={lives.data === undefined} onClick={() => applyLives(true)}>
              {t('fa.intake.groupLivesSeller')}
            </button>
            <button type="button" className="btn" disabled={lives.data === undefined} onClick={() => applyLives(false)}>
              {t('fa.intake.groupLivesFull')}
            </button>
          </div>
        )}
      </fieldset>
      {draft.lines.map((l, i) => {
        const source = intake.lines[i];
        return (
          <fieldset key={source?.id ?? i} disabled={!canSave}>
            <legend>{t('fa.intake.lineValue', { number: source?.lineNumber ?? i + 1, value: money(source?.intakeValue) })}</legend>
            <AssetLineFields
              draft={l}
              options={options}
              disabled={!canSave}
              idPrefix={`fa-gen-${i}`}
              onChange={(line) => setDraft({ ...draft, lines: draft.lines.map((x, j) => (j === i ? line : x)) })}
            />
            {sameGroup(i) && (draft.books[i]?.length ?? 0) > 0 ? (
              <BooksEditor
                drafts={draft.books[i] ?? []}
                profiles={options.profiles}
                reasons={options.reasons}
                disabled={!canSave}
                label={t('fa.intake.booksOf', { number: source?.lineNumber ?? i + 1 })}
                onChange={(books) => setDraft({ ...draft, books: draft.books.map((x, j) => (j === i ? books : x)) })}
              />
            ) : (
              <p className="muted small">{t('fa.intake.booksAfterSave')}</p>
            )}
          </fieldset>
        );
      })}
      {canSave && (
        <>
          <ErrorBanner message={error} />
          <div className="actions">
            <button type="button" className="btn primary" disabled={!dirty || saving || invalid} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </>
  );
}

/** Liniile intrarii validate, stornate sau anulate (doar citire). */
function IntakeLinesView({ intake, options }: { readonly intake: Intake; readonly options: DocumentOptions }) {
  const location = (id: number | null) => options.lookups.locations.find((l) => l.id === id)?.name ?? '—';
  return (
    <table className="simple">
      <thead>
        <tr>
          <th scope="col">{t('fa.intake.line')}</th>
          <th scope="col">{t('fa.asset.col.asset')}</th>
          <th scope="col">{t('fa.asset.location')}</th>
          <th scope="col">{t('fa.intake.books')}</th>
          <th scope="col" className="num">
            {t('fa.intake.value')}
          </th>
        </tr>
      </thead>
      <tbody>
        {intake.lines.map((l) => (
          <tr key={l.id}>
            <td>{l.lineNumber}</td>
            <td>
              {l.inventoryNumber == null ? (
                l.name
              ) : (
                <Link to={`/mijloace-fixe/fise?id=${l.assetId}`}>
                  <span className="mono">{l.inventoryNumber}</span> {l.name}
                </Link>
              )}
              <div className="muted small">
                {l.assetGroupCode}
                {l.classificationCode == null ? '' : ` · ${l.classificationCode}`}
                {l.serialNumber == null ? '' : ` · ${l.serialNumber}`}
              </div>
            </td>
            <td>{location(l.locationId)}</td>
            <td className="small">{l.books.map((b) => `${b.bookCode} ${b.usefulLifeMonths}`).join(' · ')}</td>
            <td className="num">{money(l.intakeValue)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

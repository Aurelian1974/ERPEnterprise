import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { isEmailAddress } from '../components/forms';
import { LoadError } from '../components/LoadError';
import type { DocumentVersion } from '../components/useDocumentVersion';
import { useDraftGuard } from '../components/useDraftGuard';
import { ACTION_FORM } from '../components/useActionForm';
import { useAnnouncedAction, useDownload } from '../components/useServerAction';
import { VariantPicker } from '../inventory/LotPickers';
import { AddLines } from '../items/AddLines';
import { withGridLines } from '../items/gridLines';
import { trailKeys } from '../purchasing/trailApi';
import { UomReadError, UomSelect } from '../purchasing/UomSelect';
import { t, type TextKey } from '../i18n';
import {
  ApprovalAction,
  Channel,
  LineKind,
  diffSnapshots,
  docKeys,
  docsApi,
  emptyLine,
  parseSnapshot,
  useApprovalContext,
  useApprovalHistory,
  useRevisions,
  type DraftErrors,
  type LineErrors,
  type LineDraft,
  type RevisionDiff,
} from './documentsApi';
import { dateText, errorText, moneyText, NomenclatureKind, numberText, useExposure, useSalesNomenclature } from './salesApi';

/**
 * O scriere din Vanzari: ajutorul comun (`useAnnouncedAction`: o singura cerere odata, zona de lucru blocata, recitirea documentelor,
 * notificarea si eroarea). `after` ruleaza dupa recitire: de obicei duce la fisa documentului, care se deschide cu datele noi.
 * `download` e pentru fisiere (PDF, export): aceeasi notificare si aceeasi eroare, dar ecranul ramane liber cat dureaza.
 * `shown`, pe fisa unui document: versiunea citita. Eroarea tine de documentul de atunci, deci dispare cand se citeste alta versiune, nu ramane
 * pe cardul ei dupa o actiune reusita din alt card.
 */
export function useRunner(shown?: string) {
  const { busy, error, setError, run: write } = useAnnouncedAction(docKeys.all, trailKeys.all);
  const file = useDownload();
  const [startedOn, setStartedOn] = useState(shown);
  const run = async <T,>(work: () => Promise<T>, done: string | ((result: T) => string), after?: (result: T) => void): Promise<T | undefined> => {
    const answers: T[] = [];
    setStartedOn(shown);
    file.setError(undefined);
    await write(
      work,
      (result) => (typeof done === 'string' ? done : done(result)),
      (result) => answers.push(result),
    );
    for (const result of answers) after?.(result);
    return answers[0];
  };
  const download = async <T,>(work: () => Promise<T>, done: string | ((result: T) => string)): Promise<void> => {
    setStartedOn(shown);
    setError(undefined);
    await file.run(work, (result) => (typeof done === 'string' ? done : done(result)));
  };
  return { busy: busy || file.busy, error: startedOn === shown ? (error ?? file.error) : undefined, setError, run, download };
}

/** Motivele active de un tip (pierderea ofertei, inchiderea restului, anularea), din nomenclatorul Vanzarilor. */
export function useReasons(kind: number) {
  const reasons = useSalesNomenclature(NomenclatureKind.reasonCode);
  return useMemo(() => (reasons.data ?? []).filter((r) => r.isActive && r.reasonKind === kind), [reasons.data, kind]);
}

/**
 * Formularul unui motiv din nomenclator, cu nota optionala (anulare, pierdere, inchiderea restului). Motivul ales si nota sunt pazite
 * (UI-18); cine navigheaza dupa trimitere, fara sa inchida formularul, apeleaza intai `markClean`.
 */
export function ReasonForm({
  kind,
  title,
  action,
  danger,
  busy,
  extra,
  onSubmit,
  onCancel,
}: {
  readonly kind: number;
  readonly title: string;
  readonly action: string;
  readonly danger?: boolean;
  readonly busy: boolean;
  readonly extra?: (note: string, setNote: (v: string) => void) => React.ReactNode;
  readonly onSubmit: (reasonId: number, note: string, markClean: () => void) => void;
  readonly onCancel: () => void;
}) {
  const reasons = useReasons(kind);
  const [reasonId, setReasonId] = useState<number | undefined>();
  const [note, setNote] = useState('');
  const guard = useDraftGuard([reasonId, note], ACTION_FORM);
  return (
    <div className="banner warn reason-form">
      <label className="stacked">
        {title} *
        <select className="cell-input" value={reasonId ?? ''} onChange={(e) => setReasonId(e.target.value === '' ? undefined : Number(e.target.value))}>
          <option value="">{t('sales.doc.chooseReason')}</option>
          {reasons.map((r) => (
            <option key={r.id} value={r.id}>
              {r.code} · {r.name}
            </option>
          ))}
        </select>
      </label>
      {extra === undefined ? (
        <label className="stacked">
          {t('field.notes')}
          <textarea className="cell-input" rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      ) : (
        extra(note, setNote)
      )}
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className={danger === true ? 'btn danger' : 'btn primary'}
          disabled={busy || reasonId === undefined}
          onClick={() => reasonId !== undefined && onSubmit(reasonId, note, guard.markClean)}
        >
          {action}
        </button>
      </div>
    </div>
  );
}

/** Un text obligatoriu (motivul reviziei, al eliberarii avansului, comentariul aprobarii). */
export function TextForm({
  label,
  action,
  required,
  busy,
  onSubmit,
  onCancel,
}: {
  readonly label: string;
  readonly action: string;
  readonly required: boolean;
  readonly busy: boolean;
  readonly onSubmit: (text: string) => void;
  readonly onCancel: () => void;
}) {
  const [value, setValue] = useState('');
  return (
    <div className="banner warn reason-form">
      <label className="stacked">
        {label}
        {required ? ' *' : ''}
        <textarea className="cell-input" rows={2} maxLength={500} value={value} onChange={(e) => setValue(e.target.value)} />
      </label>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={busy || (required && value.trim() === '')} onClick={() => onSubmit(value.trim())}>
          {action}
        </button>
      </div>
    </div>
  );
}

/** Trimiterea unui document: email cu PDF-ul atasat sau doar inregistrarea trimiterii (predat clientului altfel). */
export function SendForm({
  defaultRecipient,
  busy,
  onSend,
  onCancel,
}: {
  readonly defaultRecipient: string | null;
  readonly busy: boolean;
  readonly onSend: (channel: number, recipient: string | null) => void;
  readonly onCancel: () => void;
}) {
  const [channel, setChannel] = useState<number>(defaultRecipient === null ? Channel.manual : Channel.email);
  const [recipient, setRecipient] = useState(defaultRecipient ?? '');
  useDraftGuard([channel, recipient], ACTION_FORM);
  const emailMissing = channel === Channel.email && !isEmailAddress(recipient.trim());
  // Ca în celelalte formulare, greșeala se spune la ieșirea din câmp, nu la fiecare literă; adresa greșită propusă, de la început.
  const [typing, setTyping] = useState(false);
  const emailWrong = emailMissing && !typing && recipient.trim() !== '';
  return (
    <div className="banner info reason-form">
      <div className="grid g3">
        <label className="stacked">
          {t('sales.doc.channel')}
          <select className="cell-input" value={channel} onChange={(e) => setChannel(Number(e.target.value))}>
            <option value={Channel.email}>{t('sales.doc.channel.1')}</option>
            <option value={Channel.manual}>{t('sales.doc.channel.3')}</option>
          </select>
        </label>
        {channel === Channel.email && (
          <label className="stacked">
            {t('sales.doc.recipient')} *
            <input
              className="cell-input"
              type="email"
              value={recipient}
              aria-invalid={emailWrong}
              onChange={(e) => {
                setTyping(true);
                setRecipient(e.target.value);
              }}
              onBlur={() => setTyping(false)}
            />
            {emailWrong && (
              <span className="field-error" role="alert">
                {t('validation.email')}
              </span>
            )}
          </label>
        )}
      </div>
      <p className="muted small">{t(channel === Channel.email ? 'sales.doc.sendEmailHelp' : 'sales.doc.sendManualHelp')}</p>
      <div className="actions">
        <button type="button" className="btn" disabled={busy} onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={busy || emailMissing}
          onClick={() => onSend(channel, channel === Channel.email ? recipient.trim() : null)}
        >
          {t('sales.doc.send')}
        </button>
      </div>
    </div>
  );
}

/** Liniile ofertei sau ale comenzii in formular; oferta are grupurile de alternative, optionalele si termenul, comanda livrarile cu data promisa. */
export function LinesEditor({
  mode,
  lines,
  errors,
  showErrors,
  disabled,
  onChange,
}: {
  readonly mode: 'quote' | 'order';
  readonly lines: readonly LineDraft[];
  readonly errors: DraftErrors;
  readonly showErrors: boolean;
  readonly disabled?: boolean;
  readonly onChange: (lines: LineDraft[]) => void;
}) {
  const [expanded, setExpanded] = useState<number | undefined>();
  const setLine = (key: number, patch: Partial<LineDraft>) => onChange(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  // Selectorul isi declanseaza onChange si la montare: aceeasi varianta doar completeaza articolul (pentru setul de UM), fara sa goleasca UM-ul.
  const pickVariant = (l: LineDraft, v: { id: number; label: string; itemId?: number } | undefined) => {
    if (v !== undefined && v.id === l.itemVariantId) {
      if (l.itemId !== (v.itemId ?? null)) setLine(l.key, { itemId: v.itemId ?? null });
      return;
    }
    setLine(l.key, { itemVariantId: v?.id ?? null, itemId: v?.itemId ?? null, variantLabel: v?.label ?? '', uomId: null });
  };
  const quote = mode === 'quote';
  return (
    <>
      <table className="simple inline-table order-lines">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col" className="c-item">
              {t('sales.doc.col.item')}
            </th>
            <th scope="col" className="c-uom">
              {t('sales.doc.col.uom')}
            </th>
            <th scope="col" className="num c-qty">
              {t('sales.doc.col.qty')}
            </th>
            <th scope="col" className="num c-price">
              {t('sales.doc.col.price')}
            </th>
            <th scope="col" className="num c-disc">
              {t('sales.doc.col.discount')}
            </th>
            {quote && <th scope="col">{t('sales.doc.col.group')}</th>}
            {quote && <th scope="col">{t('sales.doc.col.optional')}</th>}
            <th scope="col">{t('sales.doc.col.deliveries')}</th>
            <th scope="col" className="c-del">
              <span className="sr-only">{t('sales.doc.removeLine')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l, index) => {
            const e = showErrors ? errors.byLine.get(l.key) : undefined;
            const item = l.kind === LineKind.item;
            return (
              <LineRows
                key={l.key}
                line={l}
                index={index}
                quote={quote}
                disabled={disabled === true}
                errors={e}
                item={item}
                expanded={expanded === l.key}
                onToggle={() => setExpanded(expanded === l.key ? undefined : l.key)}
                onPick={(v) => pickVariant(l, v)}
                onPatch={(patch) => setLine(l.key, patch)}
                onRemove={() => onChange(lines.filter((x) => x.key !== l.key))}
              />
            );
          })}
        </tbody>
      </table>
      {showErrors && errors.lines === true && (
        <p className="field-error" role="alert">
          {t('sales.doc.err.noLines')}
        </p>
      )}
      {disabled !== true && <UomReadError itemIds={lines.map((l) => l.itemId)} />}
      {disabled !== true && (
        <AddLines
          onGrid={(added) =>
            onChange(
              withGridLines(
                lines,
                added.map((g) => ({ ...emptyLine(), ...g })),
                emptyLine(),
              ),
            )
          }
        >
          <button type="button" className="btn ghost add-line" onClick={() => onChange([...lines, emptyLine()])}>
            <Plus size={16} aria-hidden="true" /> {t('sales.doc.addLine')}
          </button>
          <button type="button" className="btn ghost add-line" onClick={() => onChange([...lines, emptyLine(LineKind.text)])}>
            <Plus size={16} aria-hidden="true" /> {t('sales.doc.addText')}
          </button>
        </AddLines>
      )}
      <p className="muted small">{t(quote ? 'sales.doc.priceNoteQuote' : 'sales.doc.priceNoteOrder')}</p>
    </>
  );
}

function LineRows({
  line: l,
  index,
  quote,
  disabled,
  errors: e,
  item,
  expanded,
  onToggle,
  onPick,
  onPatch,
  onRemove,
}: {
  readonly line: LineDraft;
  readonly index: number;
  readonly quote: boolean;
  readonly disabled: boolean;
  readonly errors: LineErrors | undefined;
  readonly item: boolean;
  readonly expanded: boolean;
  readonly onToggle: () => void;
  readonly onPick: (v: { id: number; label: string; itemId?: number } | undefined) => void;
  readonly onPatch: (patch: Partial<LineDraft>) => void;
  readonly onRemove: () => void;
}) {
  const variant = useMemo(() => (l.itemVariantId === null ? undefined : { id: l.itemVariantId, label: l.variantLabel }), [l.itemVariantId, l.variantLabel]);
  const setSchedule = (i: number, patch: Partial<LineDraft['schedules'][number]>) =>
    onPatch({ schedules: l.schedules.map((s, j) => (j === i ? { ...s, ...patch } : s)) });
  return (
    <>
      <tr className={e === undefined ? '' : 'invalid'}>
        <td className="muted small">{l.lineNo ?? index + 1}</td>
        {item ? (
          <>
            <td>
              {disabled ? l.variantLabel : <VariantPicker value={variant} onChange={onPick} />}
              {e?.item === true && (
                <span className="field-error" role="alert">
                  {t('common.required')}
                </span>
              )}
            </td>
            <td>
              <UomSelect itemId={l.itemId} value={l.uomId} disabled={disabled} label={t('sales.doc.col.uom')} onChange={(id) => onPatch({ uomId: id })} />
            </td>
            <td className="num">
              <input
                className="cell-input num"
                inputMode="decimal"
                value={l.qty}
                disabled={disabled || l.schedules.length > 1}
                aria-label={t('sales.doc.col.qty')}
                aria-invalid={e?.qty === true}
                onChange={(ev) => onPatch({ qty: ev.target.value })}
              />
            </td>
            <td className="num">
              <input
                className="cell-input num"
                inputMode="decimal"
                value={l.unitPrice}
                disabled={disabled}
                placeholder={t('sales.doc.fromList')}
                aria-label={t('sales.doc.col.price')}
                aria-invalid={e?.unitPrice === true}
                onChange={(ev) => onPatch({ unitPrice: ev.target.value })}
              />
            </td>
            <td className="num">
              <input
                className="cell-input num narrow"
                inputMode="decimal"
                value={l.discountPct}
                disabled={disabled}
                aria-label={t('sales.doc.col.discount')}
                aria-invalid={e?.discountPct === true}
                onChange={(ev) => onPatch({ discountPct: ev.target.value })}
              />
            </td>
          </>
        ) : (
          <td colSpan={5}>
            <input
              className="cell-input"
              value={l.description}
              maxLength={500}
              disabled={disabled}
              placeholder={t('sales.doc.textLine')}
              aria-label={t('sales.doc.textLine')}
              aria-invalid={e?.description === true}
              onChange={(ev) => onPatch({ description: ev.target.value })}
            />
          </td>
        )}
        {quote && (
          <td>
            {item && (
              <input
                className="cell-input narrow"
                maxLength={1}
                value={l.alternativeGroup}
                disabled={disabled}
                aria-label={t('sales.doc.col.group')}
                onChange={(ev) => onPatch({ alternativeGroup: ev.target.value.toUpperCase() })}
              />
            )}
            {item && l.alternativeGroup.trim() !== '' && (
              <label className="check inline small">
                <input type="checkbox" checked={l.isPrincipal} disabled={disabled} onChange={(ev) => onPatch({ isPrincipal: ev.target.checked })} />
                {t('sales.doc.principal')}
              </label>
            )}
          </td>
        )}
        {quote && (
          <td>
            {item && (
              <input
                type="checkbox"
                checked={l.isOptional}
                disabled={disabled}
                aria-label={t('sales.doc.col.optional')}
                onChange={(ev) => onPatch({ isOptional: ev.target.checked })}
              />
            )}
          </td>
        )}
        <td>
          {item && (
            <button type="button" className="link-button small" aria-expanded={expanded} onClick={onToggle}>
              {l.schedules.length === 0 ? t('sales.doc.oneDelivery') : t('sales.doc.deliveries', { count: l.schedules.length })}
            </button>
          )}
          {e?.schedules === true && (
            <span className="field-error" role="alert">
              {t('sales.doc.err.schedules')}
            </span>
          )}
        </td>
        <td>
          {!disabled && (
            <button type="button" className="icon-btn" aria-label={t('sales.doc.removeLine')} onClick={onRemove}>
              <Trash2 size={16} aria-hidden="true" />
            </button>
          )}
        </td>
      </tr>
      {expanded && item && (
        <tr className="sub-row">
          <td />
          <td colSpan={quote ? 9 : 7}>
            {quote && (
              <label className="stacked small">
                {t('sales.doc.leadTime')}
                <input
                  className="cell-input"
                  value={l.leadTimeText}
                  maxLength={100}
                  disabled={disabled}
                  onChange={(ev) => onPatch({ leadTimeText: ev.target.value })}
                />
              </label>
            )}
            <table className="simple compact">
              <thead>
                <tr>
                  <th scope="col">{t('sales.doc.requestedDate')}</th>
                  <th scope="col" className="num">
                    {t('sales.doc.col.qty')}
                  </th>
                  {!quote && <th scope="col">{t('sales.doc.manualPromise')}</th>}
                  <th scope="col" />
                </tr>
              </thead>
              <tbody>
                {l.schedules.map((s, i) => (
                  <tr key={i}>
                    <td>
                      <DateInput
                        value={s.requestedDate}
                        required
                        disabled={disabled}
                        onChange={(v) => setSchedule(i, { requestedDate: v })}
                        aria-label={t('sales.doc.requestedDate')}
                      />
                    </td>
                    <td className="num">
                      <input
                        className="cell-input num narrow"
                        inputMode="decimal"
                        value={s.qty}
                        disabled={disabled}
                        aria-label={t('sales.doc.col.qty')}
                        onChange={(ev) => setSchedule(i, { qty: ev.target.value })}
                      />
                    </td>
                    {!quote && (
                      <td>
                        <DateInput
                          value={s.promisedDate}
                          disabled={disabled}
                          onChange={(v) => setSchedule(i, { promisedDate: v === '' ? null : v })}
                          aria-label={t('sales.doc.manualPromise')}
                        />
                      </td>
                    )}
                    <td>
                      {!disabled && (
                        <button
                          type="button"
                          className="icon-btn"
                          aria-label={t('sales.doc.removeDelivery')}
                          onClick={() => onPatch({ schedules: l.schedules.filter((_, j) => j !== i) })}
                        >
                          <Trash2 size={14} aria-hidden="true" />
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!disabled && (
              <button
                type="button"
                className="btn ghost small"
                onClick={() => onPatch({ schedules: [...l.schedules, { requestedDate: '', qty: l.schedules.length === 0 ? l.qty : '', promisedDate: null }] })}
              >
                <Plus size={14} aria-hidden="true" /> {t('sales.doc.addDelivery')}
              </button>
            )}
            <p className="muted small">{t(quote ? 'sales.doc.schedulesHelpQuote' : 'sales.doc.schedulesHelpOrder')}</p>
          </td>
        </tr>
      )}
    </>
  );
}

/** Valorile documentului (calculate pe server la salvare): fara TVA, TVA, total si, unde e cazul, valoarea maxima si cea aprobata. */
export function TotalsRow({ items }: { readonly items: readonly { label: string; value: number | string | null | undefined; currency?: string }[] }) {
  return (
    <div className="kpi-row">
      {items.map((i) => (
        <div key={i.label} className="kpi">
          <span className="kpi-label">{i.label}</span>
          <span className="kpi-value">
            {moneyText(i.value)}
            {i.currency === undefined ? '' : ` ${i.currency}`}
          </span>
        </div>
      ))}
    </div>
  );
}

const ACTION_LABEL: Record<number, TextKey> = {
  [ApprovalAction.requested]: 'sales.appr.action.1',
  [ApprovalAction.approved]: 'sales.appr.action.2',
  [ApprovalAction.rejected]: 'sales.appr.action.3',
};

/** Aprobarea pe valoare a documentului (v3-11): nivelul cerut, jurnalul si decizia celui cu nivel suficient (serverul verifica nivelul, 52227). */
export function ApprovalPanel({
  documentType,
  id,
  partnerId,
  rowVersion,
  tracked,
  pending,
  requiredLevel,
  canDecide,
  leaveForms,
  showContext = true,
}: {
  readonly documentType: number;
  readonly id: number;
  readonly partnerId: number;
  readonly rowVersion: string;
  readonly tracked: DocumentVersion['tracked'];
  readonly pending: boolean;
  readonly requiredLevel: number | null;
  readonly canDecide: boolean;
  /** Decizia e pe documentul salvat: alt formular inceput pe fisa se goleste, cu acordul utilizatorului (UI-18). */
  readonly leaveForms: (work: () => void) => void;
  readonly showContext?: boolean;
}) {
  const history = useApprovalHistory(documentType, id);
  const { busy, error, run } = useRunner(rowVersion);
  const [comment, setComment] = useState('');
  const rows = history.data ?? [];
  const decide = (isApproved: boolean, done: TextKey) =>
    leaveForms(
      () =>
        void run(
          tracked(() => docsApi.decide(documentType, id, isApproved, comment.trim() === '' ? null : comment.trim(), rowVersion)),
          t(done),
          () => setComment(''),
        ),
    );
  if (!pending && rows.length === 0) return null;
  return (
    <section className="card" aria-labelledby={`appr-${id}`}>
      <h2 id={`appr-${id}`}>{t('sales.appr.title')}</h2>
      {pending && <p className="banner warn">{t('sales.appr.waiting', { level: requiredLevel ?? 1 })}</p>}
      {pending && showContext && <ApprovalContextBlock documentType={documentType} id={id} partnerId={partnerId} />}
      {history.isError && <LoadError message={errorText(history.error)} onRetry={() => void history.refetch()} />}
      {rows.length > 0 && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('sales.appr.col.at')}</th>
              <th scope="col">{t('sales.appr.col.action')}</th>
              <th scope="col">{t('sales.appr.col.actor')}</th>
              <th scope="col" className="num">
                {t('sales.appr.col.level')}
              </th>
              <th scope="col" className="num">
                {t('sales.appr.col.value')}
              </th>
              <th scope="col" className="num">
                {t('sales.appr.col.extraDays')}
              </th>
              <th scope="col">{t('sales.appr.col.comment')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td>{dateText(r.at, true)}</td>
                <td>
                  {t(ACTION_LABEL[r.action] ?? 'sales.appr.action.1')}
                  {r.revision > 0 ? ` · rev. ${r.revision}` : ''}
                </td>
                <td>{r.actorName}</td>
                <td className="num">{r.requiredLevel}</td>
                <td className="num">{moneyText(r.netAmountRon)}</td>
                <td className="num">{r.extraDays}</td>
                <td>{r.comment ?? ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {pending && canDecide && (
        <>
          <ErrorBanner message={error} />
          <label className="stacked">
            {t('sales.appr.comment')}
            <textarea className="cell-input" rows={2} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <div className="actions">
            <button type="button" className="btn danger" disabled={busy || comment.trim() === ''} onClick={() => decide(false, 'sales.appr.rejected')}>
              {t('sales.appr.reject')}
            </button>
            <button type="button" className="btn primary" disabled={busy} onClick={() => decide(true, 'sales.appr.approved')}>
              {t('sales.appr.approve')}
            </button>
          </div>
          <p className="muted small">{t('sales.appr.help')}</p>
        </>
      )}
    </section>
  );
}

/** Ce vede aprobatorul (v3-11): cine a cerut, valoarea fata de limita autorului, termenul fata de conditiile clientului, expunerea si rolurile care pot aproba. */
function ApprovalContextBlock({ documentType, id, partnerId }: { readonly documentType: number; readonly id: number; readonly partnerId: number }) {
  const context = useApprovalContext(documentType, id);
  const exposure = useExposure(partnerId, true);
  if (context.isLoadingError) return <LoadError message={errorText(context.error)} onRetry={() => void context.refetch()} />;
  const c = context.data;
  if (c === undefined)
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  const limit = !c.authorHasRule
    ? t('sales.appr.ctx.noRule')
    : c.authorMaxNetAmountRon == null
      ? t('sales.appr.ctx.unlimited')
      : `${moneyText(c.authorMaxNetAmountRon)} lei`;
  const e = exposure.data;
  return (
    <dl className="facts" aria-label={t('sales.appr.ctx.title')}>
      {c.requestedByName != null && (
        <>
          <dt>{t('sales.appr.ctx.requested')}</dt>
          <dd>
            {c.requestedByName}
            {c.requestedAt == null ? '' : ` · ${dateText(c.requestedAt, true)}`}
          </dd>
        </>
      )}
      <dt>{t('sales.appr.ctx.value')}</dt>
      <dd>
        {moneyText(c.netAmountRon)} lei{c.maxNetAmountRon == null ? '' : ` (${t('sales.appr.ctx.maxVariant', { amount: moneyText(c.maxNetAmountRon) })})`}
        {' · '}
        {t('sales.appr.ctx.authorLimit', { limit })}{' '}
        <span className={c.valueExceeded ? 'pill bad' : 'pill ok'}>{t(c.valueExceeded ? 'sales.appr.ctx.over' : 'sales.appr.ctx.within')}</span>
      </dd>
      <dt>{t('sales.appr.ctx.term')}</dt>
      <dd>
        {t('sales.appr.ctx.termText', { days: c.paymentTermDays, terms: c.termsPaymentDays, extra: c.extraDays })}
        {c.authorMaxExtraPaymentDays != null && ` · ${t('sales.appr.ctx.authorDays', { days: c.authorMaxExtraPaymentDays })}`}{' '}
        <span className={c.termExceeded ? 'pill bad' : c.extraDays > 0 ? 'pill warn' : 'pill ok'}>
          {t(c.termExceeded ? 'sales.appr.ctx.over' : 'sales.appr.ctx.within')}
        </span>
      </dd>
      <dt>{t('sales.appr.ctx.exposure')}</dt>
      <dd>
        {e === undefined
          ? '…'
          : t('sales.appr.ctx.exposureText', {
              total: moneyText(e.totalRon),
              limit: e.creditLimitAmount == null ? '—' : moneyText(e.creditLimitAmount),
              overdue: moneyText(e.overdueRon),
              days: e.maxOverdueDays,
            })}
        {e?.isBlocked === true && (
          <>
            {' '}
            <span className="pill bad">{t('sales.appr.ctx.blocked')}</span>
          </>
        )}
      </dd>
      <dt>{t('sales.appr.ctx.approvers')}</dt>
      <dd>{c.approverRoles.length === 0 ? '—' : c.approverRoles.map((r) => t('sales.appr.ctx.role', { role: r.roleName, level: r.level })).join(', ')}</dd>
    </dl>
  );
}

const fieldLabel = (field: string) => t(`sales.rev.field.${field}` as TextKey);

const valueText = (value: unknown): string => {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'number') return numberText(value);
  if (typeof value === 'boolean') return t(value ? 'common.yes' : 'common.no');
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}/.test(value)) return dateText(value.slice(0, 10));
  return typeof value === 'string' ? value : JSON.stringify(value);
};

/** Reviziile documentului (v3-09): lista si compararea unei revizii cu versiunea de dupa ea (urmatoarea revizie sau versiunea curenta). */
export function RevisionsPanel({
  documentType,
  id,
  current,
}: {
  readonly documentType: 1 | 2;
  readonly id: number;
  readonly current: Record<string, unknown>;
}) {
  const revisions = useRevisions(documentType, id);
  const rows = revisions.data ?? [];
  const [selected, setSelected] = useState<number | undefined>();
  const revision = selected ?? rows.at(-1)?.revision;
  const diff = useQuery({
    queryKey: [...docKeys.revisions(documentType, id), 'diff', revision ?? 0, rows.length],
    enabled: revision !== undefined,
    queryFn: async (): Promise<RevisionDiff> => {
      const before = parseSnapshot(await docsApi.revisionSnapshot(documentType, id, revision ?? 0));
      const next = rows.find((r) => r.revision === (revision ?? 0) + 1);
      const after = next === undefined ? current : parseSnapshot(await docsApi.revisionSnapshot(documentType, id, next.revision));
      return diffSnapshots(before, after);
    },
  });
  if (revisions.isLoadingError) return <LoadError message={errorText(revisions.error)} onRetry={() => void revisions.refetch()} />;
  if (rows.length === 0) return <p className="muted">{t('sales.rev.none')}</p>;
  return (
    <div className="split">
      <table className="simple pick-list">
        <tbody>
          {rows.map((r) => (
            <tr key={r.id} className={r.revision === revision ? 'current' : ''} onClick={() => setSelected(r.revision)}>
              <td>
                <button type="button" className="link-button" aria-current={r.revision === revision} onClick={() => setSelected(r.revision)}>
                  {t('sales.rev.label', { from: r.revision - 1, to: r.revision })}
                </button>
                {r.requiredReapproval && <span className="pill warn">{t('sales.rev.reapproval')}</span>}
                <div className="muted small">
                  {dateText(r.changedAt, true)} · {r.changedByName}
                </div>
                <div className="small">{r.reason}</div>
              </td>
              <td className="num small">
                {moneyText(r.netAmountRonBefore)} → {moneyText(r.netAmountRonAfter)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div>
        {diff.isError && <LoadError message={errorText(diff.error)} onRetry={() => void diff.refetch()} />}
        {diff.data !== undefined && (
          <>
            <h3>{t('sales.rev.header')}</h3>
            {diff.data.header.length === 0 ? (
              <p className="muted small">{t('sales.rev.noChange')}</p>
            ) : (
              <table className="simple compact">
                <thead>
                  <tr>
                    <th scope="col">{t('sales.rev.col.field')}</th>
                    <th scope="col">{t('sales.rev.col.before')}</th>
                    <th scope="col">{t('sales.rev.col.after')}</th>
                  </tr>
                </thead>
                <tbody>
                  {diff.data.header.map((c) => (
                    <tr key={c.field}>
                      <td>{fieldLabel(c.field)}</td>
                      <td>{valueText(c.before)}</td>
                      <td>
                        <strong>{valueText(c.after)}</strong>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <h3>{t('sales.rev.lines')}</h3>
            {diff.data.lines.length === 0 ? (
              <p className="muted small">{t('sales.rev.noChange')}</p>
            ) : (
              <table className="simple compact">
                <thead>
                  <tr>
                    <th scope="col">#</th>
                    <th scope="col">{t('sales.rev.col.change')}</th>
                    <th scope="col">{t('sales.rev.col.field')}</th>
                    <th scope="col">{t('sales.rev.col.before')}</th>
                    <th scope="col">{t('sales.rev.col.after')}</th>
                  </tr>
                </thead>
                <tbody>
                  {diff.data.lines.flatMap((l) =>
                    l.fields.length === 0
                      ? [
                          <tr key={`${l.lineNo}`}>
                            <td>{l.lineNo}</td>
                            <td>{t(`sales.rev.kind.${l.kind}` as TextKey)}</td>
                            <td colSpan={3} />
                          </tr>,
                        ]
                      : l.fields.map((c, i) => (
                          <tr key={`${l.lineNo}-${c.field}`}>
                            <td>{i === 0 ? l.lineNo : ''}</td>
                            <td>{i === 0 ? t(`sales.rev.kind.${l.kind}` as TextKey) : ''}</td>
                            <td>{fieldLabel(c.field)}</td>
                            <td>{valueText(c.before)}</td>
                            <td>
                              <strong>{valueText(c.after)}</strong>
                            </td>
                          </tr>
                        )),
                  )}
                </tbody>
              </table>
            )}
          </>
        )}
      </div>
    </div>
  );
}

/** Formatul zilelor si al procentelor din formulare. */
export const daysText = (value: number | null | undefined) => (value == null ? '—' : t('sales.doc.days', { count: value }));
